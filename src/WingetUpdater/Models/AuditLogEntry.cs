using System.Globalization;

namespace WingetUpdater.Models;

public sealed record AuditLogEntry
{
    public string Timestamp { get; init; } = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    public string Variant { get; init; } = "wpf";
    public string Action { get; init; } = "upgrade";
    public string PackageId { get; init; } = string.Empty;
    public string PackageName { get; init; } = string.Empty;
    public string? FromVersion { get; init; }
    public string? ToVersion { get; init; }
    public string Source { get; init; } = string.Empty;
    public string Status { get; init; } = "succeeded";
    public int ExitCode { get; init; }
    public long DurationMs { get; init; }
    public string? ErrorMessage { get; init; }
}
