namespace WingetUpdater.Models;

public enum PackageUpgradeStatus
{
    Pending,
    Queued,
    Running,
    Succeeded,
    Failed,
    Skipped,
    Cancelled
}
