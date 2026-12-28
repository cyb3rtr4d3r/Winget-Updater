using System.Security.Cryptography;

namespace WingetUpdater.Services;

/// <summary>
/// ECDSA P-256 + SHA-256 release manifest signer and verifier (F6.3).
/// Shared between the WPF application and <c>tools/ReleaseSigner</c>.
/// </summary>
public static class ReleaseSignatureVerifier
{
    public const string UnsignedReleaseErrorMessage = "Vydání není podepsané, aktualizace odmítnuta";

    /// <summary>
    /// Hardcoded trusted release public keys (primary and backup) as Base64-encoded
    /// SubjectPublicKeyInfo (SPKI) or PEM strings.
    /// A manifest is accepted when signed by any of them; an empty list rejects all manifests.
    /// </summary>
    public static IReadOnlyList<string> TrustedPublicKeys { get; } =
    [
        // Primary
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgHFeKhsyuDgaioJpCOq/ESi4yq7yWD2XuRhPqqaHV7UG22euKpJR+m3PJuhYc+ztpE67ng7ESDdRXjCTZRaSNQ==",
        // Backup (kept offline)
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEiLSf+m7Sy5voAveQLGIYQftYqtlYlOvEjuaAuYccG3KK1VKBxmUKNaHQVTrJt6W0adKgNY1wvGq73WHGhreVZw=="
    ];

    public static bool VerifySignature(
        ReadOnlySpan<byte> payload,
        string? signatureBase64,
        IReadOnlyList<string>? trustedPublicKeys = null)
    {
        var keys = trustedPublicKeys ?? TrustedPublicKeys;
        if (payload.IsEmpty || string.IsNullOrWhiteSpace(signatureBase64) || keys.Count == 0)
        {
            return false;
        }

        byte[] signatureBytes;
        try
        {
            signatureBytes = Convert.FromBase64String(signatureBase64.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (signatureBytes.Length == 0)
        {
            return false;
        }

        foreach (string keyText in keys)
        {
            if (string.IsNullOrWhiteSpace(keyText))
            {
                continue;
            }

            try
            {
                using var ecdsa = ImportPublicKey(keyText);
                if (ecdsa.VerifyData(payload, signatureBytes, HashAlgorithmName.SHA256))
                {
                    return true;
                }
            }
            catch (CryptographicException)
            {
                // Try next key.
            }
            catch (FormatException)
            {
                // Try next key.
            }
        }

        return false;
    }

    public static string SignPayload(ReadOnlySpan<byte> payload, ECDsa privateKey)
    {
        ArgumentNullException.ThrowIfNull(privateKey);
        byte[] sig = privateKey.SignData(payload, HashAlgorithmName.SHA256);
        return Convert.ToBase64String(sig);
    }

    public static string ExportPublicKeyBase64(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    public static ECDsa ImportPublicKey(string keyText)
    {
        string trimmed = keyText.Trim();
        var ecdsa = ECDsa.Create();
        try
        {
            if (trimmed.StartsWith("-----BEGIN", StringComparison.Ordinal))
            {
                ecdsa.ImportFromPem(trimmed);
            }
            else
            {
                byte[] spki = Convert.FromBase64String(trimmed);
                ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            }

            // Ensure P-256 curve
            if (ecdsa.KeySize != 256)
            {
                throw new CryptographicException($"Expected P-256 (256-bit) key, got {ecdsa.KeySize}-bit key.");
            }

            return ecdsa;
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Guard used by tests and <c>scripts/release.ps1</c> to ensure a release is never
    /// built while <see cref="TrustedPublicKeys"/> is empty or contains invalid keys.
    /// </summary>
    public static void ValidateTrustedKeysForRelease(IReadOnlyList<string>? trustedPublicKeys = null)
    {
        var keys = trustedPublicKeys ?? TrustedPublicKeys;
        if (keys.Count == 0)
        {
            throw new InvalidOperationException(
                "TrustedPublicKeys je prázdný. Před sestavením vydání je nutné doplnit veřejné klíče (hlavní a záložní).");
        }

        if (keys.Select(k => k?.Trim()).Distinct(StringComparer.Ordinal).Count() < 2)
        {
            throw new InvalidOperationException(
                "TrustedPublicKeys musí obsahovat dva různé klíče (hlavní a záložní).");
        }

        foreach (string key in keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException("TrustedPublicKeys obsahuje prázdnou položku.");
            }

            using var ecdsa = ImportPublicKey(key);
        }
    }
}
