namespace WingetUpdater.Models;

public sealed record PackageUpgradeResult(
    bool Success,
    int ExitCode,
    string? ErrorMessage = null);
