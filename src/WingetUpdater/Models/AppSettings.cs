namespace WingetUpdater.Models;

public sealed record AppSettings
{
    public bool UseSilent { get; init; } = true;
    public bool AcceptPackageAgreements { get; init; } = true;
    public bool IncludeUnknown { get; init; }
    public bool ShowPinned { get; init; } = true;
    public string ThemePreference { get; init; } = "System";
    public double? WindowWidth { get; init; }
    public double? WindowHeight { get; init; }
    public double? WindowLeft { get; init; }
    public double? WindowTop { get; init; }
    public bool IsWindowMaximized { get; init; }
    public string SortColumn { get; init; } = "Name";
    public bool SortDescending { get; init; }
    public string? SecurityAgentConfig { get; init; }
    public string AccentSource { get; init; } = "app";
    public string BackupMode { get; init; } = "auto";
    public int BackupMaxAgeDays { get; init; } = 3;
    public bool AutoUpdateApp { get; init; } = true;

    public static string NormalizeAccentSource(string? value)
    {
        return string.Equals(value?.Trim(), "windows", StringComparison.OrdinalIgnoreCase)
            ? "windows"
            : "app";
    }

    public static string NormalizeBackupMode(string? value)
    {
        string? trimmed = value?.Trim();
        if (string.Equals(trimmed, "external", StringComparison.OrdinalIgnoreCase))
        {
            return "external";
        }

        if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
        {
            return "off";
        }

        return "auto";
    }

    public static int NormalizeBackupMaxAgeDays(int value) => Math.Clamp(value, 1, 30);
}
