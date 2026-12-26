using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using WingetUpdater.Converters;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using WingetUpdater.Views;
using WingetUpdater.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using Xunit;

namespace WingetUpdater.Tests;

public class NavigationRedesignTests : IDisposable
{
    private readonly string _tempDir;

    public NavigationRedesignTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterNavTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class StubWingetService : IWingetService
    {
        public IReadOnlyList<WingetPackage> Packages { get; set; } = [];
        public List<string> UpgradedIds { get; } = [];

        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(
            bool includeUnknown, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Packages);

        public Task<PackageUpgradeResult> UpgradePackageAsync(
            WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default)
        {
            UpgradedIds.Add(package.Id);
            return Task.FromResult(new PackageUpgradeResult(true, 0));
        }

        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(
            Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);

        public Task<PackageUpgradeResult> PinPackageAsync(
            WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));

        public Task<PackageUpgradeResult> UnpinPackageAsync(
            WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
    }

    private sealed class InMemorySettingsService : ISettingsService
    {
        public AppSettings Stored { get; set; } = new();
        public string SettingsFilePath => "memory://settings-wpf.json";
        public AppSettings Load() => Stored;
        public void Save(AppSettings settings) => Stored = settings;
    }

    private sealed class InMemoryAuditLogService : IAuditLogService
    {
        public List<AuditLogEntry> Entries { get; } = [];
        public string LogFilePath => "memory://audit-log.jsonl";
        public string ActiveLogFilePath => "memory://audit-log.jsonl";
        public void Append(AuditLogEntry entry) => Entries.Insert(0, entry);
        public IReadOnlyList<AuditLogEntry> ReadEntries() => Entries.ToList();
        public void OpenLogFile() { }
    }

    [Fact]
    public async Task UpdatesBadge_HiddenWhenZero_VisibleWhenPackagesExist()
    {
        var winget = new StubWingetService();
        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        Assert.Equal(0, vm.TotalCount);
        Assert.False(vm.HasUpdatesBadge);

        var badgeNotifications = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasUpdatesBadge))
            {
                badgeNotifications.Add(vm.HasUpdatesBadge);
            }
        };

        winget.Packages = [new("App One", "One.App", "1.0", "2.0", "winget")];
        await vm.RefreshAsync();

        Assert.Equal(1, vm.TotalCount);
        Assert.True(vm.HasUpdatesBadge);
        Assert.Contains(true, badgeNotifications);
    }

    [Fact]
    public async Task HomeViewModel_ShowsOrHidesSecurityCardsBasedOnConfig()
    {
        var winget = new StubWingetService();
        var secService = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            secService,
            applyAppearanceAction: (_, _) => { });

        Assert.False(vm.Home.ShowSecurityCards);

        string statusPath = Path.Combine(_tempDir, "status.json");
        File.WriteAllText(statusPath, """{"schema": 1, "device": "DEMO-PC"}""");
        string cfgPath = Path.Combine(_tempDir, "gui.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath,
            portalUrl = "https://portal.example/devices"
        }));

        var homeShowNotifications = new List<bool>();
        vm.Home.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HomeViewModel.ShowSecurityCards))
            {
                homeShowNotifications.Add(vm.Home.ShowSecurityCards);
            }
        };

        await vm.Security.SetConfigPathAsync(cfgPath);

        Assert.True(vm.Home.ShowSecurityCards);
        Assert.NotEmpty(homeShowNotifications);
        Assert.True(homeShowNotifications[^1]);
    }

    [Fact]
    public async Task UpgradeAllFromHome_NavigatesToUpdatesAndSkipsPinnedPackages()
    {
        var winget = new StubWingetService
        {
            Packages =
            [
                new("Regular App", "Regular.App", "1.0", "2.0", "winget", IsPinned: false),
                new("Pinned App", "Pinned.App", "1.0", "2.0", "winget", IsPinned: true, PinType: "Pinning")
            ]
        };

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        AppPage? navigatedTo = null;
        vm.NavigationRequested += page => navigatedTo = page;

        await vm.RefreshAsync();
        vm.DeselectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedCount);

        await vm.Home.UpgradeAllFromHomeCommand.ExecuteAsync(null);

        Assert.Equal(AppPage.Updates, navigatedTo);
        Assert.Equal(["Regular.App"], winget.UpgradedIds);
    }

    [Fact]
    public async Task SwitchingPages_PreservesSelectionSearchAndSorting()
    {
        var winget = new StubWingetService
        {
            Packages =
            [
                new("Zeta App", "Zeta.App", "1.0", "2.0", "winget"),
                new("Alpha App", "Alpha.App", "1.0", "2.0", "winget")
            ]
        };

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        await vm.RefreshAsync();
        vm.Packages.First(p => p.Id == "Zeta.App").IsSelected = false;
        vm.SearchText = "Alpha";
        vm.SortByCommand.Execute("Name"); // Descending

        vm.NavigateTo(AppPage.History);
        vm.NavigateTo(AppPage.Settings);
        vm.NavigateTo(AppPage.Updates);

        Assert.Equal("Alpha", vm.SearchText);
        Assert.True(vm.SortDescending);
        Assert.Equal(1, vm.SelectedCount);
        Assert.False(vm.Packages.First(p => p.Id == "Zeta.App").IsSelected);
    }

    [Fact]
    public async Task SecurityViewModel_DeduplicatesIdenticalAntivirus_KeepsDifferentStates()
    {
        string statusPath = Path.Combine(_tempDir, "av-dedup.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "antivirus": [
                {"name": "Example AV", "enabled": true, "outdated": false},
                {"name": "Example AV", "enabled": true, "outdated": false},
                {"name": "Example AV", "enabled": false, "outdated": true}
              ],
              "outdatedCount": 7
            }
            """);
        string cfgPath = Path.Combine(_tempDir, "gui-dedup.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);
        var vm = new SecurityViewModel(service, cfgPath);
        await vm.RefreshAsync();

        var protection = vm.Cards.Single(c => c.Title == "Ochrana");
        var avRows = protection.Rows.Where(r => r.Label == "Example AV").ToList();
        Assert.Equal(2, avRows.Count);
        Assert.Contains(avRows, r => r.Value == "zapnuto, aktuální");
        Assert.Contains(avRows, r => r.Value == "vypnuto, zastaralý");

        var sysCard = vm.Cards.Single(c => c.Title == "Systém a data");
        Assert.Contains(sysCard.Rows, r => r.Label == "Zastaralé programy" && r.Value == "7");
    }

    [Fact]
    public async Task HistoryRetry_EnabledOnlyForFailedUpgradePresentInPackages()
    {
        var audit = new InMemoryAuditLogService();
        audit.Entries.AddRange(
        [
            new AuditLogEntry { Timestamp = "2026-12-25T10:00:00Z", Variant = "wpf", Action = "upgrade", PackageId = "Present.App", PackageName = "Present App", Status = "failed", ExitCode = 1603, ErrorMessage = "Installer failed" },
            new AuditLogEntry { Timestamp = "2026-12-25T09:00:00Z", Variant = "wpf", Action = "upgrade", PackageId = "Absent.App", PackageName = "Absent App", Status = "failed", ExitCode = 1, ErrorMessage = "Failed" },
            new AuditLogEntry { Timestamp = "2026-12-25T08:00:00Z", Variant = "wpf", Action = "upgrade", PackageId = "Present.App", PackageName = "Present App", Status = "succeeded", ExitCode = 0 },
            new AuditLogEntry { Timestamp = "2026-12-25T07:00:00Z", Variant = "wpf", Action = "pin", PackageId = "Present.App", PackageName = "Present App", Status = "failed", ExitCode = 1 }
        ]);

        var winget = new StubWingetService
        {
            Packages = [new("Present App", "Present.App", "1.0", "2.0", "winget")]
        };

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            audit,
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        await vm.RefreshAsync();

        var items = vm.History.Entries;
        Assert.True(items[0].CanRetry);  // failed upgrade & present
        Assert.False(items[1].CanRetry); // failed upgrade & NOT present
        Assert.False(items[2].CanRetry); // succeeded upgrade
        Assert.False(items[3].CanRetry); // failed pin (not upgrade)
    }

    [Theory]
    [InlineData(null, "app")]
    [InlineData("app", "app")]
    [InlineData("windows", "windows")]
    [InlineData("WINDOWS", "windows")]
    [InlineData("unknown-value", "app")]
    public void AccentSource_NormalizesProperly_AndContrastMeetsWcagAA(string? raw, string expected)
    {
        Assert.Equal(expected, AppSettings.NormalizeAccentSource(raw));

        // Verify >= 4.5:1 contrast for primary button text in both themes
        double darkContrast = SettingsViewModel.ComputeContrastRatio(Colors.Black, SettingsViewModel.DarkPrimaryAccent);
        double lightContrast = SettingsViewModel.ComputeContrastRatio(Colors.White, SettingsViewModel.LightPrimaryAccent);
        Assert.True(darkContrast >= 4.5, $"Dark contrast was {darkContrast:F2}");
        Assert.True(lightContrast >= 4.5, $"Light contrast was {lightContrast:F2}");
    }

    [Fact]
    public void OldSettingsWithoutAccentSource_LoadsCleanlyWithoutDataLoss()
    {
        string settingsPath = Path.Combine(_tempDir, "settings-wpf.json");
        File.WriteAllText(settingsPath, """
            {
              "useSilent": false,
              "acceptPackageAgreements": true,
              "includeUnknown": true,
              "showPinned": false,
              "themePreference": "Light",
              "windowWidth": 1200,
              "sortColumn": "Source",
              "sortDescending": true
            }
            """);

        var service = new SettingsService(settingsPath, settingsPath);
        var store = new AppSettingsStore(service);

        Assert.False(store.Current.UseSilent);
        Assert.True(store.Current.IncludeUnknown);
        Assert.False(store.Current.ShowPinned);
        Assert.Equal("Light", store.Current.ThemePreference);
        Assert.Equal(1200, store.Current.WindowWidth);
        Assert.Equal("Source", store.Current.SortColumn);
        Assert.True(store.Current.SortDescending);
        Assert.Equal("app", store.Current.AccentSource);
    }

    [Fact]
    public async Task ConcurrentUpdatesFromDifferentViewModels_DoNotOverwriteEachOther()
    {
        var settingsService = new InMemorySettingsService();
        var vm = new MainViewModel(
            new StubWingetService(),
            settingsService,
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(delayProvider: (_, _) => Task.CompletedTask, isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        string statusPath = Path.Combine(_tempDir, "concurrent-status.json");
        File.WriteAllText(statusPath, """{"schema": 1, "device": "DEMO-PC"}""");
        string cfgPath = Path.Combine(_tempDir, "concurrent-gui.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));

        vm.UseSilent = false;
        vm.Settings.SetAccentSource("windows");
        vm.Settings.ToggleTheme();
        await vm.Security.SetConfigPathAsync(cfgPath);
        vm.SaveWindowPlacement(1180, 760, 40, 40, false);

        var finalSettings = settingsService.Stored;
        Assert.False(finalSettings.UseSilent);
        Assert.Equal("windows", finalSettings.AccentSource);
        Assert.Equal(cfgPath, finalSettings.SecurityAgentConfig);
        Assert.Equal(1180, finalSettings.WindowWidth);
        Assert.Equal(760, finalSettings.WindowHeight);
    }

    [Fact]
    public void AllFivePages_InstantiateOnStaThreadWithAppResources()
    {
        Exception? threadException = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    var app = new Application();
                    app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
                    app.Resources.MergedDictionaries.Add(new ControlsDictionary());
                    app.Resources["BoolToVis"] = new BoolToVisibilityConverter();
                    app.Resources["InverseBoolToVis"] = new BoolToVisibilityConverter { Invert = true };
                    app.Resources["StatusToBrush"] = new StatusToBrushConverter();
                    app.Resources["AppAccentBrush"] = new SolidColorBrush(SettingsViewModel.DarkPrimaryAccent);
                    app.Resources["SecurityTurquoiseBrush"] = new SolidColorBrush(SettingsViewModel.DarkPrimaryAccent);
                    app.Resources["SecurityTurquoiseOnFillBrush"] = new SolidColorBrush(Color.FromRgb(0x06, 0x20, 0x25));
                    app.Resources["LowSpaceWarningBrush"] = new SolidColorBrush(SettingsViewModel.DarkLowSpaceWarningColor);
                }

                var audit = new InMemoryAuditLogService();
                audit.Append(new AuditLogEntry
                {
                    Timestamp = "2026-12-25T19:50:00Z",
                    Variant = "wpf",
                    Action = "upgrade",
                    PackageId = "One.App",
                    PackageName = "App One",
                    FromVersion = "1.0",
                    ToVersion = "2.0",
                    Source = "winget",
                    Status = "failed",
                    ExitCode = 1603,
                    DurationMs = 5200,
                    ErrorMessage = "Installer error"
                });

                var winget = new StubWingetService
                {
                    Packages =
                    [
                        new("App One", "One.App", "1.0", "2.0", "winget"),
                        new("Pinned App", "Pinned.App", "3.0", "4.0", "winget", IsPinned: true, PinType: "Pinning")
                    ]
                };

                var vm = new MainViewModel(
                    winget,
                    new InMemorySettingsService(),
                    _ => { },
                    audit,
                    new SecurityStatusService(isAdminProvider: () => false),
                    applyAppearanceAction: (_, _) => { });

                vm.RefreshAsync().GetAwaiter().GetResult();

                var pages = new FrameworkElement[]
                {
                    new HomePage(vm.Home),
                    new UpdatesPage(vm),
                    new SecurityPage(vm.Security),
                    new HistoryPage(vm.History),
                    new SettingsPage(vm)
                };

                var size = new Size(1080, 740);
                var rect = new Rect(0, 0, 1080, 740);
                foreach (var page in pages)
                {
                    page.Measure(size);
                    page.Arrange(rect);
                    page.UpdateLayout();
                }

                var provider = new AppPageProvider(pages);
                Assert.Same(pages[0], provider.GetPage(typeof(HomePage)));
                Assert.Same(pages[1], provider.GetPage(typeof(UpdatesPage)));
                Assert.Same(pages[2], provider.GetPage(typeof(SecurityPage)));
                Assert.Same(pages[3], provider.GetPage(typeof(HistoryPage)));
                Assert.Same(pages[4], provider.GetPage(typeof(SettingsPage)));
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadException);
    }

    // --- Regression tests for v0.6.1 review findings (items 1-5 and 7) ---

    [Fact]
    public async Task Bug1_RunAuditFromHome_WaitsForInFlightRefreshTriggeredByNavigation()
    {
        string statusPath = Path.Combine(_tempDir, "bug1-status.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "lastAttempt": {"at": "2026-12-25T10:00:00Z", "ok": true, "error": null, "delivered": true},
              "collectedAt": "2026-12-25T10:00:00Z"
            }
            """);
        string cfgPath = Path.Combine(_tempDir, "bug1-gui.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));

        int runTaskCalls = 0;
        var delayedSecService = new DelayedSecurityStatusService(
            new SecurityStatusService(
                delayProvider: (_, _) => Task.CompletedTask,
                processRunner: (_, _, _) =>
                {
                    runTaskCalls++;
                    File.WriteAllText(statusPath, """
                        {
                          "schema": 1,
                          "device": "DEMO-PC",
                          "lastAttempt": {"at": "2026-12-25T10:05:00Z", "ok": true, "error": null, "delivered": true},
                          "collectedAt": "2026-12-25T10:05:00Z"
                        }
                        """);
                    return Task.FromResult(new SecurityTaskRunResult(true, 0));
                },
                isAdminProvider: () => false),
            loadDelayMs: 60);

        var settings = new InMemorySettingsService
        {
            Stored = new AppSettings { SecurityAgentConfig = cfgPath }
        };

        var vm = new MainViewModel(
            new StubWingetService(),
            settings,
            _ => { },
            new InMemoryAuditLogService(),
            delayedSecService,
            applyAppearanceAction: (_, _) => { });

        await vm.Security.RefreshAsync();
        Assert.True(vm.Home.CanRunAuditFromHome);

        // Simulate NavigationView.Navigated synchronously kicking off Security.RefreshAsync()
        vm.NavigationRequested += page =>
        {
            if (page == AppPage.Security)
            {
                _ = vm.Security.RefreshAsync();
            }
        };

        await vm.Home.RunAuditFromHomeCommand.ExecuteAsync(null);

        Assert.Equal(1, runTaskCalls);
        Assert.False(vm.Security.HasAuditError);
    }

    [Fact]
    public async Task Bug2_UpdatesHeadlineAndEmptyState_DistinguishUncheckedFailedCancelledAndUpToDate()
    {
        var winget = new ControlledWingetService();
        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        // 1. Before first check -> NOT "Všechny aplikace jsou aktuální" and NOT IsEmptyState
        Assert.NotEqual("Všechny aplikace jsou aktuální", vm.Home.UpdatesHeadline);
        Assert.False(vm.IsEmptyState);

        // 2. Refresh fails -> error headline, NOT up-to-date
        winget.Mode = ControlledWingetService.RefreshMode.ThrowError;
        await vm.RefreshAsync();
        Assert.Contains("selhala", vm.Home.UpdatesHeadline, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsEmptyState);

        // 3. Refresh cancelled -> cancelled headline, NOT up-to-date
        winget.Mode = ControlledWingetService.RefreshMode.Cancel;
        await vm.RefreshAsync();
        Assert.Contains("zrušena", vm.Home.UpdatesHeadline, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsEmptyState);

        // 4. Refresh succeeds with 0 packages -> up-to-date & IsEmptyState == true
        winget.Mode = ControlledWingetService.RefreshMode.Empty;
        await vm.RefreshAsync();
        Assert.Equal("Všechny aplikace jsou aktuální", vm.Home.UpdatesHeadline);
        Assert.True(vm.IsEmptyState);
    }

    [Fact]
    public async Task Bug3_SucceededPackages_ExcludedFromRemainingCountsBadgeSelectAllAndHistoryRetry()
    {
        var audit = new InMemoryAuditLogService();
        audit.Entries.Add(new AuditLogEntry
        {
            Timestamp = "2026-12-25T09:00:00Z",
            Variant = "wpf",
            Action = "upgrade",
            PackageId = "One.App",
            PackageName = "App One",
            Status = "failed",
            ExitCode = 1603
        });

        var winget = new StubWingetService
        {
            Packages = [new("App One", "One.App", "1.0", "2.0", "winget")]
        };

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            audit,
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        await vm.RefreshAsync();
        Assert.True(vm.HasUpdatesBadge);
        Assert.True(vm.History.Entries.First(e => e.Status == "failed").CanRetry);

        // Upgrade succeeds -> package stays in list with Status == Succeeded,
        // but badge, remaining count, SelectAll, UpgradeAllFromHome and History CanRetry must exclude it.
        await vm.UpgradeSelectedCommand.ExecuteAsync(null);

        Assert.False(vm.HasUpdatesBadge);
        Assert.Equal("Všechny aplikace jsou aktuální", vm.Home.UpdatesHeadline);
        Assert.False(vm.Home.CanUpgradeAllFromHome);
        Assert.False(vm.History.Entries.First(e => e.Status == "failed").CanRetry);

        vm.SelectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedCount);
    }

    [Fact]
    public void Bug4_SystemThemeChange_AppliesCustomAccentInSystemMode_GuardsReentrancy_AndIgnoresWhenManual()
    {
        var applied = new List<(ApplicationTheme Theme, string Accent)>();
        var store = new AppSettingsStore(new InMemorySettingsService
        {
            Stored = new AppSettings { ThemePreference = "System", AccentSource = "app" }
        });

        SettingsViewModel? settingsVm = null;
        settingsVm = new SettingsViewModel(store, "v0.6.1", (t, a) =>
        {
            applied.Add((t, a));
            // Simulate ApplicationThemeManager.Changed firing synchronously during Apply()
            settingsVm?.HandleSystemThemeChanged(t);
        });

        Assert.True(settingsVm.FollowSystemTheme);

        settingsVm.HandleSystemThemeChanged(ApplicationTheme.Light);
        Assert.Single(applied);
        Assert.Equal((ApplicationTheme.Light, "app"), applied[0]);
        Assert.False(settingsVm.IsDarkTheme);

        // Switch to manual Dark -> FollowSystemTheme becomes false and system theme changes are ignored
        applied.Clear();
        bool? followEvent = null;
        settingsVm.FollowSystemThemeChanged += v => followEvent = v;
        settingsVm.ToggleTheme();

        Assert.False(settingsVm.FollowSystemTheme);
        Assert.False(followEvent);
        int countAfterToggle = applied.Count;

        settingsVm.HandleSystemThemeChanged(ApplicationTheme.Light);
        Assert.Equal(countAfterToggle, applied.Count);
        Assert.True(settingsVm.IsDarkTheme);
    }

    [Fact]
    public async Task Bug5_FormatAge_UnderOneMinute_ReturnsPraveTed_AndHomeRefreshesRelativeTimes()
    {
        var currentUtc = new DateTimeOffset(2026, 12, 26, 12, 0, 30, TimeSpan.Zero);
        Assert.Equal("právě teď", SecurityViewModel.FormatAge(currentUtc.AddSeconds(-20), currentUtc));

        var vm = new MainViewModel(
            new StubWingetService(),
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(utcNowProvider: () => currentUtc, isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { },
            utcNowProvider: () => currentUtc);

        await vm.RefreshAsync();
        Assert.Contains("právě teď", vm.Home.UpdatesSubtext);

        currentUtc = currentUtc.AddMinutes(5);
        vm.Home.RefreshRelativeTimes();
        Assert.Contains("před 5 min", vm.Home.UpdatesSubtext);
    }

    [Fact]
    public async Task Bug7_HistoryRetry_DisabledWhenAnotherOperationIsBusy()
    {
        var audit = new InMemoryAuditLogService();
        audit.Entries.Add(new AuditLogEntry
        {
            Timestamp = "2026-12-25T10:00:00Z",
            Variant = "wpf",
            Action = "upgrade",
            PackageId = "Busy.App",
            PackageName = "Busy App",
            Status = "failed",
            ExitCode = 1603
        });

        var gate = new TaskCompletionSource<PackageUpgradeResult>();
        var winget = new BlockingWingetService(
            [new("Busy App", "Busy.App", "1.0", "2.0", "winget")],
            gate.Task);

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            audit,
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        await vm.RefreshAsync();
        var failedItem = vm.History.Entries.First(e => e.Status == "failed");
        Assert.True(vm.History.RetryEntryCommand.CanExecute(failedItem));

        var runningUpgrade = vm.UpgradeSelectedCommand.ExecuteAsync(null);
        Assert.True(vm.IsUpdating);
        Assert.False(vm.History.RetryEntryCommand.CanExecute(failedItem));

        gate.SetResult(new PackageUpgradeResult(true, 0));
        await runningUpgrade;
    }

    // --- Regression tests for Stage 2 fixes A1-A3 (must fail before fixes) ---

    [Fact]
    public async Task A1_RefreshRelativeTimes_DoesNotOverwriteRunningAuditHeadline()
    {
        string statusPath = Path.Combine(_tempDir, "a1-status.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "lastAttempt": {"at": "2026-12-25T10:00:00Z", "ok": true, "error": null, "delivered": true},
              "collectedAt": "2026-12-25T10:00:00Z"
            }
            """);
        string cfgPath = Path.Combine(_tempDir, "a1-gui.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));

        var pollGate = new TaskCompletionSource();
        var currentUtc = new DateTimeOffset(2026, 12, 25, 10, 15, 0, TimeSpan.Zero);
        var service = new SecurityStatusService(
            utcNowProvider: () => currentUtc,
            delayProvider: async (_, ct) =>
            {
                await pollGate.Task.WaitAsync(ct);
            },
            processRunner: (_, _, _) => Task.FromResult(new SecurityTaskRunResult(true, 0)),
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, cfgPath);
        await vm.RefreshAsync();

        var runningAudit = vm.RunAuditAsync();
        Assert.True(vm.IsAuditRunning);
        Assert.Equal("Audit právě běží…", vm.AuditHeadlineText);

        currentUtc = currentUtc.AddMinutes(1);
        vm.RefreshRelativeTimes();

        Assert.Equal("Audit právě běží…", vm.AuditHeadlineText);

        vm.CancelAudit();
        pollGate.TrySetResult();
        await runningAudit;
    }

    [Fact]
    public async Task A2_FailedPinOperation_DoesNotShowUpdatesCheckFailedOnHome()
    {
        var winget = new FailingPinWingetService(
            [new("App One", "One.App", "1.0", "2.0", "winget")]);

        var vm = new MainViewModel(
            winget,
            new InMemorySettingsService(),
            _ => { },
            new InMemoryAuditLogService(),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { });

        await vm.RefreshAsync();
        Assert.Equal("1 aktualizace k instalaci", vm.Home.UpdatesHeadline);

        await vm.TogglePinCommand.ExecuteAsync(vm.Packages[0]);

        Assert.False(string.IsNullOrWhiteSpace(vm.ErrorBannerMessage));
        Assert.Equal("1 aktualizace k instalaci", vm.Home.UpdatesHeadline);
    }

    [Fact]
    public async Task A3_ChangingConfigDuringInFlightRefresh_LoadsNewConfigNotOld()
    {
        string statusOld = Path.Combine(_tempDir, "a3-old-status.json");
        File.WriteAllText(statusOld, """{"schema": 1, "device": "OLD-PC"}""");
        string cfgOld = Path.Combine(_tempDir, "a3-old-gui.json");
        File.WriteAllText(cfgOld, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Old audit",
            statusFile = statusOld
        }));

        string statusNew = Path.Combine(_tempDir, "a3-new-status.json");
        File.WriteAllText(statusNew, """{"schema": 1, "device": "NEW-PC"}""");
        string cfgNew = Path.Combine(_tempDir, "a3-new-gui.json");
        File.WriteAllText(cfgNew, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\New audit",
            statusFile = statusNew
        }));

        var oldGate = new TaskCompletionSource();
        var service = new GatedConfigSecurityService(
            new SecurityStatusService(delayProvider: (_, _) => Task.CompletedTask, isAdminProvider: () => false),
            cfgOld,
            oldGate.Task);

        var vm = new SecurityViewModel(service, cfgOld);
        var oldRefresh = vm.RefreshAsync();

        // While old refresh is in flight, switch to new config
        var switchTask = vm.SetConfigPathAsync(cfgNew);
        oldGate.TrySetResult();

        await Task.WhenAll(oldRefresh, switchTask);

        Assert.Equal(cfgNew, vm.ConfigFilePath);
        Assert.Equal("NEW-PC", vm.DeviceName);
    }

    [Fact]
    public async Task Rev071_Item5_DisconnectConfigDuringInFlightRefresh_ResetsIsLoadingToFalse()
    {
        string statusPath = Path.Combine(_tempDir, "item5-status.json");
        File.WriteAllText(statusPath, """{"schema": 1, "device": "DEMO-PC"}""");
        string cfgPath = Path.Combine(_tempDir, "item5-gui.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));

        var gate = new TaskCompletionSource();
        var service = new GatedConfigSecurityService(
            new SecurityStatusService(delayProvider: (_, _) => Task.CompletedTask, isAdminProvider: () => false),
            cfgPath,
            gate.Task);

        var vm = new SecurityViewModel(service, cfgPath);
        var inFlight = vm.RefreshAsync();
        Assert.True(vm.IsLoading);

        await vm.SetConfigPathAsync(null);
        gate.TrySetResult();
        await inFlight;

        Assert.False(vm.IsConfigured);
        Assert.False(vm.IsLoading);
    }

    private sealed class FailingPinWingetService(IReadOnlyList<WingetPackage> packages) : IWingetService
    {
        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(bool includeUnknown, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(packages);
        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);
        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(false, 1, "Pin selhal"));
        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(false, 1, "Unpin selhal"));
    }

    private sealed class GatedConfigSecurityService(ISecurityStatusService inner, string gatedPath, Task gate) : ISecurityStatusService
    {
        public DateTimeOffset UtcNow => inner.UtcNow;
        public bool IsRunningAsAdministrator() => inner.IsRunningAsAdministrator();
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => inner.DelayAsync(delay, cancellationToken);
        public void OpenPortalUrl(string portalUrl) => inner.OpenPortalUrl(portalUrl);
        public Task<SecurityTaskRunResult> RunAuditTaskAsync(string taskName, CancellationToken cancellationToken = default) => inner.RunAuditTaskAsync(taskName, cancellationToken);
        public Task<SecurityStatusLoadResult> LoadStatusAsync(string statusFilePath, CancellationToken cancellationToken = default) => inner.LoadStatusAsync(statusFilePath, cancellationToken);

        public async Task<SecurityConfigLoadResult> LoadConfigAsync(string configFilePath, CancellationToken cancellationToken = default)
        {
            if (string.Equals(configFilePath, gatedPath, StringComparison.OrdinalIgnoreCase))
            {
                await gate.WaitAsync(cancellationToken);
            }

            return await inner.LoadConfigAsync(configFilePath, cancellationToken);
        }
    }

    private sealed class DelayedSecurityStatusService(ISecurityStatusService inner, int loadDelayMs) : ISecurityStatusService
    {
        public DateTimeOffset UtcNow => inner.UtcNow;
        public bool IsRunningAsAdministrator() => inner.IsRunningAsAdministrator();
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => inner.DelayAsync(delay, cancellationToken);
        public void OpenPortalUrl(string portalUrl) => inner.OpenPortalUrl(portalUrl);
        public Task<SecurityTaskRunResult> RunAuditTaskAsync(string taskName, CancellationToken cancellationToken = default) => inner.RunAuditTaskAsync(taskName, cancellationToken);

        public async Task<SecurityConfigLoadResult> LoadConfigAsync(string configFilePath, CancellationToken cancellationToken = default)
        {
            await Task.Delay(loadDelayMs, cancellationToken);
            return await inner.LoadConfigAsync(configFilePath, cancellationToken);
        }

        public async Task<SecurityStatusLoadResult> LoadStatusAsync(string statusFilePath, CancellationToken cancellationToken = default)
        {
            await Task.Delay(loadDelayMs, cancellationToken);
            return await inner.LoadStatusAsync(statusFilePath, cancellationToken);
        }
    }

    private sealed class ControlledWingetService : IWingetService
    {
        public enum RefreshMode { Empty, ThrowError, Cancel }
        public RefreshMode Mode { get; set; } = RefreshMode.Empty;

        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(bool includeUnknown, Action<string>? onLog = null, CancellationToken cancellationToken = default)
        {
            return Mode switch
            {
                RefreshMode.ThrowError => throw new InvalidOperationException("winget selhal"),
                RefreshMode.Cancel => throw new OperationCanceledException(),
                _ => Task.FromResult<IReadOnlyList<WingetPackage>>([])
            };
        }

        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);
        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
    }

    private sealed class BlockingWingetService(IReadOnlyList<WingetPackage> packages, Task<PackageUpgradeResult> upgradeTask) : IWingetService
    {
        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(bool includeUnknown, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(packages);
        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default)
            => upgradeTask;
        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);
        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
    }
}
