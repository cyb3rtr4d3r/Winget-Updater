using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace WingetUpdater.Services;

public sealed class UnsignedReleaseException : Exception
{
    public UnsignedReleaseException(string message) : base(message) { }
}

public sealed class InvalidReleaseFeedException : Exception
{
    public InvalidReleaseFeedException(string message) : base(message) { }
}

/// <summary>
/// Custom Velopack <see cref="IUpdateSource"/> that downloads <c>releases.win.json</c>
/// and <c>releases.win.json.sig</c> over HTTPS, verifies the ECDSA P-256 + SHA-256
/// signature over the exact raw bytes BEFORE parsing JSON, and validates PackageId,
/// full-package-only, 64-hex SHA256, and safe FileName (F6.2, F6.3).
/// </summary>
public sealed partial class SignedGitHubUpdateSource : IUpdateSource
{
    public const string DefaultRepositoryBaseUrl = "https://github.com/cyb3rtr4d3r/Winget-Updater";
    public const string ExpectedPackageId = "WingetUpdaterApp";
    public const int MaxFeedSizeBytes = 1024 * 1024; // 1 MB
    public const int MaxSignatureSizeBytes = 4096;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly string _repositoryBaseUrl;
    private readonly IReadOnlyList<string> _trustedPublicKeys;
    private readonly HttpClient _httpClient;
    private readonly TimeSpan _timeout;

    [GeneratedRegex(@"\A[0-9a-fA-F]{64}\z", RegexOptions.Compiled)]
    private static partial Regex Hex64Regex();

    public SignedGitHubUpdateSource(
        string repositoryBaseUrl = DefaultRepositoryBaseUrl,
        IReadOnlyList<string>? trustedPublicKeys = null,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? timeout = null)
    {
        EnsureHttpsUrl(repositoryBaseUrl);
        _repositoryBaseUrl = repositoryBaseUrl.TrimEnd('/');
        _trustedPublicKeys = trustedPublicKeys ?? ReleaseSignatureVerifier.TrustedPublicKeys;
        _httpClient = httpMessageHandler is not null
            ? new HttpClient(httpMessageHandler, disposeHandler: false)
            : new HttpClient();
        _timeout = timeout ?? DefaultTimeout;
        _httpClient.Timeout = _timeout;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WingetUpdater/1.0");
    }

    public string FeedUrl => $"{_repositoryBaseUrl}/releases/latest/download/releases.win.json";

    public string SignatureUrl => $"{_repositoryBaseUrl}/releases/latest/download/releases.win.json.sig";

    public string BuildPackageDownloadUrl(VelopackAsset asset)
    {
        ValidateFileName(asset.FileName);
        if (asset.Version is null)
        {
            throw new InvalidReleaseFeedException("Balíček v seznamu vydání nemá platnou verzi.");
        }

        string url = $"{_repositoryBaseUrl}/releases/download/v{asset.Version}/{Uri.EscapeDataString(asset.FileName)}";
        EnsureHttpsUrl(url);
        return url;
    }

    public async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger,
        string? appId,
        string channel,
        Guid? stagingId = null,
        VelopackAsset? latestLocalRelease = null)
    {
        byte[]? feedBytes = await DownloadBoundedBytesAsync(FeedUrl, MaxFeedSizeBytes, requireFound: true);
        if (feedBytes is null || feedBytes.Length == 0)
        {
            throw new InvalidReleaseFeedException("Seznam vydání je prázdný.");
        }

        byte[]? sigBytes = await DownloadBoundedBytesAsync(SignatureUrl, MaxSignatureSizeBytes, requireFound: false);
        if (sigBytes is null || sigBytes.Length == 0)
        {
            throw new UnsignedReleaseException(ReleaseSignatureVerifier.UnsignedReleaseErrorMessage);
        }

        string sigText = Encoding.UTF8.GetString(sigBytes).Trim();

        // CRITICAL (F6.2): Verify signature over raw downloaded bytes BEFORE JSON deserialization!
        if (!ReleaseSignatureVerifier.VerifySignature(feedBytes, sigText, _trustedPublicKeys))
        {
            throw new UnsignedReleaseException(ReleaseSignatureVerifier.UnsignedReleaseErrorMessage);
        }

        string json = Encoding.UTF8.GetString(feedBytes);
        VelopackAssetFeed feed;
        try
        {
            feed = VelopackAssetFeed.FromJson(json);
        }
        catch (Exception ex)
        {
            throw new InvalidReleaseFeedException($"Neplatný formát seznamu vydání: {ex.Message}");
        }

        return ValidateAndFilterFeed(feed);
    }

    public async Task DownloadReleaseEntry(
        IVelopackLogger logger,
        VelopackAsset releaseEntry,
        string localFile,
        Action<int> progress,
        CancellationToken cancelToken = default)
    {
        ValidateAsset(releaseEntry);
        string url = BuildPackageDownloadUrl(releaseEntry);

        // HttpClient.Timeout covers only the headers here; a stalled body is cancelled after _timeout without data.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancelToken);
        response.EnsureSuccessStatusCode();

        if (response.RequestMessage?.RequestUri is Uri finalUri &&
            !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidReleaseFeedException("Přesměrování mimo HTTPS není povoleno.");
        }

        long? totalBytes = response.Content.Headers.ContentLength;
        string? dir = Path.GetDirectoryName(localFile);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        stall.CancelAfter(_timeout);
        await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
        await using var output = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long totalRead = 0;
        int lastReported = -1;
        int read;
        while ((read = await input.ReadAsync(buffer, stall.Token)) > 0)
        {
            stall.CancelAfter(_timeout);
            await output.WriteAsync(buffer.AsMemory(0, read), cancelToken);
            totalRead += read;
            if (totalBytes is > 0)
            {
                int pct = (int)Math.Clamp(totalRead * 100 / totalBytes.Value, 0, 100);
                if (pct != lastReported)
                {
                    lastReported = pct;
                    progress(pct);
                }
            }
        }

        progress(100);
    }

    public static VelopackAssetFeed ValidateAndFilterFeed(VelopackAssetFeed feed)
    {
        if (feed.Assets is null || feed.Assets.Length == 0)
        {
            throw new InvalidReleaseFeedException("Seznam vydání neobsahuje žádné balíčky.");
        }

        var fullAssets = new List<VelopackAsset>();
        foreach (var asset in feed.Assets)
        {
            if (asset.Type != VelopackAssetType.Full)
            {
                continue;
            }

            ValidateAsset(asset);
            fullAssets.Add(asset);
        }

        if (fullAssets.Count == 0)
        {
            throw new InvalidReleaseFeedException("Seznam vydání neobsahuje žádný plný balíček.");
        }

        return new VelopackAssetFeed { Assets = fullAssets.ToArray() };
    }

    public static void ValidateAsset(VelopackAsset asset)
    {
        if (!string.Equals(asset.PackageId, ExpectedPackageId, StringComparison.Ordinal))
        {
            throw new InvalidReleaseFeedException($"Neplatné PackageId v seznamu vydání: '{asset.PackageId}'.");
        }

        if (asset.Type != VelopackAssetType.Full)
        {
            throw new InvalidReleaseFeedException("Rozdílové balíčky nejsou povoleny.");
        }

        if (string.IsNullOrWhiteSpace(asset.SHA256) || !Hex64Regex().IsMatch(asset.SHA256))
        {
            throw new InvalidReleaseFeedException("Balíček v seznamu vydání nemá platný 64znakový SHA-256 otisk.");
        }

        ValidateFileName(asset.FileName);
    }

    public static void ValidateFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidReleaseFeedException("Název souboru balíčku je prázdný.");
        }

        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains("..") || fileName.Contains(':'))
        {
            throw new InvalidReleaseFeedException($"Neplatný název souboru balíčku: '{fileName}'.");
        }

        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            throw new InvalidReleaseFeedException($"Název souboru balíčku nesmí obsahovat cestu: '{fileName}'.");
        }
    }

    private static void EnsureHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidReleaseFeedException("Aktualizační zdroj musí používat protokol HTTPS.");
        }
    }

    private async Task<byte[]?> DownloadBoundedBytesAsync(string url, int maxBytes, bool requireFound)
    {
        EnsureHttpsUrl(url);

        using var limit = new CancellationTokenSource(_timeout);
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        if (!requireFound && response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        if (response.RequestMessage?.RequestUri is Uri finalUri &&
            !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidReleaseFeedException("Přesměrování mimo HTTPS není povoleno.");
        }

        if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
        {
            throw new InvalidReleaseFeedException($"Stažený soubor překračuje povolený limit {maxBytes} bajtů.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, limit.Token)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new InvalidReleaseFeedException($"Stažený soubor překračuje povolený limit {maxBytes} bajtů.");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }
}
