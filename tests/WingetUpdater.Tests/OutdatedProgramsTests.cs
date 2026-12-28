using System.IO;
using System.Text.Json;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Xunit;

namespace WingetUpdater.Tests;

public sealed class OutdatedProgramsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 20, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterTests_{Guid.NewGuid():N}");

    public OutdatedProgramsTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private static OutdatedProgram Program(string id, string current = "1.0", bool? known = true) =>
        new() { Id = id, Name = $"{id} name", Current = current, Available = "2.0", VersionKnown = known };

    private static SecurityStatus Audit(DateTimeOffset? checkedAt, params OutdatedProgram[] programs) => new()
    {
        Schema = 1,
        CollectedAt = Now,
        Outdated = programs,
        OutdatedCheckedAt = checkedAt,
        OutdatedCount = programs.Length
    };

    private static WingetCheck Check(DateTimeOffset at, params WingetCheckItem[] items) => new() { CheckedAt = at, Packages = items };

    private static WingetCheckItem Item(string id, string current = "1.0", bool pinned = false, DateTimeOffset? upgradedAt = null) =>
        new(id, $"{id} name", current, "2.0", pinned, upgradedAt);

    private static FindingsEvaluationResult Evaluate(SecurityStatus? status, WingetCheck? check) =>
        FindingsEvaluator.Evaluate(status, status is not null, null, null, "off", 3, Now, wingetCheck: check);

    // --- status.json ---

    [Fact]
    public void Status_DistinguishesMissingNullAndEmptyList()
    {
        var older = JsonSerializer.Deserialize<SecurityStatus>("""{"schema":1,"outdatedCount":4}""", Json)!;
        var failed = JsonSerializer.Deserialize<SecurityStatus>("""{"schema":1,"outdated":null,"outdatedCount":null}""", Json)!;
        var none = JsonSerializer.Deserialize<SecurityStatus>(
            """{"schema":1,"outdated":[],"outdatedCount":0,"unknownCount":0,"outdatedCheckedAt":"2026-12-28T18:00:00Z"}""", Json)!;

        Assert.False(older.OutdatedReported);
        Assert.True(failed.OutdatedReported);
        Assert.Null(failed.Outdated);
        Assert.Empty(none.Outdated!);

        Assert.Equal(4, OutdatedPrograms.Select(older, null, Now)!.CountOnly);
        Assert.Null(OutdatedPrograms.Select(failed, null, Now));
        Assert.Empty(OutdatedPrograms.Select(none, null, Now)!.Known);
    }

    [Fact]
    public void OlderAuditScript_ShowsCountAndExplainsMissingNames()
    {
        var finding = Assert.Single(
            Evaluate(new SecurityStatus { Schema = 1, OutdatedCount = 2 }, null).Findings, f => f.HasUpdatesAction);

        Assert.Equal("2 zastaralé programy podle auditu", finding.Title);
        Assert.Contains("starší skript", finding.Detail);
    }

    [Fact]
    public void UndeterminedAudit_IsUnknownNotClean()
    {
        var status = JsonSerializer.Deserialize<SecurityStatus>("""{"schema":1,"outdated":null,"outdatedCount":null}""", Json)!;

        var result = Evaluate(status, null);

        Assert.Contains("Zastaralé programy", result.UnknownItems);
        Assert.DoesNotContain(result.Findings, f => f.HasUpdatesAction);
    }

    // --- Names and unknown versions ---

    [Fact]
    public void Finding_NamesFirstFiveProgramsWithVersionsAndSource()
    {
        var programs = Enumerable.Range(1, 7).Select(i => Program($"App{i}")).ToArray();

        var finding = Assert.Single(Evaluate(Audit(Now.AddHours(-1), programs), null).Findings, f => f.HasUpdatesAction);

        Assert.Equal("7 zastaralých programů", finding.Title);
        Assert.Contains("App1 name 1.0 → 2.0", finding.Detail);
        Assert.Contains("App5 name", finding.Detail);
        Assert.DoesNotContain("App6 name", finding.Detail);
        Assert.EndsWith("a další 2", finding.Detail);
        Assert.Contains("App7 name", finding.DetailTooltip);
        Assert.StartsWith("Zdroj: audit zařízení", finding.SourceText);
    }

    [Fact]
    public void UnknownVersions_AreShownButAreNotAFinding()
    {
        var result = Evaluate(Audit(Now, Program("Demo.App", "Unknown", false), Program("Low.App", "< 1.2.3")), null);

        Assert.Equal("1 zastaralý program", Assert.Single(result.Findings, f => f.HasUpdatesAction).Title);
        Assert.Equal("U 1 programu nelze zjistit nainstalovanou verzi: Demo.App name (nabízí se 2.0)", result.UnknownVersionsText);

        var onlyUnknown = Evaluate(null, Check(Now, Item("Demo.App", "Unknown")));
        Assert.Empty(onlyUnknown.Findings);
        Assert.NotNull(onlyUnknown.UnknownVersionsText);
    }

    [Theory]
    [InlineData("Unknown", false)]
    [InlineData("unknown", false)]
    [InlineData("", false)]
    [InlineData("< 1.2.3", true)]
    [InlineData("1.0", true)]
    public void IsKnownVersion_RecognizesUnknown(string version, bool known) =>
        Assert.Equal(known, WingetPackage.IsKnownVersion(version));

    // --- Newer source wins ---

    [Fact]
    public void NewerSourceWins_AuditRunTimeIsNeverUsed()
    {
        var audit = Audit(Now.AddDays(-2), Program("Audit.App"));   // audit ran now, but winget last answered two days ago

        var fromApp = OutdatedPrograms.Select(audit, Check(Now.AddDays(-1), Item("Check.App")), Now)!;
        var fromAudit = OutdatedPrograms.Select(audit, Check(Now.AddDays(-3), Item("Check.App")), Now)!;

        Assert.Equal("Check.App", Assert.Single(fromApp.Known).Id);
        Assert.StartsWith("Zdroj: kontrola v aplikaci", fromApp.SourceText);
        Assert.Equal("Audit.App", Assert.Single(fromAudit.Known).Id);
    }

    [Fact]
    public void ResultFromTheFuture_IsIgnored()
    {
        var result = OutdatedPrograms.Select(Audit(Now.AddDays(30), Program("Audit.App")), Check(Now.AddDays(-1), Item("Check.App")), Now)!;

        Assert.Equal("Check.App", Assert.Single(result.Known).Id);
        Assert.Null(OutdatedPrograms.Select(null, Check(Now.AddDays(30), Item("Check.App")), Now));
    }

    [Fact]
    public void PinnedPrograms_AreLeftOutOfBothSources()
    {
        var older = Check(Now.AddDays(-2), Item("Pinned.App", pinned: true));
        var newer = Check(Now, Item("Pinned.App", pinned: true), Item("Other.App"));
        var audit = Audit(Now.AddDays(-1), Program("pinned.app"), Program("Audit.App"));

        Assert.Equal("Audit.App", Assert.Single(OutdatedPrograms.Select(audit, older, Now)!.Known).Id);
        Assert.Equal("Other.App", Assert.Single(OutdatedPrograms.Select(audit, newer, Now)!.Known).Id);
    }

    [Fact]
    public void UpgradedProgram_DisappearsFromOlderAuditButNotFromNewerOne()
    {
        var check = Check(Now.AddDays(-3), Item("Demo.App", upgradedAt: Now.AddHours(-2)));

        Assert.Empty(OutdatedPrograms.Select(Audit(Now.AddDays(-1), Program("Demo.App")), check, Now)!.Known);
        Assert.Single(OutdatedPrograms.Select(Audit(Now.AddHours(-1), Program("Demo.App")), check, Now)!.Known);
    }

    // --- Saved check ---

    [Fact]
    public void Store_RoundTripsAndIgnoresDamagedFiles()
    {
        string path = Path.Combine(_tempDir, "data", WingetCheckStore.FileName);
        var store = new WingetCheckStore(path);
        Assert.Null(store.Load());

        store.Save(Check(Now, Item("Demo.App", pinned: true, upgradedAt: Now)));
        var loaded = store.Load()!;
        Assert.Equal(Now, loaded.CheckedAt);
        Assert.Equal(Item("Demo.App", pinned: true, upgradedAt: Now), Assert.Single(loaded.Packages));
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));

        foreach (string bad in new[] { "", "{nic", "null", "{}", """{"schema":1,"checkedAt":"2026-12-28T20:00:00Z","packages":[null]}""", """{"schema":2,"checkedAt":"2026-12-28T20:00:00Z","packages":[]}""" })
        {
            File.WriteAllText(path, bad);
            Assert.Null(store.Load());
        }
    }

    // --- Updates page and findings together ---

    private sealed class MemoryStore : IWingetCheckStore
    {
        public WingetCheck? Saved { get; set; }
        public WingetCheck? Load() => Saved;
        public void Save(WingetCheck check) => Saved = check;
    }

    private MainViewModel CreateMain(IWingetService winget, MemoryStore store, AppSettings? settings = null, Func<string?>? automatic = null) => new(
        winget,
        new NavigationRedesignTests.InMemorySettingsService { Stored = settings ?? new AppSettings { BackupMode = "off" } },
        _ => { },
        new AuditLogService(Path.Combine(_tempDir, "audit.jsonl")),
        new SecurityStatusService(isAdminProvider: () => false),
        applyAppearanceAction: (_, _) => { },
        utcNowProvider: () => Now,
        wingetCheckStore: store,
        automaticConfigPathProvider: automatic);

    private static NavigationRedesignTests.StubWingetService Winget() => new()
    {
        Packages =
        [
            new("Zeta", "Zeta.App", "Unknown", "2.0", "winget"),
            new("Alpha", "Alpha.App", "1.0", "2.0", "winget"),
            new("Beta", "Beta.App", "< 1.5", "2.0", "winget"),
            new("Pinned", "Pinned.App", "1.0", "2.0", "winget", IsPinned: true, PinType: "Pinning")
        ]
    };

    [Fact]
    public async Task UnknownVersions_HaveOwnGroupAndStayOutOfBadgeAndBulkUpgrade()
    {
        var winget = Winget();
        var vm = CreateMain(winget, new MemoryStore());
        await vm.RefreshAsync();

        Assert.Equal(2, vm.RemainingCount);
        Assert.Equal(1, vm.UnknownVersionCount);
        Assert.Equal(2, vm.SelectedCount);
        Assert.Equal("Aktualizovat vše (2)", vm.UpgradeButtonText);
        Assert.Equal("2 aktualizace k instalaci", vm.Home.UpdatesHeadline);
        Assert.Contains("Neznámá nainstalovaná verze: 1", vm.Home.UpdatesSubtext);

        var last = vm.FilteredPackagesView.Cast<PackageItemViewModel>().Last();
        Assert.Equal("Zeta.App", last.Id);
        Assert.Equal(2, vm.FilteredPackagesView.Groups!.Count);
        vm.SortByCommand.Execute("Name");   // descending: the unknown group still comes last
        Assert.Equal("Zeta.App", vm.FilteredPackagesView.Cast<PackageItemViewModel>().Last().Id);

        last.IsSelected = true;
        Assert.Equal("Aktualizovat vybrané (3)", vm.UpgradeButtonText);
        await vm.Home.UpgradeAllFromHomeCommand.ExecuteAsync(null);
        Assert.Equal(["Alpha.App", "Beta.App"], winget.UpgradedIds.Order());
        Assert.Equal("Žádné aktualizace k instalaci", vm.Home.UpdatesHeadline);
    }

    [Fact]
    public async Task Findings_FollowCheckUpgradeAndRestart()
    {
        var store = new MemoryStore();
        var vm = CreateMain(Winget(), store);
        await vm.RefreshAsync();
        Assert.Equal("2 zastaralé programy", Assert.Single(vm.Findings.Findings).Title);
        Assert.True(vm.Findings.HasUnknownVersions);

        await vm.UpgradeSingleCommand.ExecuteAsync(vm.Packages.First(p => p.Id == "Alpha.App"));
        Assert.Equal("1 zastaralý program", Assert.Single(vm.Findings.Findings).Title);

        var afterRestart = CreateMain(Winget(), store);
        Assert.Equal("1 zastaralý program", Assert.Single(afterRestart.Findings.Findings).Title);
        Assert.Null(afterRestart.LastCheckedUtc);
    }

    private sealed class FailingWinget(IWingetService inner) : IWingetService
    {
        public bool Fail { get; set; }

        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default) =>
            Fail ? throw new InvalidOperationException("winget failed") : inner.GetAvailableUpgradesAsync(onLog, cancellationToken);

        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string> onLog, CancellationToken cancellationToken = default) =>
            inner.UpgradePackageAsync(package, options, onLog, cancellationToken);

        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default) =>
            inner.GetPinnedPackagesAsync(onLog, cancellationToken);

        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default) =>
            inner.PinPackageAsync(package, onLog, cancellationToken);

        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default) =>
            inner.UnpinPackageAsync(package, onLog, cancellationToken);
    }

    [Fact]
    public async Task FailedCheck_KeepsLastValidResult()
    {
        var store = new MemoryStore();
        var winget = new FailingWinget(Winget());
        var vm = CreateMain(winget, store);
        await vm.RefreshAsync();
        var valid = store.Saved;

        winget.Fail = true;
        await vm.RefreshAsync();

        Assert.Same(valid, store.Saved);
        Assert.Equal("2 zastaralé programy", Assert.Single(vm.Findings.Findings).Title);
    }

    [Fact]
    public async Task PinningProgram_ChangesFindingAtOnce()
    {
        var vm = CreateMain(Winget(), new MemoryStore());
        await vm.RefreshAsync();

        await vm.TogglePinCommand.ExecuteAsync(vm.Packages.First(p => p.Id == "Alpha.App"));

        Assert.Equal("1 zastaralý program", Assert.Single(vm.Findings.Findings).Title);
        Assert.Equal(1, vm.RemainingCount);
    }

    // --- Audit connection ---

    [Theory]
    [InlineData(null, null, "auto")]
    [InlineData(null, @"C:\Demo\gui.json", "file")]
    [InlineData("off", null, "off")]
    [InlineData("off", @"C:\Demo\gui.json", "off")]
    [InlineData("auto", @"C:\Demo\gui.json", "auto")]
    [InlineData("file", null, "auto")]
    [InlineData("nonsense", null, "auto")]
    public void SecurityAgentMode_IsDerivedForOlderSettings(string? mode, string? path, string expected) =>
        Assert.Equal(expected, AppSettings.NormalizeSecurityAgentMode(mode, path));

    [Theory]
    [InlineData(@"C:\ProgramData\Example\public\gui.json", DriveType.Fixed, true)]
    [InlineData(@"Z:\Example\gui.json", DriveType.Network, false)]
    [InlineData(@"\\server\share\gui.json", DriveType.Fixed, false)]
    [InlineData(@"C:\Example\..\gui.json", DriveType.Fixed, false)]
    [InlineData("gui.json", DriveType.Fixed, false)]
    [InlineData(null, DriveType.Fixed, false)]
    public void AutomaticPath_MustBeLocal(string? path, DriveType drive, bool accepted) =>
        Assert.Equal(accepted ? path : null, AutomaticConfigLocator.Validate(path, _ => drive));

    [Fact]
    public async Task AutomaticConnection_IsFoundLaterAndCanBeSwitched()
    {
        string? registered = null;
        var vm = CreateMain(Winget(), new MemoryStore(), automatic: () => registered);
        Assert.False(vm.Security.IsConfigured);
        Assert.Contains("nenalezen", vm.Security.ConfigModeText);

        registered = @"C:\Demo\missing\gui.json";   // audit installed while the app is running
        await vm.Security.RefreshAsync();
        Assert.Equal(registered, vm.Security.ConfigFilePath);
        Assert.Null(vm.CurrentSettings.SecurityAgentConfig);

        await vm.Security.SetConfigPathAsync(null);
        await vm.Security.RefreshAsync();
        Assert.False(vm.Security.IsConfigured);
        Assert.Equal("off", vm.CurrentSettings.SecurityAgentMode);
        Assert.False(vm.Security.CanDisconnect);

        await vm.Security.SetConfigPathAsync(@"C:\Demo\other\gui.json");
        Assert.Equal("file", vm.CurrentSettings.SecurityAgentMode);

        await vm.Security.UseAutomaticConfigAsync();
        Assert.Equal(registered, vm.Security.ConfigFilePath);
        Assert.Equal("auto", vm.CurrentSettings.SecurityAgentMode);
        Assert.Null(vm.CurrentSettings.SecurityAgentConfig);
    }

    // --- Tests never touch the user's data ---

    [Fact]
    public void ExplicitPathWithoutFallback_NeverWritesElsewhere()
    {
        string blocker = Path.Combine(_tempDir, "file");
        File.WriteAllText(blocker, "x");
        string impossible = Path.Combine(blocker, "nested");
        string userSettings = Path.Combine(AppDataPaths.LocalAppDataFolder, SettingsService.SettingsFileName);
        string userLog = Path.Combine(AppDataPaths.LocalAppDataFolder, AuditLogService.LogFileName);
        string? Snapshot(string path) => File.Exists(path) ? $"{File.GetLastWriteTimeUtc(path):O} {new FileInfo(path).Length}" : null;
        var before = (Snapshot(userSettings), Snapshot(userLog));

        var settings = new SettingsService(Path.Combine(impossible, "settings.json"));
        settings.Save(new AppSettings { UseSilent = false });
        var log = new AuditLogService(Path.Combine(impossible, "log.jsonl"));
        log.Append(new AuditLogEntry { Action = "upgrade" });

        Assert.Equal(new AppSettings(), settings.Load());
        Assert.Empty(log.ReadEntries());
        Assert.Equal(before, (Snapshot(userSettings), Snapshot(userLog)));
    }
}
