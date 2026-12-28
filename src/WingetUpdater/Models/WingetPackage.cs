namespace WingetUpdater.Models;

public sealed record WingetPackage(
    string Name,
    string Id,
    string CurrentVersion,
    string AvailableVersion,
    string Source,
    bool IsPinned = false,
    string? PinType = null)
{
    public bool IsVersionKnown => IsKnownVersion(CurrentVersion);

    /// <summary>Winget prints the untranslated word "Unknown"; "&lt; 1.2.3" counts as known.</summary>
    public static bool IsKnownVersion(string? version) =>
        !string.IsNullOrWhiteSpace(version)
        && !string.Equals(version.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);
}
