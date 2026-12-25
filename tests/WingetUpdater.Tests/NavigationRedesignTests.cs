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
                }

                var vm = new MainViewModel(
                    new StubWingetService(),
                    new InMemorySettingsService(),
                    _ => { },
                    new InMemoryAuditLogService(),
                    new SecurityStatusService(isAdminProvider: () => false),
                    applyAppearanceAction: (_, _) => { });

                var pages = new object[]
                {
                    new HomePage(vm.Home),
                    new UpdatesPage(vm),
                    new SecurityPage(vm.Security),
                    new HistoryPage(vm.History),
                    new SettingsPage(vm)
                };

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
}
