namespace WingetUpdater.Models;

public sealed record AppSettings
{
    public bool UseSilent { get; init; } = true;
    public bool AcceptPackageAgreements { get; init; } = true;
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

    /// <summary><c>auto</c>, <c>file</c> or <c>off</c>; missing in files written before v0.9.0.</summary>
    public string? SecurityAgentMode { get; init; }

    public string AccentSource { get; init; } = "app";
    public string BackupMode { get; init; } = "auto";
    public int BackupMaxAgeDays { get; init; } = 3;
    public bool AutoUpdateApp { get; init; } = true;

    /// <summary><c>null</c> = not decided yet, the app offers it.</summary>
    public bool? RunInBackground { get; init; }

    public bool TrayHintShown { get; init; }
    public bool NotifyFindings { get; init; } = true;
    public bool NotifyBackups { get; init; } = true;
    public bool NotifyUpdates { get; init; } = true;

    /// <summary>Without a stored mode, a manually chosen file stays in use and everything else becomes automatic.</summary>
    public static string NormalizeSecurityAgentMode(string? mode, string? configPath)
    {
        bool hasFile = !string.IsNullOrWhiteSpace(configPath);
        return mode?.Trim().ToLowerInvariant() switch
        {
            "off" => "off",
            "auto" => "auto",
            _ => hasFile ? "file" : "auto"
        };
    }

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
