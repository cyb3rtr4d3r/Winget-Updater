using System.IO;
using Microsoft.Win32;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using WingetUpdater.Views;
using WingetUpdater.Views.Pages;
using Xunit;
using static WingetUpdater.Tests.NavigationRedesignTests;

namespace WingetUpdater.Tests;

public sealed class BackgroundRunTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time");

    // --- Schedule ---

    private static BackgroundSchedule Schedule(bool background = false, double delayMinutes = 4) =>
        new(Start, background, () => TimeSpan.FromMinutes(delayMinutes));

    [Fact]
    public void Schedule_RepeatsStatusEvery15Minutes()
    {
        var schedule = Schedule();
        Assert.True(schedule.TakeStatus(Start));
        Assert.False(schedule.TakeStatus(Start.AddMinutes(14)));
        Assert.True(schedule.TakeStatus(Start.AddMinutes(15)));
    }

    [Fact]
    public void Schedule_StartedInBackground_WaitsForRandomDelay()
    {
        var schedule = Schedule(background: true);
        Assert.False(schedule.TakeStatus(Start.AddMinutes(3)));
        Assert.True(schedule.TakeStatus(Start.AddMinutes(4)));
    }

    [Fact]
    public void Schedule_TimeJumpMeansWakeUp_AndDelaysChecks()
    {
        var schedule = Schedule();
        Assert.True(schedule.TakeStatus(Start));
        var woke = Start.AddHours(9);
        schedule.Tick(woke);
        Assert.False(schedule.TakeStatus(woke));

        for (int minute = 1; minute < 4; minute++)
        {
            schedule.Tick(woke.AddMinutes(minute));
            Assert.False(schedule.TakeStatus(woke.AddMinutes(minute)));
        }

        schedule.Tick(woke.AddMinutes(4));
        Assert.True(schedule.TakeStatus(woke.AddMinutes(4)));
    }

    [Fact]
    public void Schedule_ClockMovedBack_DoesNotBlockChecks()
    {
        var schedule = Schedule();
        Assert.True(schedule.TakeStatus(Start));
        var earlier = Start.AddDays(-3);
        schedule.Tick(earlier);
        Assert.False(schedule.TakeStatus(earlier));
        Assert.True(schedule.TakeStatus(earlier.AddMinutes(4)));
    }

    [Fact]
    public void Schedule_WingetOnceADay_FailureRetriedLater()
    {
        var schedule = Schedule();
        Assert.False(schedule.TakeWinget(Start, lastSuccess: Start.AddHours(-23)));
        Assert.True(schedule.TakeWinget(Start, lastSuccess: Start.AddHours(-24)));
        // Still no success
        Assert.False(schedule.TakeWinget(Start.AddHours(3), lastSuccess: Start.AddHours(-24)));
        Assert.True(schedule.TakeWinget(Start.AddHours(4), lastSuccess: Start.AddHours(-24)));
        // A successful check stored with a wrong clock
        Assert.True(schedule.TakeWinget(Start.AddHours(8), lastSuccess: Start.AddYears(1)));
        Assert.True(Schedule().TakeWinget(Start, lastSuccess: null));
    }

    // --- Notifications ---

    private static SecurityFinding Finding(string code, string? detail = null, FindingSeverity severity = FindingSeverity.Warning) =>
        new(code, severity, $"Title {code}", "Action", Detail: detail);

    private static readonly Dictionary<string, DateTimeOffset> NoHistory = [];

    [Fact]
    public void Notification_JoinsEvents_AndNeverShowsDetail()
    {
        SecurityFinding[] findings =
        [
            Finding(FindingCodes.Smb1),
            Finding(FindingCodes.BackupResult("Job"), detail: @"\\server\share is full"),
            Finding(FindingCodes.OutdatedPrograms),
            Finding(FindingCodes.SecureBoot)
        ];
        var (notification, notified) = NotificationPlanner.Plan(findings, new AppSettings(), NoHistory, Start);

        Assert.NotNull(notification);
        Assert.Equal("Nové nálezy: 4", notification.Title);
        Assert.Equal(4, notification.Text.Split(Environment.NewLine).Length);
        Assert.EndsWith("a další: 1", notification.Text);
        Assert.DoesNotContain("server", notification.Text);
        Assert.Equal(AppPage.Findings, notification.Page);
        Assert.Equal(4, notified.Count);
    }

    [Fact]
    public void Notification_SameCodeAgainAfterSevenDays()
    {
        SecurityFinding[] findings = [Finding(FindingCodes.Smb1)];
        var (_, notified) = NotificationPlanner.Plan(findings, new AppSettings(), NoHistory, Start);

        Assert.Null(NotificationPlanner.Plan(findings, new AppSettings(), notified, Start.AddDays(6.9)).Notification);
        // Resolved and back within the week is still the same finding
        var (none, kept) = NotificationPlanner.Plan([], new AppSettings(), notified, Start.AddDays(3));
        Assert.Null(none);
        Assert.Null(NotificationPlanner.Plan(findings, new AppSettings(), kept, Start.AddDays(4)).Notification);
        Assert.NotNull(NotificationPlanner.Plan(findings, new AppSettings(), notified, Start.AddDays(7)).Notification);
        // Stored with a wrong clock
        Assert.NotNull(NotificationPlanner.Plan(findings, new AppSettings(), notified, Start.AddDays(-30)).Notification);
    }

    [Fact]
    public void Notification_EachKindCanBeTurnedOff()
    {
        SecurityFinding[] findings =
            [Finding(FindingCodes.Smb1), Finding(FindingCodes.BackupAge("Job")), Finding(FindingCodes.OutdatedPrograms)];

        string[] Codes(AppSettings settings) =>
            NotificationPlanner.Plan(findings, settings, NoHistory, Start).Notified.Keys.Order().ToArray();

        Assert.DoesNotContain(FindingCodes.Smb1, Codes(new AppSettings { NotifyFindings = false }));
        Assert.DoesNotContain(FindingCodes.BackupAge("Job"), Codes(new AppSettings { NotifyBackups = false }));
        Assert.DoesNotContain(FindingCodes.OutdatedPrograms, Codes(new AppSettings { NotifyUpdates = false }));
        Assert.Equal(3, Codes(new AppSettings()).Length);
    }

    [Fact]
    public void Notification_OnlyUpdates_OpensUpdatesPage()
    {
        var (notification, _) = NotificationPlanner.Plan([Finding(FindingCodes.OutdatedPrograms)], new AppSettings(), NoHistory, Start);
        Assert.Equal(AppPage.Updates, notification!.Page);
        Assert.Equal("Dostupné aktualizace", notification.Title);
    }

    [Fact]
    public void TrayText_IsShortenedToLimit()
    {
        Assert.Equal("abc", TrayIcon.Shorten("abc", 3));
        Assert.Equal("ab…", TrayIcon.Shorten("abcd", 3));
    }

    // --- Restart reminders ---

    [Theory]
    [InlineData("2026-12-29T18:59:00Z", true)]
    [InlineData("2026-12-29T19:00:00Z", false)]
    [InlineData("2026-12-29T22:59:00Z", false)]
    [InlineData("2026-12-29T23:01:00Z", true)]
    public void Reminder_TonightOnlyBeforeEightLocalTime(string now, bool expected) =>
        Assert.Equal(expected, RestartReminders.CanRemindToday(DateTimeOffset.Parse(now), Zone));

    [Fact]
    public void Reminder_TomorrowKeepsLocalHourAcrossDstChange()
    {
        var beforeChange = new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2027, 3, 27, 19, 0, 0, TimeSpan.Zero), RestartReminders.GetTime(beforeChange, Zone, 0).ToUniversalTime());
        Assert.Equal(new DateTimeOffset(2027, 3, 28, 18, 0, 0, TimeSpan.Zero), RestartReminders.GetTime(beforeChange, Zone, 1).ToUniversalTime());
    }

    [Fact]
    public void Reminder_Decisions()
    {
        var reminder = new RestartReminder(Start, Start.AddHours(7));
        var longAgo = Start.AddDays(-5);

        Assert.Equal(ReminderDecision.Wait, RestartReminders.Decide(reminder, Start.AddHours(6), longAgo, true));
        Assert.Equal(ReminderDecision.Remind, RestartReminders.Decide(reminder, Start.AddHours(7), longAgo, true));
        // Missed while asleep, status not loaded yet
        Assert.Equal(ReminderDecision.Remind, RestartReminders.Decide(reminder, Start.AddHours(20), longAgo, null));
        Assert.Equal(ReminderDecision.Drop, RestartReminders.Decide(reminder, Start.AddHours(7), Start.AddHours(1), true));
        Assert.Equal(ReminderDecision.Drop, RestartReminders.Decide(reminder, Start.AddHours(1), longAgo, false));
        Assert.Equal(ReminderDecision.Drop, RestartReminders.Decide(reminder, Start.AddDays(-30), null, true));
    }

    [Fact]
    public void RestartCommand_UsesFullPathAndNeverForces()
    {
        Assert.True(Path.IsPathFullyQualified(RestartService.ExecutablePath));
        Assert.Equal("shutdown.exe", Path.GetFileName(RestartService.ExecutablePath));
        Assert.DoesNotContain("/f", RestartService.Arguments);
    }

    // --- Autostart ---

    [Fact]
    public void AutoStart_WritesQuotedCommandAndRemovesIt()
    {
        string keyPath = $@"Software\Winget-Updater-Tests-{Guid.NewGuid():N}";
        try
        {
            var service = new AutoStartService(@"C:\Demo Folder\App.exe", keyPath);
            Assert.False(service.IsRegistered);
            Assert.True(service.TryUnregister());
            Assert.True(service.TryRegister());
            Assert.True(service.IsRegistered);
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath)!)
            {
                Assert.Equal("\"C:\\Demo Folder\\App.exe\" --background", key.GetValue(AutoStartService.ValueName));
            }

            Assert.True(service.TryUnregister());
            Assert.False(service.IsRegistered);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    private sealed class FakeAutoStart : IAutoStartService
    {
        public bool IsRegistered { get; set; }
        public bool Fails { get; set; }

        public bool TryRegister()
        {
            IsRegistered |= !Fails;
            return !Fails;
        }

        public bool TryUnregister()
        {
            IsRegistered &= Fails;
            return !Fails;
        }
    }

    private static (BackgroundViewModel Vm, InMemorySettingsService Settings) Background(IAutoStartService? autoStart, bool? stored = null)
    {
        var settings = new InMemorySettingsService { Stored = new AppSettings { RunInBackground = stored } };
        return (new BackgroundViewModel(new AppSettingsStore(settings), autoStart), settings);
    }

    [Fact]
    public void Offer_IsAnsweredOnce()
    {
        var autoStart = new FakeAutoStart();
        var (vm, settings) = Background(autoStart);
        Assert.True(vm.ShowOffer);
        vm.DeclineCommand.Execute(null);
        Assert.False(vm.ShowOffer);
        Assert.False(vm.IsEnabled);
        Assert.False(settings.Stored.RunInBackground);

        vm.IsEnabled = true;
        Assert.True(autoStart.IsRegistered);
        Assert.True(settings.Stored.RunInBackground);
    }

    [Fact]
    public void Offer_NotShownForPortableApp()
    {
        var (vm, _) = Background(null);
        Assert.False(vm.ShowOffer);
        vm.IsEnabled = true;
        Assert.False(vm.IsEnabled);
    }

    [Fact]
    public void Enable_RegistryFailure_IsReportedAndNothingStored()
    {
        var (vm, settings) = Background(new FakeAutoStart { Fails = true });
        vm.EnableCommand.Execute(null);
        Assert.False(vm.IsEnabled);
        Assert.True(vm.HasError);
        Assert.True(vm.ShowOffer);
        Assert.Null(settings.Stored.RunInBackground);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, null, false)]  // reinstalled: offered again
    [InlineData(null, true, true, true)]    // settings imported or lost
    [InlineData(false, true, false, false)]
    [InlineData(null, false, null, false)]
    public void SettingAndRegistry_AreReconciled(bool? stored, bool registered, bool? expectedStored, bool expectedRegistered)
    {
        var autoStart = new FakeAutoStart { IsRegistered = registered };
        var (vm, settings) = Background(autoStart, stored);
        Assert.Equal(expectedStored, settings.Stored.RunInBackground);
        Assert.Equal(expectedRegistered, autoStart.IsRegistered);
        Assert.Equal(expectedRegistered, vm.IsEnabled);
    }

    // --- Single instance ---

    [Fact]
    public void SecondInstance_AsksFirstToShow_AndEnds()
    {
        string name = $"Winget-Updater-Test-{Guid.NewGuid():N}";
        using var shown = new AutoResetEvent(false);
        using var first = SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.Zero);
        Assert.NotNull(first);
        first.Listen(() => shown.Set());

        Assert.True(OnOtherThread(() => SingleInstance.TryAcquire(name, askToShow: true, TimeSpan.Zero) is null));
        Assert.True(shown.WaitOne(TimeSpan.FromSeconds(10)));

        // A second start after sign-in stays silent
        Assert.True(OnOtherThread(() => SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.Zero) is null));
        Assert.False(shown.WaitOne(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void CrashedInstance_DoesNotBlockNextStart()
    {
        string name = $"Winget-Updater-Test-{Guid.NewGuid():N}";
        // Keeps the mutex alive while its owner thread ends without releasing it
        using var handle = new Mutex(false, $@"Local\{name}");
        OnOtherThread(() => SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.Zero) is not null);

        using var next = SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.Zero);
        Assert.NotNull(next);
    }

    [Fact]
    public void NewInstance_WaitsForClosingOne()
    {
        string name = $"Winget-Updater-Test-{Guid.NewGuid():N}";
        using var acquired = new ManualResetEventSlim();
        var closing = new Thread(() =>
        {
            using var old = SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.Zero);
            acquired.Set();
            Thread.Sleep(500);
        });
        closing.Start();
        acquired.Wait();

        using var next = SingleInstance.TryAcquire(name, askToShow: false, TimeSpan.FromSeconds(10));
        Assert.NotNull(next);
        closing.Join();
    }

    private static bool OnOtherThread(Func<bool> action)
    {
        bool result = false;
        var thread = new Thread(() => result = action());
        thread.Start();
        thread.Join();
        return result;
    }

    // --- Coordinator ---

    private sealed class FakeUpdateService : IAppUpdateService
    {
        public bool IsInstalled => true;
        public string? ReadyVersion { get; set; }
        public string? AvailableVersion => null;
        public int Checks { get; private set; }
        public string[]? RestartArgs { get; private set; }

        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(bool autoDownload, bool isManualCheck, CancellationToken cancellationToken = default)
        {
            Checks++;
            return Task.FromResult(ReadyVersion is null
                ? new AppUpdateCheckResult(AppUpdateCheckStatus.UpToDate, null, "OK")
                : new AppUpdateCheckResult(AppUpdateCheckStatus.UpdateReadyToInstall, ReadyVersion, "Ready"));
        }

        public Task<AppUpdateCheckResult> DownloadAvailableUpdateAsync(CancellationToken cancellationToken = default) =>
            CheckForUpdatesAsync(true, true, cancellationToken);

        public bool TryApplyUpdateAndRestart(Func<bool> isWorkRunning) => false;

        public bool TryScheduleApplyOnExit(Func<bool> isWorkRunning) => false;

        public bool TryScheduleApplyAndRestart(Func<bool> isWorkRunning, string[] restartArgs)
        {
            RestartArgs = restartArgs;
            return !isWorkRunning();
        }
    }

    private sealed class MemoryStateStore : IFindingsStateStore
    {
        public FindingsState State { get; private set; } = new();
        public FindingsState Load() => State;
        public void Save(FindingsState state) => State = state;
    }

    private sealed class FakeRestart : IRestartService
    {
        public int Count { get; private set; }
        public void Restart() => Count++;
    }

    private sealed class PendingRestartSecurity : ISecurityStatusService
    {
        public DateTimeOffset UtcNow => Start;
        public bool IsRunningAsAdministrator() => false;
        public Task<SecurityConfigLoadResult> LoadConfigAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new SecurityConfigLoadResult(
                SecurityLoadStatus.Ok,
                new SecurityAgentConfig { Schema = 1, TaskName = @"\Example\Audit", StatusFile = @"C:\Demo\status.json" },
                null));
        public Task<SecurityStatusLoadResult> LoadStatusAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new SecurityStatusLoadResult(
                SecurityLoadStatus.Ok,
                new SecurityStatus
                {
                    Schema = 1,
                    CollectedAt = Start.AddHours(-1),
                    LastAttempt = new SecurityLastAttempt { At = Start.AddHours(-1), Ok = true },
                    Updates = new SecurityUpdatesInfo { LastInstall = Start, RebootPending = true }
                },
                null));
        public Task<SecurityTaskRunResult> RunAuditTaskAsync(string taskName, CancellationToken ct = default) =>
            Task.FromResult(new SecurityTaskRunResult(true, 0, null));
        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default) => Task.CompletedTask;
        public void OpenPortalUrl(string url) { }
    }

    private sealed class Rig
    {
        public DateTimeOffset Now = Start;
        public DateTimeOffset LastBoot = Start.AddDays(-2);
        public bool Hidden = true;
        public bool Confirms = true;
        public int Exits;
        public readonly StubWingetService Winget = new();
        public readonly FakeUpdateService Update = new();
        public readonly MemoryStateStore State = new();
        public readonly FakeRestart Restart = new();
        public readonly List<AppNotification> Notifications = [];
        public readonly MainViewModel Main;
        public readonly BackgroundCoordinator Coordinator;

        public Rig(bool enabled = true)
        {
            Main = new MainViewModel(
                Winget,
                new InMemorySettingsService
                {
                    Stored = new AppSettings
                    {
                        RunInBackground = enabled,
                        SecurityAgentConfig = @"C:\Demo\gui.json",
                        SecurityAgentMode = "file",
                        BackupMode = "off"
                    }
                },
                _ => { },
                new InMemoryAuditLogService(),
                new PendingRestartSecurity(),
                applyAppearanceAction: (_, _) => { },
                utcNowProvider: () => Now,
                appUpdateService: Update,
                findingsStateStore: State,
                autoStartService: new FakeAutoStart { IsRegistered = enabled },
                restartService: Restart,
                confirm: _ => Confirms,
                lastBootProvider: () => LastBoot,
                timeZone: Zone);
            Coordinator = new BackgroundCoordinator(
                Main,
                new BackgroundSchedule(Start, false, () => TimeSpan.Zero),
                () => Hidden,
                Notifications.Add,
                () => Exits++,
                () => Now);
        }

        public SecurityFinding? RestartFinding => Main.Findings.Findings.FirstOrDefault(f => f.HasRestartAction);
    }

    [Fact]
    public async Task HiddenTick_ChecksEverything_AndNotifiesOnce()
    {
        var rig = new Rig();
        rig.Winget.Packages = [new("App One", "One.App", "1.0", "2.0", "winget")];
        await rig.Coordinator.TickAsync();

        var notification = Assert.Single(rig.Notifications);
        Assert.Contains("Systém čeká na restart", notification.Text);
        Assert.Contains("1 zastaralý program", notification.Text);
        Assert.Equal(1, rig.Update.Checks);
        Assert.Contains(FindingCodes.OutdatedPrograms, rig.State.State.Notified.Keys);

        rig.Now = Start.AddMinutes(15);
        await rig.Coordinator.TickAsync();
        Assert.Single(rig.Notifications);
        Assert.Equal(1, rig.Update.Checks);
    }

    [Fact]
    public async Task VisibleWindow_KeepsSelectionAndStaysQuiet()
    {
        var rig = new Rig { Hidden = false };
        rig.Winget.Packages = [new("App One", "One.App", "1.0", "2.0", "winget")];
        rig.Update.ReadyVersion = "9.9.9";
        await rig.Coordinator.TickAsync();

        Assert.Empty(rig.Main.Packages);
        Assert.Empty(rig.Notifications);
        Assert.Equal(0, rig.Exits);
        Assert.NotNull(rig.RestartFinding);
    }

    [Fact]
    public async Task AcknowledgedFinding_IsNeverNotified()
    {
        var rig = new Rig { Hidden = false };
        await rig.Coordinator.TickAsync();
        foreach (var finding in rig.Main.Findings.Findings.ToList())
        {
            rig.Main.Findings.AcknowledgeMonthCommand.Execute(finding);
        }

        rig.Hidden = true;
        rig.Now = Start.AddMinutes(15);
        await rig.Coordinator.TickAsync();
        Assert.Empty(rig.Notifications);
    }

    [Fact]
    public async Task ReadyVersion_ReplacedWhenHidden_ButNotOverAndOver()
    {
        var rig = new Rig();
        rig.Update.ReadyVersion = "9.9.9";
        await rig.Coordinator.TickAsync();

        Assert.Equal(1, rig.Exits);
        Assert.Equal(["--background"], rig.Update.RestartArgs!);
        Assert.Equal("9.9.9", rig.State.State.LastUpdateAttempt!.Version);

        rig.Now = Start.AddHours(1);
        await rig.Coordinator.TickAsync();
        Assert.Equal(1, rig.Exits);
        rig.Now = Start.AddHours(24);
        await rig.Coordinator.TickAsync();
        Assert.Equal(2, rig.Exits);
    }

    [Fact]
    public async Task ReadyVersion_WithoutBackgroundRun_WaitsForUser()
    {
        var rig = new Rig(enabled: false);
        rig.Update.ReadyVersion = "9.9.9";
        await rig.Coordinator.TickAsync();
        Assert.Equal(0, rig.Exits);
        Assert.Empty(rig.Notifications);
    }

    [Fact]
    public async Task CheckNow_AlwaysAnswers()
    {
        var rig = new Rig();
        await rig.Coordinator.CheckNowAsync();
        await rig.Coordinator.CheckNowAsync();
        Assert.Equal(2, rig.Notifications.Count);
        Assert.All(rig.Notifications, n => Assert.Equal("Kontrola dokončena", n.Title));
    }

    [Fact]
    public async Task RestartReminder_ComesOnceAndAppNeverRestartsByItself()
    {
        var rig = new Rig { Hidden = false };
        await rig.Coordinator.TickAsync();
        var findings = rig.Main.Findings;
        Assert.True(findings.CanRemindTonight);
        findings.RemindTonightCommand.Execute(null);
        Assert.False(findings.CanRemind);
        Assert.Contains("29. 12. 2026 20:00", findings.RestartReminderText);
        Assert.NotNull(rig.State.State.RestartReminder);

        // Asleep at eight, reminded after waking up, even with the window open
        rig.Now = new DateTimeOffset(2026, 12, 30, 6, 0, 0, TimeSpan.Zero);
        await rig.Coordinator.TickAsync();
        Assert.Equal("Počítač čeká na restart", Assert.Single(rig.Notifications).Title);
        Assert.False(findings.HasRestartReminder);
        rig.Now = rig.Now.AddMinutes(1);
        await rig.Coordinator.TickAsync();
        Assert.Single(rig.Notifications);
        Assert.Equal(0, rig.Restart.Count);
    }

    [Fact]
    public async Task RestartReminder_AndFinding_EndWithRealRestart()
    {
        var rig = new Rig();
        await rig.Coordinator.TickAsync();
        rig.Notifications.Clear();
        rig.Main.Findings.RemindTomorrowCommand.Execute(null);

        rig.LastBoot = Start.AddHours(2);
        rig.Now = Start.AddDays(2);
        await rig.Coordinator.TickAsync();
        Assert.Empty(rig.Notifications);
        Assert.False(rig.Main.Findings.HasRestartReminder);
        Assert.Null(rig.RestartFinding);
        Assert.Contains("Čeká na restart", rig.Main.Findings.UnknownSummaryText);
        Assert.False(rig.Main.Findings.IsFullyClean);
    }

    [Fact]
    public async Task RestartNow_NeedsConfirmationAndIdleApp()
    {
        var rig = new Rig { Confirms = false };
        await rig.Coordinator.TickAsync();
        var command = rig.Main.Findings.RestartNowCommand;
        Assert.True(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(0, rig.Restart.Count);

        rig.Main.IsUpdating = true;
        Assert.False(command.CanExecute(null));
        rig.Main.IsUpdating = false;

        rig.Confirms = true;
        command.Execute(null);
        Assert.Equal(1, rig.Restart.Count);
    }

    [Fact]
    public void State_KeepsBackgroundTimesOnDisk_AndReadsOlderFile()
    {
        string dir = Directory.CreateTempSubdirectory("WingetUpdaterTests_").FullName;
        try
        {
            string path = Path.Combine(dir, FindingsStateStore.FileName);
            File.WriteAllText(path, """{"schema":1,"acknowledgements":[]}""");
            var store = new FindingsStateStore(path);
            Assert.Empty(store.Load().Notified);

            store.Save(new FindingsState
            {
                Notified = new Dictionary<string, DateTimeOffset> { ["firewall:public"] = Start },
                RestartReminder = new RestartReminder(Start, Start.AddHours(7)),
                LastUpdateAttempt = new UpdateAttempt("9.9.9", Start)
            });
            var loaded = store.Load();
            Assert.Equal(Start, loaded.Notified["firewall:public"]);
            Assert.Equal(Start.AddHours(7), loaded.RestartReminder!.RemindAt);
            Assert.Equal("9.9.9", loaded.LastUpdateAttempt!.Version);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // --- Look ---

    [Fact]
    public void TrayIcon_And_RestartButtons_Render()
    {
        WpfStaTestRunner.Run(() =>
        {
            using (var icon = new TrayIcon(IconStream()))
            {
                Assert.False(icon.IsVisible);
                Assert.Equal(["Otevřít", "Zkontrolovat", "Ukončit"], icon.MenuTexts);
                icon.IsVisible = true;
                icon.Notify(new AppNotification(new string('a', 200), new string('b', 900), AppPage.Home));
            }

            var rig = new Rig();
            rig.Coordinator.RefreshStatusAsync().GetAwaiter().GetResult();
            Assert.NotNull(rig.RestartFinding);
            var page = new FindingsPage(rig.Main.Findings);
            page.Measure(new System.Windows.Size(900, 2000));
            page.Arrange(new System.Windows.Rect(0, 0, 900, 2000));
            page.UpdateLayout();
            var texts = Buttons(page).Where(b => b.IsVisibleInTree).Select(b => b.Text).ToList();
            Assert.Contains("Restartovat teď", texts);
            Assert.Contains("Připomenout zítra ve 20:00", texts);
            Assert.DoesNotContain("Zrušit připomenutí", texts);
        });
    }

    private static Stream IconStream() =>
        System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/WingetUpdater;component/Assets/app.ico")).Stream;

    private static IEnumerable<(string? Text, bool IsVisibleInTree)> Buttons(System.Windows.DependencyObject root, bool visible = true)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            bool childVisible = visible && child is not System.Windows.UIElement { Visibility: not System.Windows.Visibility.Visible };
            if (child is Wpf.Ui.Controls.Button button)
            {
                yield return (button.Content as string, childVisible);
            }

            foreach (var nested in Buttons(child, childVisible))
            {
                yield return nested;
            }
        }
    }
}
