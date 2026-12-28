using System.Security.Cryptography;
using System.Text;
using WingetUpdater.Services;

namespace ReleaseSigner;

public static class Program
{
    public const int MinPbkdf2Iterations = 600_000;

    private static readonly string[] ForbiddenCloudSegments =
    [
        "Google Drive",
        "My Drive",
        "Můj disk",
        "OneDrive",
        "Dropbox",
        "iCloudDrive",
        "Nextcloud"
    ];

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        string command = args[0].ToLowerInvariant();
        try
        {
            return command switch
            {
                "keygen" => RunKeyGen(args[1..]),
                "sign" => RunSign(args[1..]),
                "verify" => RunVerify(args[1..]),
                "check-keys" => RunCheckKeys(),
                _ => UnknownCommand(command)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Chyba: {ex.Message}");
            return 1;
        }
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Neznámý příkaz: {command}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Použití:");
        Console.WriteLine("  ReleaseSigner keygen <cesta-k-soukromemu-klici.p8> [cesta-k-verejnemu-klici.pub]");
        Console.WriteLine("  ReleaseSigner sign <soubor> <cesta-k-soukromemu-klici.p8> <vystupni-podpis.sig>");
        Console.WriteLine("  ReleaseSigner verify <soubor> <podpis.sig> [verejny-klic-soubor-nebo-base64]");
        Console.WriteLine("  ReleaseSigner check-keys");
    }

    private static int RunCheckKeys()
    {
        ReleaseSignatureVerifier.ValidateTrustedKeysForRelease();
        Console.WriteLine($"OK: TrustedPublicKeys obsahuje {ReleaseSignatureVerifier.TrustedPublicKeys.Count} platných klíčů.");
        return 0;
    }

    private static int RunKeyGen(string[] args)
    {
        if (args.Length is < 1 or > 2)
        {
            Console.Error.WriteLine("Použití: ReleaseSigner keygen <cesta-k-soukromemu-klici.p8> [cesta-k-verejnemu-klici.pub]");
            return 1;
        }

        string privateKeyPath = Path.GetFullPath(args[0]);
        ValidatePrivateKeyOutputPath(privateKeyPath);

        if (File.Exists(privateKeyPath))
        {
            throw new InvalidOperationException($"Soubor '{privateKeyPath}' už existuje. Přepsání klíče není povoleno.");
        }

        string password = ReadHiddenPassword("Zadejte heslo pro zašifrování soukromého klíče: ");
        if (password.Length < 12)
        {
            throw new InvalidOperationException("Heslo musí mít alespoň 12 znaků.");
        }

        string confirm = ReadHiddenPassword("Potvrďte heslo: ");
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Zadaná hesla se neshodují.");
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pbe = new PbeParameters(
            PbeEncryptionAlgorithm.Aes256Cbc,
            HashAlgorithmName.SHA256,
            MinPbkdf2Iterations);

        string encryptedPem = ecdsa.ExportEncryptedPkcs8PrivateKeyPem(password, pbe);
        string publicKeyBase64 = ReleaseSignatureVerifier.ExportPublicKeyBase64(ecdsa);

        string? dir = Path.GetDirectoryName(privateKeyPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(privateKeyPath, encryptedPem, new UTF8Encoding(false));

        if (args.Length == 2)
        {
            string pubPath = Path.GetFullPath(args[1]);
            string? pubDir = Path.GetDirectoryName(pubPath);
            if (!string.IsNullOrWhiteSpace(pubDir))
            {
                Directory.CreateDirectory(pubDir);
            }
            File.WriteAllText(pubPath, publicKeyBase64 + "\n", new UTF8Encoding(false));
        }

        Console.WriteLine($"Zašifrovaný soukromý klíč uložen do: {privateKeyPath}");
        Console.WriteLine("Veřejný klíč (Base64 SPKI pro TrustedPublicKeys):");
        Console.WriteLine(publicKeyBase64);
        return 0;
    }

    private static int RunSign(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Použití: ReleaseSigner sign <soubor> <cesta-k-soukromemu-klici.p8> <vystupni-podpis.sig>");
            return 1;
        }

        string filePath = Path.GetFullPath(args[0]);
        string keyPath = Path.GetFullPath(args[1]);
        string sigOutPath = Path.GetFullPath(args[2]);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Soubor k podpisu nebyl nalezen.", filePath);
        }

        if (!File.Exists(keyPath))
        {
            throw new FileNotFoundException("Soukromý klíč nebyl nalezen.", keyPath);
        }

        string pem = File.ReadAllText(keyPath, Encoding.UTF8);
        string password = ReadHiddenPassword("Heslo k soukromému klíči: ");

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromEncryptedPem(pem, password);
        if (ecdsa.KeySize != 256)
        {
            throw new CryptographicException($"Očekáván klíč ECDSA P-256, nalezen {ecdsa.KeySize}-bitový klíč.");
        }

        byte[] payload = File.ReadAllBytes(filePath);
        string signature = ReleaseSignatureVerifier.SignPayload(payload, ecdsa);

        // Immediately verify signature with derived public key
        string publicKeyBase64 = ReleaseSignatureVerifier.ExportPublicKeyBase64(ecdsa);
        if (!ReleaseSignatureVerifier.VerifySignature(payload, signature, [publicKeyBase64]))
        {
            throw new CryptographicException("Okamžité ověření vytvořeného podpisu selhalo.");
        }

        string? outDir = Path.GetDirectoryName(sigOutPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        File.WriteAllText(sigOutPath, signature + "\n", new UTF8Encoding(false));
        Console.WriteLine($"Podpis vytvořen a ověřen: {sigOutPath}");
        return 0;
    }

    private static int RunVerify(string[] args)
    {
        if (args.Length is < 2 or > 3)
        {
            Console.Error.WriteLine("Použití: ReleaseSigner verify <soubor> <podpis.sig> [verejny-klic-soubor-nebo-base64]");
            return 1;
        }

        byte[] payload = File.ReadAllBytes(args[0]);
        string sig = File.ReadAllText(args[1], Encoding.UTF8).Trim();

        // Without an explicit key, check against the keys built into the application,
        // so a release signed by a key the application does not trust never gets published.
        IReadOnlyList<string> keys = args.Length == 2
            ? ReleaseSignatureVerifier.TrustedPublicKeys
            : [File.Exists(args[2]) ? File.ReadAllText(args[2], Encoding.UTF8).Trim() : args[2].Trim()];

        bool ok = ReleaseSignatureVerifier.VerifySignature(payload, sig, keys);
        if (!ok)
        {
            Console.Error.WriteLine("Podpis NENÍ platný.");
            return 1;
        }

        Console.WriteLine("OK: Podpis je platný.");
        return 0;
    }

    public static void ValidatePrivateKeyOutputPath(string fullPath)
    {
        // Reject paths inside any git repository
        string? dir = Path.GetDirectoryName(fullPath);
        while (!string.IsNullOrWhiteSpace(dir))
        {
            if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
            {
                throw new InvalidOperationException("Soukromý klíč nesmí být uložen uvnitř git repozitáře.");
            }
            dir = Path.GetDirectoryName(dir);
        }

        // Reject synced cloud storage folders
        foreach (string segment in ForbiddenCloudSegments)
        {
            if (fullPath.Contains(segment, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Soukromý klíč nesmí být uložen v synchronizované složce ('{segment}').");
            }
        }
    }

    private static string ReadHiddenPassword(string prompt)
    {
        Console.Write(prompt);
        var sb = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return sb.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                }
                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
            }
        }
    }
}
