using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using Velopack;
using Velopack.Sources;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

/// <summary>
/// Orchestrates Velopack self-updates using <see cref="SignedGitHubUpdateSource"/>,
/// respects <c>autoUpdateApp</c>, never downgrades, never interrupts running work,
/// and logs every attempt to <c>audit-log.jsonl</c> (F6.1–F6.8).
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    public const string PortableStatusMessage = "Přenosná verze se neaktualizuje sama";

    private readonly IUpdateSource _updateSource;
    private readonly IAuditLogService? _auditLogService;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Action? _onAuditRecorded;
    private readonly string _currentVersionText;
    private readonly UpdateManager? _updateManager;
    private readonly bool _isInstalled;

    private UpdateInfo? _pendingUpdateInfo;
    private VelopackAsset? _downloadedAsset;

    public AppUpdateService(
        IUpdateSource? updateSource = null,
        IAuditLogService? auditLogService = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        Action? onAuditRecorded = null,
        string? currentVersionText = null,
        bool? isInstalledOverride = null)
    {
        _updateSource = updateSource ?? new SignedGitHubUpdateSource();
        _auditLogService = auditLogService;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _onAuditRecorded = onAuditRecorded;
        _currentVersionText = currentVersionText ?? string.Empty;

        var options = new UpdateOptions
        {
            AllowVersionDowngrade = false
        };

        try
        {
            _updateManager = new UpdateManager(_updateSource, options);
            _isInstalled = isInstalledOverride ?? _updateManager.IsInstalled;
        }
        catch
        {
            _updateManager = null;
            _isInstalled = isInstalledOverride ?? false;
        }
    }

    public bool IsInstalled => _isInstalled;

    public string? ReadyVersion => _downloadedAsset?.Version?.ToString();

    public string? AvailableVersion => _pendingUpdateInfo?.TargetFullRelease?.Version?.ToString();

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        bool autoDownload,
        bool isManualCheck,
        CancellationToken cancellationToken = default)
    {
        if (!IsInstalled || _updateManager is null)
        {
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.PortableNotSupported,
                null,
                PortableStatusMessage);
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var updateInfo = await _updateManager.CheckForUpdatesAsync();
            if (updateInfo is null)
            {
                sw.Stop();
                RecordAudit("succeeded", null, 0, sw.ElapsedMilliseconds, null);
                return new AppUpdateCheckResult(
                    AppUpdateCheckStatus.UpToDate,
                    null,
                    "Aplikace je aktuální.");
            }

            _pendingUpdateInfo = updateInfo;
            string targetVer = updateInfo.TargetFullRelease.Version.ToString();

            if (!autoDownload)
            {
                sw.Stop();
                RecordAudit("succeeded", targetVer, 0, sw.ElapsedMilliseconds, null);
                return new AppUpdateCheckResult(
                    AppUpdateCheckStatus.UpdateAvailableNotDownloaded,
                    targetVer,
                    $"Je dostupná nová verze {targetVer}.");
            }

            await _updateManager.DownloadUpdatesAsync(updateInfo, cancelToken: cancellationToken);
            _downloadedAsset = updateInfo.TargetFullRelease;
            sw.Stop();
            RecordAudit("succeeded", targetVer, 0, sw.ElapsedMilliseconds, null);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.UpdateReadyToInstall,
                targetVer,
                $"Nová verze {targetVer} je připravená");
        }
        catch (UnsignedReleaseException ex)
        {
            sw.Stop();
            RecordAudit("failed", null, -2, sw.ElapsedMilliseconds, ex.Message);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.UnsignedOrInvalidSignature,
                null,
                ReleaseSignatureVerifier.UnsignedReleaseErrorMessage);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            sw.Stop();
            RecordAudit("failed", null, -1, sw.ElapsedMilliseconds, ex.Message);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.NetworkError,
                null,
                isManualCheck ? "Kontrola aktualizací se nezdařila (chyba sítě)." : string.Empty,
                IsSilentFailure: !isManualCheck);
        }
        catch (Exception ex)
        {
            sw.Stop();
            RecordAudit("failed", null, -1, sw.ElapsedMilliseconds, ex.Message);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.Error,
                null,
                SecurityStatusService.TruncateText(ex.Message) ?? "Kontrola aktualizací selhala.");
        }
    }

    public async Task<AppUpdateCheckResult> DownloadAvailableUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (!IsInstalled || _updateManager is null)
        {
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.PortableNotSupported,
                null,
                PortableStatusMessage);
        }

        if (_pendingUpdateInfo is null)
        {
            return await CheckForUpdatesAsync(autoDownload: true, isManualCheck: true, cancellationToken);
        }

        var sw = Stopwatch.StartNew();
        string targetVer = _pendingUpdateInfo.TargetFullRelease.Version.ToString();
        try
        {
            await _updateManager.DownloadUpdatesAsync(_pendingUpdateInfo, cancelToken: cancellationToken);
            _downloadedAsset = _pendingUpdateInfo.TargetFullRelease;
            sw.Stop();
            RecordAudit("succeeded", targetVer, 0, sw.ElapsedMilliseconds, null);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.UpdateReadyToInstall,
                targetVer,
                $"Nová verze {targetVer} je připravená");
        }
        catch (Exception ex)
        {
            sw.Stop();
            RecordAudit("failed", targetVer, -1, sw.ElapsedMilliseconds, ex.Message);
            return new AppUpdateCheckResult(
                AppUpdateCheckStatus.Error,
                targetVer,
                SecurityStatusService.TruncateText(ex.Message) ?? "Stažení aktualizace selhalo.");
        }
    }

    public bool TryApplyUpdateAndRestart(Func<bool> isWorkRunning)
    {
        if (!IsInstalled || _updateManager is null || _downloadedAsset is null)
        {
            return false;
        }

        if (isWorkRunning())
        {
            return false;
        }

        _updateManager.ApplyUpdatesAndRestart(_downloadedAsset);
        return true;
    }

    public bool TryScheduleApplyOnExit(Func<bool> isWorkRunning) => TrySchedule(isWorkRunning, restartArgs: null);

    public bool TryScheduleApplyAndRestart(Func<bool> isWorkRunning, string[] restartArgs) => TrySchedule(isWorkRunning, restartArgs);

    private bool TrySchedule(Func<bool> isWorkRunning, string[]? restartArgs)
    {
        if (!IsInstalled || _updateManager is null || _downloadedAsset is null)
        {
            return false;
        }

        if (isWorkRunning())
        {
            return false;
        }

        _updateManager.WaitExitThenApplyUpdates(_downloadedAsset, silent: true, restart: restartArgs is not null, restartArgs: restartArgs);
        return true;
    }

    private void RecordAudit(string status, string? toVersion, int exitCode, long durationMs, string? error)
    {
        if (_auditLogService is null)
        {
            return;
        }

        _auditLogService.Append(new AuditLogEntry
        {
            Timestamp = _utcNowProvider().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Variant = "wpf",
            Action = "app-update",
            PackageId = SignedGitHubUpdateSource.ExpectedPackageId,
            PackageName = "Winget-Updater",
            FromVersion = string.IsNullOrWhiteSpace(_currentVersionText) ? null : _currentVersionText,
            ToVersion = toVersion,
            Source = "github-releases",
            Status = status,
            ExitCode = exitCode,
            DurationMs = durationMs,
            ErrorMessage = string.IsNullOrWhiteSpace(error) ? null : SecurityStatusService.TruncateText(error)
        });

        _onAuditRecorded?.Invoke();
    }
}
