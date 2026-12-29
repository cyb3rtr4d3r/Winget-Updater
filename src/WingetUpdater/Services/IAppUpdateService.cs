namespace WingetUpdater.Services;

public enum AppUpdateCheckStatus
{
    PortableNotSupported,
    UpToDate,
    UpdateAvailableNotDownloaded,
    UpdateReadyToInstall,
    UnsignedOrInvalidSignature,
    NetworkError,
    Error
}

public sealed record AppUpdateCheckResult(
    AppUpdateCheckStatus Status,
    string? TargetVersion,
    string Message,
    bool IsSilentFailure = false);

public interface IAppUpdateService
{
    bool IsInstalled { get; }

    string? ReadyVersion { get; }

    string? AvailableVersion { get; }

    Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        bool autoDownload,
        bool isManualCheck,
        CancellationToken cancellationToken = default);

    Task<AppUpdateCheckResult> DownloadAvailableUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Restarts and applies the downloaded update ONLY if <paramref name="isWorkRunning"/> returns false.
    /// Returns false if deferred because work is running or no update is ready.
    /// </summary>
    bool TryApplyUpdateAndRestart(Func<bool> isWorkRunning);

    /// <summary>
    /// Schedules the downloaded update to apply on exit without restarting, if ready and no work is running.
    /// </summary>
    bool TryScheduleApplyOnExit(Func<bool> isWorkRunning);

    /// <summary>
    /// Schedules the downloaded update to apply once the app exits and to start it again with <paramref name="restartArgs"/>.
    /// The caller then closes the app normally.
    /// </summary>
    bool TryScheduleApplyAndRestart(Func<bool> isWorkRunning, string[] restartArgs);
}
