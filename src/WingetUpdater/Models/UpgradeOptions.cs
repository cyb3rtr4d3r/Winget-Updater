namespace WingetUpdater.Models;

public sealed record UpgradeOptions(
    bool Silent = true,
    bool AcceptPackageAgreements = true,
    bool IncludeUnknown = false);
