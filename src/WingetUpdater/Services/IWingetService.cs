using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IWingetService
{
    Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(
        bool includeUnknown,
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default);

    Task<PackageUpgradeResult> UpgradePackageAsync(
        WingetPackage package,
        UpgradeOptions options,
        Action<string> onLog,
        CancellationToken cancellationToken = default);
}
