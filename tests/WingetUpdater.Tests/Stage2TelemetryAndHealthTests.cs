using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using WingetUpdater.Converters;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using Xunit;

namespace WingetUpdater.Tests;

public class Stage2TelemetryAndHealthTests : IDisposable
{
    private readonly string _tempDir;

    public Stage2TelemetryAndHealthTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterStage2_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class StubMetricsService : ISystemMetricsService
    {
        public Queue<CpuTimesSample?> CpuQueue { get; } = new();
        public CpuTimesSample? DefaultCpu { get; set; }
        public MemorySnapshot? Memory { get; set; }
        public TimeSpan? Uptime { get; set; }
        public IReadOnlyList<DiskSpaceInfo> Disks { get; set; } = [];
        public BatterySnapshot Battery { get; set; } = new(BatteryStatusKind.NoBattery, null, false);
        public IReadOnlyList<TopProcessMemoryItem> Processes { get; set; } = [];
        public int ReadCalls { get; private set; }

        public CpuTimesSample? ReadCpuTimes()
        {
            ReadCalls++;
            return CpuQueue.Count > 0 ? CpuQueue.Dequeue() : DefaultCpu;
        }

        public MemorySnapshot? ReadMemory() => Memory;
        public TimeSpan? ReadUptime() => Uptime;
        public IReadOnlyList<DiskSpaceInfo> ReadFixedDisks() => Disks;
        public BatterySnapshot ReadBattery() => Battery;
        public IReadOnlyList<TopProcessMemoryItem> ReadTopMemoryProcesses(int maxCount = 3) => Processes.Take(maxCount).ToList();
    }

    private sealed class StubWinget : IWingetService
    {
        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(bool includeUnknown, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPackage>>([]);
        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);
        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0));
    }

    private sealed class InMemorySettings : ISettingsService
    {
        public AppSettings Stored { get; set; } = new();
        public string SettingsFilePath => "memory://settings-wpf.json";
        public AppSettings Load() => Stored;
        public void Save(AppSettings settings) => Stored = settings;
    }

    private string WriteGuiConfig(string statusPath)
    {
        string cfgPath = Path.Combine(_tempDir, $"gui_{Guid.NewGuid():N}.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            schema = 1,
            taskName = @"\Example\Device audit",
            statusFile = statusPath
        }));
        return cfgPath;
    }

    [Fact]
    public void CpuPercentCalculation_TwoSamplesAndZeroDelta()
    {
        var s1 = new CpuTimesSample(Idle: 1000, Kernel: 2000, User: 1000);
        // Delta: idle=750, kernel=1500, user=500 -> total=2000, busy=1250 -> 62.5%
        var s2 = new CpuTimesSample(Idle: 1750, Kernel: 3500, User: 1500);

        double? pct = SystemMetricsService.ComputeCpuPercent(s1, s2);
        Assert.NotNull(pct);
        Assert.Equal(62.5, pct.Value, precision: 2);

        // Zero delta -> null (never 0)
        Assert.Null(SystemMetricsService.ComputeCpuPercent(s2, s2));
    }

    [Fact]
    public async Task Telemetry_UnreadableValuesShowNezjisteno_NeverZero_StopsWhenInactive_AndCapsAt60Samples()
    {
        var metrics = new StubMetricsService
        {
            DefaultCpu = null,
            Memory = null,
            Uptime = null,
            Disks = [],
            Battery = new BatterySnapshot(BatteryStatusKind.NoBattery, null, false),
            Processes = []
        };

        var vm = new MainViewModel(
            new StubWinget(),
            new InMemorySettings(),
            _ => { },
            new AuditLogService(Path.Combine(_tempDir, "audit.jsonl"), Path.Combine(_tempDir, "audit-fb.jsonl")),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { },
            systemMetricsService: metrics);

        // Inactive -> does not poll
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal(0, metrics.ReadCalls);

        // Active with null values -> "nezjištěno", never "0 %"
        vm.Home.StartTelemetry();
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("nezjištěno", vm.Home.CpuPercentText);
        Assert.Equal("nezjištěno", vm.Home.MemoryUsedText);
        Assert.False(vm.Home.ShowBatteryRow);

        // Feed 75 samples -> capped at 60
        ulong idle = 1000, kernel = 2000, user = 1000;
        metrics.Memory = new MemorySnapshot(TotalBytes: 32UL * 1024 * 1024 * 1024, UsedBytes: 16UL * 1024 * 1024 * 1024);
        for (int i = 0; i < 75; i++)
        {
            idle += 500;
            kernel += 1000;
            user += 500;
            metrics.CpuQueue.Enqueue(new CpuTimesSample(idle, kernel, user));
            await vm.Home.SampleTelemetryTickAsync();
        }

        Assert.Equal(HomeViewModel.MaxTelemetrySamples, vm.Home.CpuSampleHistory.Count);
        Assert.Equal(HomeViewModel.MaxTelemetrySamples, vm.Home.MemorySampleHistory.Count);

        // Stop -> no more reads
        int callsBeforeStop = metrics.ReadCalls;
        vm.Home.StopTelemetry();
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal(callsBeforeStop, metrics.ReadCalls);
    }

    [Fact]
    public void BatteryParsing_NoBatteryUnknownAndChargingStates()
    {
        var noBat = SystemMetricsService.ParsePowerStatus(acLineStatus: 1, batteryFlag: 128, batteryLifePercent: 255);
        Assert.Equal(BatteryStatusKind.NoBattery, noBat.Kind);

        var unknownFlag = SystemMetricsService.ParsePowerStatus(acLineStatus: 255, batteryFlag: 255, batteryLifePercent: 80);
        Assert.Equal(BatteryStatusKind.Unknown, unknownFlag.Kind);

        var unknownPct = SystemMetricsService.ParsePowerStatus(acLineStatus: 0, batteryFlag: 1, batteryLifePercent: 255);
        Assert.Equal(BatteryStatusKind.Unknown, unknownPct.Kind);

        var charging = SystemMetricsService.ParsePowerStatus(acLineStatus: 1, batteryFlag: 8, batteryLifePercent: 84);
        Assert.Equal(BatteryStatusKind.Present, charging.Kind);
        Assert.Equal(84, charging.Percent);
        Assert.True(charging.IsCharging);
        Assert.True(charging.IsPluggedIn);

        var pluggedNotCharging = SystemMetricsService.ParsePowerStatus(acLineStatus: 1, batteryFlag: 1, batteryLifePercent: 100);
        Assert.Equal(BatteryStatusKind.Present, pluggedNotCharging.Kind);
        Assert.Equal(100, pluggedNotCharging.Percent);
        Assert.False(pluggedNotCharging.IsCharging);
        Assert.True(pluggedNotCharging.IsPluggedIn);

        var onBattery = SystemMetricsService.ParsePowerStatus(acLineStatus: 0, batteryFlag: 1, batteryLifePercent: 62);
        Assert.Equal(BatteryStatusKind.Present, onBattery.Kind);
        Assert.Equal(62, onBattery.Percent);
        Assert.False(onBattery.IsCharging);
        Assert.False(onBattery.IsPluggedIn);
    }

    [Fact]
    public void DiskLowSpaceThreshold_StrictlyBelow10Percent()
    {
        const long total = 1000L * 1024 * 1024 * 1024;
        var exactly10 = new DiskSpaceInfo("C:", FreeBytes: 100L * 1024 * 1024 * 1024, TotalBytes: total);
        var below10 = new DiskSpaceInfo("D:", FreeBytes: 99L * 1024 * 1024 * 1024, TotalBytes: total);

        Assert.False(exactly10.IsLowSpace);
        Assert.True(below10.IsLowSpace);
    }

    [Fact]
    public void TopMemoryProcesses_AggregatesSameNameHandlesFewerThan3AndSkipsZero()
    {
        var agg = SystemMetricsService.AggregateTopProcesses(
        [
            ("msedge", 300_000_000),
            ("MSEDGE", 450_000_000),
            ("Code", 600_000_000),
            ("ZeroProc", 0),
            ("Explorer", 100_000_000),
            ("SmallApp", 50_000_000)
        ], maxCount: 3);

        Assert.Equal(3, agg.Count);
        Assert.Equal("msedge", agg[0].Name, ignoreCase: true);
        Assert.Equal(750_000_000, agg[0].WorkingSetBytes);
        Assert.Equal("Code", agg[1].Name);
        Assert.Equal("Explorer", agg[2].Name);

        // Fewer than 3 processes
        var onlyTwo = SystemMetricsService.AggregateTopProcesses(
        [
            ("Alpha", 200_000_000),
            ("Beta", 100_000_000)
        ], maxCount: 3);
        Assert.Equal(2, onlyTwo.Count);
    }

    [Fact]
    public async Task AuditInHistory_RecordsActionAuditWithEmptyPackageFieldsAndNoRetry()
    {
        string logPath = Path.Combine(_tempDir, "audit-f59.jsonl");
        var auditService = new AuditLogService(logPath, Path.Combine(_tempDir, "audit-f59-fb.jsonl"));

        string statusPath = Path.Combine(_tempDir, "f59-status.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "lastAttempt": {"at": "2026-12-25T10:00:00Z", "ok": true, "error": null, "delivered": true},
              "collectedAt": "2026-12-25T10:00:00Z"
            }
            """);
        string cfgPath = WriteGuiConfig(statusPath);

        var secService = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            processRunner: (_, _, _) =>
            {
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
            isAdminProvider: () => false);

        var vm = new MainViewModel(
            new StubWinget(),
            new InMemorySettings { Stored = new AppSettings { SecurityAgentConfig = cfgPath } },
            _ => { },
            auditService,
            secService,
            applyAppearanceAction: (_, _) => { });

        await vm.Security.RefreshAsync();
        await vm.Security.RunAuditAsync();

        var entries = auditService.ReadEntries();
        Assert.Single(entries);
        Assert.Equal("audit", entries[0].Action);
        Assert.Equal(string.Empty, entries[0].PackageId);
        Assert.Equal(string.Empty, entries[0].PackageName);
        Assert.Equal("succeeded", entries[0].Status);

        var itemVm = vm.History.Entries[0];
        Assert.Equal("Audit", itemVm.ActionText);
        Assert.Equal("Audit zařízení", itemVm.PackageName);
        Assert.False(itemVm.CanRetry);
    }

    [Fact]
    public async Task StatusBadges_ExplicitEnumOnAllFourStates_CompoundText_AndTurquoiseUnderWindowsAccent()
    {
        string statusPath = Path.Combine(_tempDir, "badges.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "antivirus": [{"name": "Example AV", "enabled": true, "outdated": true}],
              "firewall": {"Domain": true, "Private": false, "Public": null},
              "bitlocker": [{"mount": "C:", "protection": "Off"}],
              "updates": {"lastInstall": "2026-12-20T12:00:00Z", "rebootPending": true},
              "rdp": {"enabled": null, "nla": null},
              "smb1": false,
              "outdatedCount": 3
            }
            """);

        var secService = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);
        var vm = new SecurityViewModel(secService, WriteGuiConfig(statusPath));
        await vm.RefreshAsync();

        // Compound text "zapnuto, zastaralý" still has Enabled enum badge
        var protection = vm.Cards.Single(c => c.Title == "Ochrana");
        var avRow = protection.Rows.Single(r => r.Label == "Example AV");
        Assert.Equal("zapnuto, zastaralý", avRow.Value);
        Assert.Equal(SecurityStateKind.Enabled, avRow.State);

        // Disabled & Unknown firewall rows
        Assert.Equal(SecurityStateKind.Disabled, protection.Rows.Single(r => r.Label == "Firewall: privátní síť").State);
        Assert.Equal(SecurityStateKind.Unknown, protection.Rows.Single(r => r.Label == "Firewall: veřejná síť").State);

        // Partial compact firewall state
        Assert.Equal(SecurityStateKind.Partial, vm.CompactFirewallStateKind);

        // Dates, counts, and "Čeká na restart" have State == None
        var sys = vm.Cards.Single(c => c.Title == "Systém a data");
        Assert.Equal(SecurityStateKind.None, sys.Rows.Single(r => r.Label == "Poslední aktualizace Windows").State);
        Assert.Equal(SecurityStateKind.None, sys.Rows.Single(r => r.Label == "Čeká na restart").State);
        Assert.Equal(SecurityStateKind.None, sys.Rows.Single(r => r.Label == "Zastaralé programy").State);

        // Security turquoise color is ALWAYS #35B8C9 (Dark) / #0B7A8A (Light) even with "windows" accent
        Assert.Equal(Color.FromRgb(0x35, 0xB8, 0xC9), SettingsViewModel.GetSecurityTurquoiseColor(ApplicationTheme.Dark));
        Assert.Equal(Color.FromRgb(0x0B, 0x7A, 0x8A), SettingsViewModel.GetSecurityTurquoiseColor(ApplicationTheme.Light));
    }

    [Fact]
    public async Task ComputerHealthGroup_HiddenWhenAbsentOrAllNull_ShowsFullAndUnknownHealth()
    {
        var secService = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        // 1. Without the 5 keys -> 3 cards only
        string noHealthPath = Path.Combine(_tempDir, "no-health.json");
        File.WriteAllText(noHealthPath, """{"schema": 1, "device": "DEMO-PC"}""");
        var vm1 = new SecurityViewModel(secService, WriteGuiConfig(noHealthPath));
        await vm1.RefreshAsync();
        Assert.Equal(3, vm1.Cards.Count);
        Assert.DoesNotContain(vm1.Cards, c => c.Title == "Zdraví počítače");

        // 2. All 5 keys explicitly null -> 3 cards only
        string allNullPath = Path.Combine(_tempDir, "null-health.json");
        File.WriteAllText(allNullPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "disks": null,
              "crashes": null,
              "secureBoot": null,
              "tpm": null,
              "battery": null
            }
            """);
        var vm2 = new SecurityViewModel(secService, WriteGuiConfig(allNullPath));
        await vm2.RefreshAsync();
        Assert.Equal(3, vm2.Cards.Count);

        // 3. Unknown health + null battery healthPct -> battery row hidden, unknown health = "nezjištěno"
        string unknownHealthPath = Path.Combine(_tempDir, "unknown-health.json");
        File.WriteAllText(unknownHealthPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "disks": [{"name": "Disk 0", "sizeGb": 512, "health": "WeirdState", "wear": null}],
              "battery": {"healthPct": null}
            }
            """);
        var vm3 = new SecurityViewModel(secService, WriteGuiConfig(unknownHealthPath));
        await vm3.RefreshAsync();
        var healthCard3 = vm3.Cards.Single(c => c.Title == "Zdraví počítače");
        Assert.Contains(healthCard3.Rows, r => r.Label == "Disk 0 (512 GB)" && r.Value == "nezjištěno" && r.State == SecurityStateKind.None);
        Assert.DoesNotContain(healthCard3.Rows, r => r.Label == "Zdraví baterie");

        // 4. Full sample
        string fullHealthPath = Path.Combine(_tempDir, "full-health.json");
        File.WriteAllText(fullHealthPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "disks": [{"name": "Example SSD", "sizeGb": 1000, "health": "Healthy", "wear": 7}],
              "crashes": {"days": 30, "unexpected": 2, "bluescreen": 0},
              "secureBoot": true,
              "tpm": {"present": true, "ready": true},
              "battery": {"healthPct": 88}
            }
            """);
        var vm4 = new SecurityViewModel(secService, WriteGuiConfig(fullHealthPath));
        await vm4.RefreshAsync();
        var healthCard4 = vm4.Cards.Single(c => c.Title == "Zdraví počítače");
        Assert.Contains(healthCard4.Rows, r => r.Label == "Example SSD (1000 GB)" && r.Value == "v pořádku, opotřebení 7 %");
        Assert.Contains(healthCard4.Rows, r => r.Label == "Restarty bez řádného vypnutí (za 30 dní)" && r.Value == "2" && r.State == SecurityStateKind.None);
        Assert.Contains(healthCard4.Rows, r => r.Label == "Modré obrazovky (za 30 dní)" && r.Value == "0" && r.State == SecurityStateKind.None);
        Assert.Contains(healthCard4.Rows, r => r.Label == "Secure Boot" && r.Value == "zapnuto" && r.State == SecurityStateKind.Enabled);
        Assert.Contains(healthCard4.Rows, r => r.Label == "TPM" && r.Value == "zapnuto" && r.State == SecurityStateKind.Enabled);
        Assert.Contains(healthCard4.Rows, r => r.Label == "Zdraví baterie" && r.Value == "88 %" && r.State == SecurityStateKind.None);
    }

    [Fact]
    public async Task Rev071_Item2_BatteryPluggedInNotCharging_DisplaysVZasuvce()
    {
        var metrics = new StubMetricsService
        {
            Battery = SystemMetricsService.ParsePowerStatus(acLineStatus: 1, batteryFlag: 1, batteryLifePercent: 100)
        };

        var vm = new MainViewModel(
            new StubWinget(),
            new InMemorySettings(),
            _ => { },
            new AuditLogService(Path.Combine(_tempDir, "bat.jsonl"), Path.Combine(_tempDir, "bat-fb.jsonl")),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { },
            systemMetricsService: metrics);

        vm.Home.StartTelemetry();
        await vm.Home.SampleTelemetryTickAsync();

        Assert.True(vm.Home.ShowBatteryRow);
        Assert.Equal("100 %, v zásuvce", vm.Home.BatteryText);
    }

    [Fact]
    public async Task Rev071_Item3And4_ComputerHealthNullDisksAndCrashes_AndTpmLabels()
    {
        var secService = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        string partialPath = Path.Combine(_tempDir, "partial-health.json");
        File.WriteAllText(partialPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "disks": null,
              "crashes": null,
              "secureBoot": true,
              "tpm": {"present": true, "ready": false},
              "battery": null
            }
            """);

        var vm = new SecurityViewModel(secService, WriteGuiConfig(partialPath));
        await vm.RefreshAsync();

        var card = vm.Cards.Single(c => c.Title == "Zdraví počítače");
        Assert.Contains(card.Rows, r => r.Label == "Disky" && r.Value == "nezjištěno" && r.State == SecurityStateKind.None);
        Assert.Contains(card.Rows, r => r.Label == "Restarty bez řádného vypnutí" && r.Value == "nezjištěno" && r.State == SecurityStateKind.None);
        Assert.Contains(card.Rows, r => r.Label == "Modré obrazovky" && r.Value == "nezjištěno" && r.State == SecurityStateKind.None);
        Assert.Contains(card.Rows, r => r.Label == "TPM" && r.Value == "nepřipraven" && r.State == SecurityStateKind.Partial);
        Assert.DoesNotContain(card.Rows, r => r.Label == "Zdraví baterie");

        // All TPM combinations
        Assert.Equal(("nenalezen", SecurityStateKind.Disabled), SecurityViewModel.FormatTpm(new SecurityTpmInfo { Present = false, Ready = false }));
        Assert.Equal(("nepřipraven", SecurityStateKind.Partial), SecurityViewModel.FormatTpm(new SecurityTpmInfo { Present = true, Ready = false }));
        Assert.Equal(("nezjištěno", SecurityStateKind.Unknown), SecurityViewModel.FormatTpm(new SecurityTpmInfo { Present = true, Ready = null }));
        Assert.Equal(("zapnuto", SecurityStateKind.Enabled), SecurityViewModel.FormatTpm(new SecurityTpmInfo { Present = true, Ready = true }));
    }

    [Fact]
    public async Task Rev071_Item6_StopTelemetryResetsPreviousCpu_AndFailedReadShowsNezjisteno()
    {
        var metrics = new StubMetricsService();
        metrics.CpuQueue.Enqueue(new CpuTimesSample(Idle: 1000, Kernel: 2000, User: 1000));
        metrics.CpuQueue.Enqueue(new CpuTimesSample(Idle: 1500, Kernel: 3000, User: 2000)); // 25% idle -> 75% busy

        var vm = new MainViewModel(
            new StubWinget(),
            new InMemorySettings(),
            _ => { },
            new AuditLogService(Path.Combine(_tempDir, "cpu.jsonl"), Path.Combine(_tempDir, "cpu-fb.jsonl")),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { },
            systemMetricsService: metrics);

        vm.Home.StartTelemetry();
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("nezjištěno", vm.Home.CpuPercentText); // 1st sample

        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("75 %", vm.Home.CpuPercentText); // 2nd sample

        // Later failed read -> must show "nezjištěno", NOT stale "75 %"
        metrics.DefaultCpu = null;
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("nezjištěno", vm.Home.CpuPercentText);

        // Stop & restart -> _previousCpuSample cleared, so 1st sample after return is "nezjištěno"
        metrics.CpuQueue.Enqueue(new CpuTimesSample(Idle: 2000, Kernel: 4000, User: 3000));
        metrics.CpuQueue.Enqueue(new CpuTimesSample(Idle: 2500, Kernel: 5000, User: 4000));
        await vm.Home.SampleTelemetryTickAsync();
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("75 %", vm.Home.CpuPercentText);

        vm.Home.StopTelemetry();
        vm.Home.StartTelemetry();
        metrics.CpuQueue.Enqueue(new CpuTimesSample(Idle: 9000, Kernel: 20000, User: 10000));
        await vm.Home.SampleTelemetryTickAsync();
        Assert.Equal("nezjištěno", vm.Home.CpuPercentText);
    }

    [Fact]
    public void Rev071_Item1And7_DynamicBrushesUpdateOnThemeAndAccentChange_AndLightWarningMeetsContrast()
    {
        double lightWarningContrast = SettingsViewModel.ComputeContrastRatio(
            SettingsViewModel.LightLowSpaceWarningColor,
            Colors.White);
        Assert.True(lightWarningContrast >= 4.5, $"Light low-space warning contrast was {lightWarningContrast:F2}");

        var resources = new ResourceDictionary();
        var winPrimary = Color.FromRgb(0xC4, 0x2B, 0x1C);
        var winSecondary = Color.FromRgb(0xA4, 0x26, 0x2C);

        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Dark, "app");
        AssertBrushColor(resources, "ProgressBarForeground", SettingsViewModel.DarkPrimaryAccent);
        AssertBrushColor(resources, "ProgressRingForegroundThemeBrush", SettingsViewModel.DarkPrimaryAccent);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStroke", SettingsViewModel.DarkPrimaryAccent);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStrokePointerOver", SettingsViewModel.DarkSecondaryAccent);
        AssertBrushColor(resources, "LowSpaceWarningBrush", SettingsViewModel.DarkLowSpaceWarningColor);

        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Light, "app");
        AssertBrushColor(resources, "ProgressBarForeground", SettingsViewModel.LightPrimaryAccent);
        AssertBrushColor(resources, "ProgressRingForegroundThemeBrush", SettingsViewModel.LightPrimaryAccent);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStroke", SettingsViewModel.LightPrimaryAccent);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStrokePointerOver", SettingsViewModel.LightSecondaryAccent);
        AssertBrushColor(resources, "LowSpaceWarningBrush", SettingsViewModel.LightLowSpaceWarningColor);

        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Light, "windows", winPrimary, winSecondary);
        AssertBrushColor(resources, "ProgressBarForeground", winPrimary);
        AssertBrushColor(resources, "ProgressRingForegroundThemeBrush", winPrimary);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStroke", winPrimary);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStrokePointerOver", winSecondary);
        AssertBrushColor(resources, "SecurityTurquoiseBrush", SettingsViewModel.LightPrimaryAccent);

        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Dark, "app");
        AssertBrushColor(resources, "ProgressBarForeground", SettingsViewModel.DarkPrimaryAccent);
        AssertBrushColor(resources, "RadioButtonOuterEllipseCheckedStroke", SettingsViewModel.DarkPrimaryAccent);
    }

    private static void AssertBrushColor(ResourceDictionary resources, string key, Color expected)
    {
        var brush = Assert.IsType<SolidColorBrush>(resources[key]);
        Assert.Equal(expected, brush.Color);
    }
}
