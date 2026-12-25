using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface ISecurityStatusService
{
    DateTimeOffset UtcNow { get; }

    bool IsRunningAsAdministrator();

    Task<SecurityConfigLoadResult> LoadConfigAsync(
        string configFilePath,
        CancellationToken cancellationToken = default);

    Task<SecurityStatusLoadResult> LoadStatusAsync(
        string statusFilePath,
        CancellationToken cancellationToken = default);

    Task<SecurityTaskRunResult> RunAuditTaskAsync(
        string taskName,
        CancellationToken cancellationToken = default);

    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default);

    void OpenPortalUrl(string portalUrl);
}
