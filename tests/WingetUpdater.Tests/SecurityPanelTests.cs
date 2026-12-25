using System.IO;
using System.Text.Json;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Xunit;

namespace WingetUpdater.Tests;

public class SecurityPanelTests : IDisposable
{
    private readonly string _tempDir;

    public SecurityPanelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterSecTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private string SamplePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Samples", fileName);

    private string WriteConfigFile(string statusFile, string taskName = @"\Example\Device audit", string? portalUrl = "https://portal.example/devices", int schema = 1)
    {
        string cfgPath = Path.Combine(_tempDir, $"gui_{Guid.NewGuid():N}.json");
        var payload = new
        {
            schema,
            taskName,
            statusFile,
            portalUrl
        };
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(payload));
        return cfgPath;
    }

    [Fact]
    public async Task LoadSampleOk_PopulatesHeaderPortalAndSixNeutralCards()
    {
        string statusPath = Path.Combine(_tempDir, "status-ok.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        var now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var service = new SecurityStatusService(
            utcNowProvider: () => now,
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        Assert.True(vm.IsConfigured);
        Assert.True(vm.HasLoadedFacts);
        Assert.False(vm.HasPrimaryStateMessage);
        Assert.False(vm.HasLastAttemptFailed);
        Assert.False(vm.HasStaleDataWarning);
        Assert.False(vm.HasDeliveryPendingWarning);
        Assert.Equal("DEMO-PC", vm.DeviceName);
        Assert.True(vm.HasPortalUrl);
        Assert.Equal("portal.example", vm.PortalDomain);
        Assert.Equal("Portál (portal.example)", vm.PortalButtonText);
        Assert.Equal(3, vm.Cards.Count);

        var sysCard = vm.Cards.Single(c => c.Title == "Systém a data");
        Assert.Contains(sysCard.Rows, r => r.Label == "Šifrování C:" && r.Value == "vypnuto");
        Assert.Contains(sysCard.Rows, r => r.Label == "Zastaralé programy" && r.Value == "4");

        var remoteCard = vm.Cards.Single(c => c.Title == "Vzdálený přístup");
        Assert.Contains(remoteCard.Rows, r => r.Label == "SMBv1" && r.Value == "vypnuto");
    }

    [Fact]
    public async Task LoadSampleFailed_ShowsFailureBannerAndKeepsLastValidFacts()
    {
        string statusPath = Path.Combine(_tempDir, "status-failed.json");
        File.Copy(SamplePath("status-failed.json"), statusPath);
        string configPath = WriteConfigFile(statusPath, portalUrl: null);

        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var service = new SecurityStatusService(
            utcNowProvider: () => now,
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        Assert.True(vm.HasLoadedFacts);
        Assert.True(vm.HasLastAttemptFailed);
        Assert.Equal("Poslední pokus selhal: sběr nevytvořil výstup", vm.LastAttemptFailedMessage);
        Assert.False(vm.HasDeliveryPendingWarning);
        Assert.False(vm.HasPortalUrl);
        Assert.Equal("DEMO-PC", vm.DeviceName);
        Assert.Equal(3, vm.Cards.Count);

        var sysCard = vm.Cards.Single(c => c.Title == "Systém a data");
        Assert.Contains(sysCard.Rows, r => r.Label == "Šifrování C:" && r.Value == "zapnuto");
    }

    [Fact]
    public async Task AllNullFields_ShowsNezjistenoEverywhere()
    {
        string statusPath = Path.Combine(_tempDir, "status-nulls.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": null,
              "lastAttempt": null,
              "collectedAt": null,
              "os": null,
              "updates": null,
              "antivirus": null,
              "defender": null,
              "firewall": null,
              "bitlocker": null,
              "rdp": null,
              "smb1": null,
              "outdatedCount": null,
              "collectErrors": null
            }
            """);
        string configPath = WriteConfigFile(statusPath);

        var service = new SecurityStatusService(
            utcNowProvider: () => DateTimeOffset.UtcNow,
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        Assert.True(vm.HasLoadedFacts);
        Assert.Equal("nezjištěno", vm.DeviceName);
        Assert.Equal("nezjištěno", vm.CollectedAtText);
        Assert.Equal("nezjištěno", vm.CollectedAgeText);
        Assert.Equal(3, vm.Cards.Count);
        foreach (var card in vm.Cards)
        {
            Assert.All(card.Rows, row => Assert.Equal("nezjištěno", row.Value));
        }
    }

    [Fact]
    public async Task MissingEmptyCorruptAndOversizedStatusFiles_ReturnExpectedStates()
    {
        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        // Missing
        string missingPath = Path.Combine(_tempDir, "does-not-exist.json");
        var missingRes = await service.LoadStatusAsync(missingPath);
        Assert.Equal(SecurityLoadStatus.Missing, missingRes.Status);
        var vmMissing = new SecurityViewModel(service, WriteConfigFile(missingPath));
        await vmMissing.RefreshAsync();
        Assert.Equal("Čeká na první audit", vmMissing.PrimaryStateMessage);
        Assert.False(vmMissing.HasLoadedFacts);

        // Empty
        string emptyPath = Path.Combine(_tempDir, "empty.json");
        File.WriteAllText(emptyPath, string.Empty);
        var emptyRes = await service.LoadStatusAsync(emptyPath);
        Assert.Equal(SecurityLoadStatus.Invalid, emptyRes.Status);

        // Corrupted
        string corruptPath = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(corruptPath, "{ broken json");
        var vmCorrupt = new SecurityViewModel(service, WriteConfigFile(corruptPath));
        await vmCorrupt.RefreshAsync();
        Assert.Equal("Stav nelze přečíst", vmCorrupt.PrimaryStateMessage);

        // > 1 MB
        string bigPath = Path.Combine(_tempDir, "oversized.json");
        File.WriteAllText(bigPath, new string(' ', SecurityStatusService.MaxFileSizeBytes + 10));
        var bigRes = await service.LoadStatusAsync(bigPath);
        Assert.Equal(SecurityLoadStatus.Invalid, bigRes.Status);
    }

    [Fact]
    public async Task HigherSchemaAndUnknownKeys_HandledAccordingToContract()
    {
        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        // Schema 2 -> UnsupportedSchema ("Aktualizuj aplikaci")
        string schema2Path = Path.Combine(_tempDir, "schema2.json");
        File.WriteAllText(schema2Path, """{"schema": 2, "device": "DEMO-PC"}""");
        var vm2 = new SecurityViewModel(service, WriteConfigFile(schema2Path));
        await vm2.RefreshAsync();
        Assert.Equal("Aktualizuj aplikaci", vm2.PrimaryStateMessage);

        // Unknown extra keys -> ignored cleanly
        string extraPath = Path.Combine(_tempDir, "extra.json");
        File.WriteAllText(extraPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "futureField": {"nested": [1, 2, 3]},
              "bitlocker": [{"mount": "C:", "protection": "WeirdValue"}],
              "lastAttempt": {"at": "2026-12-20T18:01:10Z", "ok": true, "delivered": false}
            }
            """);
        var vmExtra = new SecurityViewModel(service, WriteConfigFile(extraPath));
        await vmExtra.RefreshAsync();
        Assert.True(vmExtra.HasLoadedFacts);
        Assert.Equal("Výsledek zatím neodešel", vmExtra.DeliveryPendingMessage);
        var sysCard = vmExtra.Cards.Single(c => c.Title == "Systém a data");
        Assert.Contains(sysCard.Rows, r => r.Label == "Šifrování C:" && r.Value == "nezjištěno");
    }

    [Fact]
    public async Task CollectedAtAge_9DaysNoWarning_11DaysShowsStaleWarning()
    {
        string statusPath = Path.Combine(_tempDir, "age.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "collectedAt": "2026-12-10T12:00:00Z"
            }
            """);
        string configPath = WriteConfigFile(statusPath);

        // 9 days old -> no warning
        var service9 = new SecurityStatusService(
            utcNowProvider: () => new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);
        var vm9 = new SecurityViewModel(service9, configPath);
        await vm9.RefreshAsync();
        Assert.False(vm9.HasStaleDataWarning);

        // 11 days old -> warning
        var service11 = new SecurityStatusService(
            utcNowProvider: () => new DateTimeOffset(2026, 12, 21, 13, 0, 0, TimeSpan.Zero),
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);
        var vm11 = new SecurityViewModel(service11, configPath);
        await vm11.RefreshAsync();
        Assert.True(vm11.HasStaleDataWarning);
        Assert.Equal("Údaje jsou staré 11 dní", vm11.StaleDataMessage);
    }

    [Theory]
    [InlineData(@"\a"" /x")]
    [InlineData("a&b")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Example\\NoLeadingSlash")]
    public void InvalidTaskNames_AreRejected(string badTaskName)
    {
        Assert.False(SecurityStatusService.IsValidTaskName(badTaskName));
    }

    [Fact]
    public void ValidTaskName_IsAccepted()
    {
        Assert.True(SecurityStatusService.IsValidTaskName(@"\Example\Device audit"));
    }

    [Theory]
    [InlineData(@"\\server\share\status.json")]
    [InlineData(@"\\?\C:\ProgramData\Example\status.json")]
    [InlineData(@"\\.\C:\ProgramData\Example\status.json")]
    [InlineData(@"C:\ProgramData\..\Windows\status.json")]
    [InlineData(@"relative\status.json")]
    [InlineData("")]
    public void InvalidStatusFilePaths_AreRejected(string badPath)
    {
        Assert.False(SecurityStatusService.IsValidStatusFilePath(badPath));
    }

    [Theory]
    [InlineData("http://portal.example/devices")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pass@portal.example/devices")]
    public void InvalidPortalUrls_AreRejected(string badUrl)
    {
        Assert.False(SecurityStatusService.IsValidPortalUrl(badUrl));
    }

    [Fact]
    public async Task RunAuditTaskAsync_PassesExactSchtasksExecutableAndArguments()
    {
        string? capturedExe = null;
        IReadOnlyList<string>? capturedArgs = null;

        var service = new SecurityStatusService(
            processRunner: (exe, args, _) =>
            {
                capturedExe = exe;
                capturedArgs = args;
                return Task.FromResult(new SecurityTaskRunResult(true, 0));
            },
            isAdminProvider: () => false);

        var result = await service.RunAuditTaskAsync(@"\Example\Device audit");

        Assert.True(result.Started);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), capturedExe);
        Assert.Equal(["/run", "/tn", @"\Example\Device audit"], capturedArgs);
    }

    [Fact]
    public async Task RunAuditAsync_CompletesWhenNewerLastAttemptAtAppears()
    {
        string statusPath = Path.Combine(_tempDir, "poll-status.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        var currentUtc = new DateTimeOffset(2026, 12, 20, 18, 5, 0, TimeSpan.Zero);
        int polls = 0;

        var service = new SecurityStatusService(
            utcNowProvider: () => currentUtc,
            delayProvider: (delay, _) =>
            {
                polls++;
                currentUtc = currentUtc.Add(delay);
                if (polls == 2)
                {
                    File.WriteAllText(statusPath, """
                        {
                          "schema": 1,
                          "device": "DEMO-PC-UPDATED",
                          "lastAttempt": {"at": "2026-12-20T18:05:04Z", "ok": true, "error": null, "delivered": true},
                          "collectedAt": "2026-12-20T18:05:02Z"
                        }
                        """);
                }
                return Task.CompletedTask;
            },
            processRunner: (_, _, _) => Task.FromResult(new SecurityTaskRunResult(true, 0)),
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(
            service,
            configPath,
            auditTimeout: TimeSpan.FromMinutes(10),
            auditPollInterval: TimeSpan.FromSeconds(2));

        await vm.RefreshAsync();
        Assert.Equal("DEMO-PC", vm.DeviceName);

        await vm.RunAuditAsync();

        Assert.False(vm.IsAuditRunning);
        Assert.False(vm.HasAuditError);
        Assert.Equal(2, polls);
        Assert.Equal("DEMO-PC-UPDATED", vm.DeviceName);
    }

    [Fact]
    public async Task RunAuditAsync_NonZeroExitCode_FailsImmediatelyWithoutPolling()
    {
        string statusPath = Path.Combine(_tempDir, "fail-run.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        int delayCalls = 0;
        var service = new SecurityStatusService(
            delayProvider: (_, _) => { delayCalls++; return Task.CompletedTask; },
            processRunner: (_, _, _) => Task.FromResult(new SecurityTaskRunResult(true, 1, "Access denied")),
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();
        await vm.RunAuditAsync();

        Assert.Equal(0, delayCalls);
        Assert.True(vm.HasAuditError);
        Assert.Contains("Access denied", vm.AuditErrorMessage);
    }

    [Fact]
    public async Task RunAuditAsync_TimeoutExceeded_StopsWithTimeoutError()
    {
        string statusPath = Path.Combine(_tempDir, "timeout-status.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        var currentUtc = new DateTimeOffset(2026, 12, 20, 18, 5, 0, TimeSpan.Zero);
        var service = new SecurityStatusService(
            utcNowProvider: () => currentUtc,
            delayProvider: (delay, _) =>
            {
                currentUtc = currentUtc.Add(delay);
                return Task.CompletedTask;
            },
            processRunner: (_, _, _) => Task.FromResult(new SecurityTaskRunResult(true, 0)),
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(
            service,
            configPath,
            auditTimeout: TimeSpan.FromSeconds(6),
            auditPollInterval: TimeSpan.FromSeconds(2));

        await vm.RefreshAsync();
        await vm.RunAuditAsync();

        Assert.False(vm.IsAuditRunning);
        Assert.True(vm.HasAuditError);
        Assert.Contains("10 min", vm.AuditErrorMessage);
    }

    [Fact]
    public async Task RunningAsAdministrator_DisablesAuditAndShowsWarning()
    {
        string statusPath = Path.Combine(_tempDir, "admin-status.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => true);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        Assert.True(vm.IsRunningAsAdministrator);
        Assert.False(vm.CanRunAudit);
        Assert.False(string.IsNullOrWhiteSpace(vm.AdminWarningMessage));
    }

    [Fact]
    public void WithoutSecurityAgentConfig_PanelIsHiddenAndOldSettingsFileLoadsCleanly()
    {
        string oldSettingsPath = Path.Combine(_tempDir, "settings-wpf.json");
        File.WriteAllText(oldSettingsPath, """
            {
              "useSilent": false,
              "acceptPackageAgreements": true,
              "includeUnknown": false,
              "showPinned": true,
              "themePreference": "Dark",
              "sortColumn": "Name",
              "sortDescending": false
            }
            """);

        var settingsService = new SettingsService(oldSettingsPath, oldSettingsPath);
        var loaded = settingsService.Load();
        Assert.Null(loaded.SecurityAgentConfig);
        Assert.False(loaded.UseSilent);

        var winget = new DummyWingetService();
        var secService = new SecurityStatusService(isAdminProvider: () => false);
        var mainVm = new MainViewModel(winget, settingsService, _ => { }, securityStatusService: secService);

        Assert.False(mainVm.Security.IsConfigured);
        Assert.False(mainVm.ShowSecurity);
        Assert.False(mainVm.ShowPostUpgradeAuditOffer);
    }

    [Fact]
    public async Task LongTextInStatusFile_IsTruncatedTo200Characters()
    {
        string longDevice = new string('X', 350);
        string statusPath = Path.Combine(_tempDir, "long-text.json");
        File.WriteAllText(statusPath, $$"""{"schema": 1, "device": "{{longDevice}}"}""");
        string configPath = WriteConfigFile(statusPath);

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        Assert.True(vm.DeviceName.Length <= SecurityStatusService.MaxDisplayTextLength);
    }

    [Fact]
    public async Task DefenderInfo_DisplaysRealtimeAndSignaturesAndHandlesNullFields()
    {
        var sigUtc = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
        string statusPath = Path.Combine(_tempDir, "defender.json");
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "antivirus": [{"name": "Example AV", "enabled": true, "outdated": false}],
              "defender": {"realtime": true, "signatures": "2026-12-20T03:00:00Z"}
            }
            """);
        string configPath = WriteConfigFile(statusPath);

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        var avCard = vm.Cards.Single(c => c.Title == "Ochrana");
        Assert.Contains(avCard.Rows, r => r.Label == "Defender – ochrana v reálném čase" && r.Value == "zapnuto");
        Assert.Contains(avCard.Rows, r => r.Label == "Defender – signatury" && r.Value == SecurityViewModel.FormatLocalDateTime(sigUtc));

        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC",
              "defender": {"realtime": null, "signatures": null}
            }
            """);
        await vm.RefreshAsync();

        avCard = vm.Cards.Single(c => c.Title == "Ochrana");
        Assert.Contains(avCard.Rows, r => r.Label == "Defender – ochrana v reálném čase" && r.Value == "nezjištěno");
        Assert.Contains(avCard.Rows, r => r.Label == "Defender – signatury" && r.Value == "nezjištěno");
    }

    [Fact]
    public async Task RunAuditAsync_ReReadsBaselineBeforeStartingTask_WhenStatusChangedAfterPanelOpened()
    {
        string statusPath = Path.Combine(_tempDir, "changed-between.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath);

        var currentUtc = new DateTimeOffset(2026, 12, 20, 18, 10, 0, TimeSpan.Zero);
        int polls = 0;

        var service = new SecurityStatusService(
            utcNowProvider: () => currentUtc,
            delayProvider: (delay, _) =>
            {
                polls++;
                currentUtc = currentUtc.Add(delay);
                if (polls == 2)
                {
                    File.WriteAllText(statusPath, """
                        {
                          "schema": 1,
                          "device": "DEMO-PC-NEW",
                          "lastAttempt": {"at": "2026-12-20T18:10:05Z", "ok": true, "error": null, "delivered": true},
                          "collectedAt": "2026-12-20T18:10:03Z"
                        }
                        """);
                }
                return Task.CompletedTask;
            },
            processRunner: (_, _, _) => Task.FromResult(new SecurityTaskRunResult(true, 0)),
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(
            service,
            configPath,
            auditTimeout: TimeSpan.FromMinutes(10),
            auditPollInterval: TimeSpan.FromSeconds(2));

        await vm.RefreshAsync();
        Assert.Equal("DEMO-PC", vm.DeviceName);

        // Simulate status.json changing between opening the panel and clicking "Audit nyní".
        File.WriteAllText(statusPath, """
            {
              "schema": 1,
              "device": "DEMO-PC-MIDDLE",
              "lastAttempt": {"at": "2026-12-20T18:05:00Z", "ok": true, "error": null, "delivered": true},
              "collectedAt": "2026-12-20T18:04:55Z"
            }
            """);

        await vm.RunAuditAsync();

        Assert.False(vm.IsAuditRunning);
        Assert.False(vm.HasAuditError);
        Assert.Equal(2, polls);
        Assert.Equal("DEMO-PC-NEW", vm.DeviceName);
    }

    [Fact]
    public async Task MissingAndInvalidConfigFile_ShowsConfigSpecificMessagesNotWaitingForAudit()
    {
        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        // Missing gui.json
        string missingCfg = Path.Combine(_tempDir, "missing-gui.json");
        var vmMissing = new SecurityViewModel(service, missingCfg);
        await vmMissing.RefreshAsync();
        Assert.Equal("Konfigurační soubor nenalezen", vmMissing.PrimaryStateMessage);
        Assert.NotEqual("Čeká na první audit", vmMissing.PrimaryStateMessage);

        // Invalid taskName in gui.json
        string badTaskCfg = WriteConfigFile(
            Path.Combine(_tempDir, "status.json"),
            taskName: "bad&task");
        var vmBadTask = new SecurityViewModel(service, badTaskCfg);
        await vmBadTask.RefreshAsync();
        Assert.Equal("Konfigurace obsahuje neplatný název úlohy.", vmBadTask.PrimaryStateMessage);

        // Invalid portalUrl in gui.json
        string badUrlCfg = WriteConfigFile(
            Path.Combine(_tempDir, "status.json"),
            portalUrl: "http://portal.example/devices");
        var vmBadUrl = new SecurityViewModel(service, badUrlCfg);
        await vmBadUrl.RefreshAsync();
        Assert.Equal("Konfigurace obsahuje neplatnou adresu portálu.", vmBadUrl.PrimaryStateMessage);
    }

    [Theory]
    [InlineData("true", "ano")]
    [InlineData("false", "ne")]
    [InlineData("null", "nezjištěno")]
    public async Task RebootPending_DisplaysAnoNeNezjisteno(string jsonValue, string expectedText)
    {
        string statusPath = Path.Combine(_tempDir, $"reboot-{jsonValue}.json");
        File.WriteAllText(statusPath, $$"""
            {
              "schema": 1,
              "device": "DEMO-PC",
              "updates": {"lastInstall": "2026-12-19T22:46:25Z", "rebootPending": {{jsonValue}}}
            }
            """);
        string configPath = WriteConfigFile(statusPath);

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);
        await vm.RefreshAsync();

        var sysCard = vm.Cards.Single(c => c.Title == "Systém a data");
        var rebootRow = sysCard.Rows.Single(r => r.Label == "Čeká na restart");
        Assert.Equal(expectedText, rebootRow.Value);
    }

    [Fact]
    public async Task RefreshAsync_WithValidPortalUrl_LastHasPortalUrlNotificationHasValueTrue()
    {
        string statusPath = Path.Combine(_tempDir, "portal-notify.json");
        File.Copy(SamplePath("status-ok.json"), statusPath);
        string configPath = WriteConfigFile(statusPath, portalUrl: "https://portal.example/devices");

        var service = new SecurityStatusService(
            delayProvider: (_, _) => Task.CompletedTask,
            isAdminProvider: () => false);

        var vm = new SecurityViewModel(service, configPath);

        var observedHasPortalValues = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SecurityViewModel.HasPortalUrl))
            {
                observedHasPortalValues.Add(vm.HasPortalUrl);
            }
        };

        await vm.RefreshAsync();

        Assert.NotEmpty(observedHasPortalValues);
        Assert.True(observedHasPortalValues[^1]);
    }

    private sealed class DummyWingetService : IWingetService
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
}
