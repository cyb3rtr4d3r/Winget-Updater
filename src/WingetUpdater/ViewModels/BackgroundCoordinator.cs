using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

/// <summary>Periodic work of the running app. Called on the UI thread once per <see cref="BackgroundSchedule.TickInterval"/>.</summary>
public sealed class BackgroundCoordinator(
    MainViewModel main,
    BackgroundSchedule schedule,
    Func<bool> isWindowHidden,
    Action<AppNotification> notify,
    Action exitForUpdate,
    Func<DateTimeOffset>? utcNowProvider = null)
{
    public static readonly TimeSpan UpdateRetryInterval = TimeSpan.FromHours(24);

    private readonly Func<DateTimeOffset> _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    private bool _isRunning;

    public void MarkAllDone() => schedule.MarkAllDone(_utcNow());

    public async Task TickAsync()
    {
        schedule.Tick(_utcNow());
        if (_isRunning)
        {
            return;
        }

        _isRunning = true;
        try
        {
            RemindOfRestart();

            bool refreshed = false;
            if (schedule.TakeStatus(_utcNow()))
            {
                await RefreshStatusAsync();
                refreshed = true;
            }

            // A refresh clears the selection, so never under the user's hands.
            if (isWindowHidden() && !main.IsBusy && schedule.TakeWinget(_utcNow(), main.LastWingetCheck?.CheckedAt))
            {
                await main.RefreshAsync();
                refreshed = true;
            }

            if (main.Settings.IsInstalledMode && schedule.TakeAppUpdate(_utcNow()))
            {
                await main.Settings.CheckForAppUpdatesAsync(isManualCheck: false);
            }

            if (refreshed && isWindowHidden())
            {
                NotifyOfFindings();
            }

            ReplaceVersionWhenHidden();
        }
        finally
        {
            _isRunning = false;
        }
    }

    /// <summary>The user asked from the notification area, so the answer always comes.</summary>
    public async Task CheckNowAsync()
    {
        await RefreshStatusAsync();
        await main.RefreshAsync();
        notify(new AppNotification(
            "Kontrola dokončena",
            $"{main.Findings.SummaryHeadline}{Environment.NewLine}{main.StatusMessage}",
            AppPage.Findings));
    }

    public async Task RefreshStatusAsync()
    {
        var security = main.Security;
        if ((security.IsConfigured || security.IsAutomaticMode) && !security.IsLoading && !security.IsAuditRunning)
        {
            await security.RefreshAsync();
        }

        await main.Home.RefreshBackupStatusAsync();

        // Findings also change with time alone, e.g. when an acknowledgement expires.
        main.Findings.Reevaluate();
    }

    private void NotifyOfFindings()
    {
        if (!main.Background.IsEnabled)
        {
            return;
        }

        var state = main.Findings.State;
        var (notification, notified) = NotificationPlanner.Plan(main.Findings.Findings, main.CurrentSettings, state.Notified, _utcNow());
        if (notification is null)
        {
            return;
        }

        main.Findings.UpdateState(s => s with { Notified = notified });
        notify(notification);
    }

    private void RemindOfRestart()
    {
        if (main.Background.IsEnabled && main.Findings.TakeDueReminder())
        {
            notify(new AppNotification(
                "Počítač čeká na restart",
                "Připomenutí, o které jste požádali. Restart spustíte na stránce Nálezy.",
                AppPage.Findings));
        }
    }

    private void ReplaceVersionWhenHidden()
    {
        string? version = main.Settings.ReadyAppUpdateVersion;
        if (version is null || !main.Background.IsEnabled || !isWindowHidden() || main.IsBusy || main.IsAnyWorkRunning)
        {
            return;
        }

        var last = main.Findings.State.LastUpdateAttempt;
        var now = _utcNow();
        if (last?.Version == version && (now - last.At).Duration() < UpdateRetryInterval)
        {
            return;
        }

        main.Findings.UpdateState(s => s with { LastUpdateAttempt = new UpdateAttempt(version, now) });
        if (main.Settings.TryScheduleAppUpdateInBackground())
        {
            exitForUpdate();
        }
    }
}
