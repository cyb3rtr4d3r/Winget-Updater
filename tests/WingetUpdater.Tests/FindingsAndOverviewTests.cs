using System.Windows;
using System.Windows.Media;
using WingetUpdater.Converters;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using WingetUpdater.Views.Controls;
using WingetUpdater.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using Xunit;

namespace WingetUpdater.Tests;

public sealed class FindingsAndOverviewTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static SecurityStatus CreateCleanStatus(DateTimeOffset? now = null)
    {
        var t = now ?? FixedNow;
        return new SecurityStatus
        {
            Schema = 1,
            Device = "DEMO-PC",
            CollectedAt = t.AddHours(-2),
            LastAttempt = new SecurityLastAttempt { At = t.AddHours(-2), Ok = true, Delivered = true },
            Os = new SecurityOsInfo { Caption = "Windows 11 Pro", Build = "26300", LastBoot = t.AddDays(-5) },
            Updates = new SecurityUpdatesInfo { LastInstall = t.AddDays(-10), RebootPending = false },
            Antivirus = [new SecurityAntivirusItem { Name = "Example AV", Enabled = true, Outdated = false }],
            Defender = new SecurityDefenderInfo { Realtime = true, Signatures = t.AddDays(-1) },
            Firewall = new SecurityFirewallInfo { Domain = true, Private = true, Public = true },
            Bitlocker = [new SecurityBitLockerVolume { Mount = "C:", Protection = "On" }],
            Rdp = new SecurityRdpInfo { Enabled = true, Nla = true },
            Smb1 = false,
            OutdatedCount = 0,
            Disks = [new SecurityDiskHealth { Name = "NVMe 0", SizeGb = 500, Health = "Healthy", Wear = 10 }],
            Crashes = new SecurityCrashSummary { Days = 30, Unexpected = 0, Bluescreen = 0 },
            SecureBoot = true,
            Tpm = new SecurityTpmInfo { Present = true, Ready = true },
            Battery = null
        };
    }

    private static BackupStatusSnapshot CreateCleanBackup(DateTimeOffset? now = null)
    {
        var t = now ?? FixedNow;
        return new BackupStatusSnapshot(
            "Veeam Agent",
            BackupSourceAvailability.Available,
            [new BackupJobStatus("Daily", BackupJobResultKind.Success, t.AddHours(-6), t.AddHours(-6))]);
    }

    // --- F7.3 & F7.4: Findings Evaluator Rules & Thresholds ---

    [Fact]
    public void FindingsEvaluator_CleanStatusAndBackup_ReportsNoFindingsAndFullyClean()
    {
        var res = FindingsEvaluator.Evaluate(
            CreateCleanStatus(), true, null, CreateCleanBackup(), "auto", 3, FixedNow);

        Assert.True(res.IsFullyClean);
        Assert.Empty(res.Findings);
        Assert.Empty(res.UnknownItems);
        Assert.Equal("Žádné nálezy", res.SummaryHeadline);
    }

    [Fact]
    public void FindingsEvaluator_AntivirusAndDefender_Rules()
    {
        var allOff = CreateCleanStatus() with
        {
            Antivirus =
            [
                new SecurityAntivirusItem { Name = "AV1", Enabled = false, Outdated = false },
                new SecurityAntivirusItem { Name = "AV2", Enabled = false, Outdated = false }
            ]
        };
        var resAllOff = FindingsEvaluator.Evaluate(allOff, true, null, CreateCleanBackup(), "off", 3, FixedNow);
        Assert.Contains(resAllOff.Findings, f => f.Severity == FindingSeverity.Important && f.Title.Contains("Antivir"));

        var noAvListDefOff = CreateCleanStatus() with
        {
            Antivirus = null,
            Defender = new SecurityDefenderInfo { Realtime = false, Signatures = FixedNow.AddDays(-1) }
        };
        var resDefOff = FindingsEvaluator.Evaluate(noAvListDefOff, true, null, CreateCleanBackup(), "off", 3, FixedNow);
        Assert.Contains(resDefOff.Findings, f => f.Severity == FindingSeverity.Important && f.Title.Contains("Defender"));

        var noAvListDefNull = CreateCleanStatus() with
        {
            Antivirus = null,
            Defender = new SecurityDefenderInfo { Realtime = null, Signatures = FixedNow.AddDays(-1) }
        };
        var resDefNull = FindingsEvaluator.Evaluate(noAvListDefNull, true, null, CreateCleanBackup(), "off", 3, FixedNow);
        Assert.Empty(resDefNull.Findings);
        Assert.Contains(resDefNull.UnknownItems, u => u.Contains("Defender"));
    }

    [Fact]
    public void FindingsEvaluator_FirewallProfiles_EachProfileSeparately()
    {
        var status = CreateCleanStatus() with
        {
            Firewall = new SecurityFirewallInfo { Domain = false, Private = null, Public = false }
        };
        var res = FindingsEvaluator.Evaluate(status, true, null, null, "off", 3, FixedNow);

        Assert.Equal(2, res.Findings.Count(f => f.Severity == FindingSeverity.Important && f.Title.Contains("Firewall")));
        Assert.Contains(res.UnknownItems, u => u.Contains("privátní"));
    }

    [Fact]
    public void FindingsEvaluator_DisksHealthAndWear_BoundaryChecks()
    {
        var below = CreateCleanStatus() with
        {
            Disks = [new SecurityDiskHealth { Name = "SSD0", Health = "Healthy", Wear = 79 }]
        };
        Assert.Empty(FindingsEvaluator.Evaluate(below, true, null, null, "off", 3, FixedNow).Findings);

        var atThreshold = CreateCleanStatus() with
        {
            Disks = [new SecurityDiskHealth { Name = "SSD0", Health = "Warning", Wear = 80 }]
        };
        var resAt = FindingsEvaluator.Evaluate(atThreshold, true, null, null, "off", 3, FixedNow);
        Assert.Equal(2, resAt.Findings.Count);
        Assert.All(resAt.Findings, f => Assert.Equal(FindingSeverity.Warning, f.Severity));

        var unhealthy = CreateCleanStatus() with
        {
            Disks = [new SecurityDiskHealth { Name = "SSD0", Health = "Unhealthy", Wear = 81 }]
        };
        var resUnhealthy = FindingsEvaluator.Evaluate(unhealthy, true, null, null, "off", 3, FixedNow);
        Assert.Contains(resUnhealthy.Findings, f => f.Severity == FindingSeverity.Important && f.Title.Contains("Porucha disku"));
        Assert.Contains(resUnhealthy.Findings, f => f.Severity == FindingSeverity.Warning && f.Title.Contains("81 %"));
    }

    [Fact]
    public void FindingsEvaluator_BitLocker_DesktopWarning_LaptopImportant_EmptyUnknown()
    {
        var desktopOff = CreateCleanStatus() with
        {
            Bitlocker = [new SecurityBitLockerVolume { Mount = "C:", Protection = "Off" }],
            Battery = null
        };
        var resDesktop = FindingsEvaluator.Evaluate(desktopOff, true, null, null, "off", 3, FixedNow);
        var fDesktop = Assert.Single(resDesktop.Findings);
        Assert.Equal(FindingSeverity.Warning, fDesktop.Severity);

        var laptopOff = desktopOff with { Battery = new SecurityBatteryHealth { HealthPct = 90 } };
        var resLaptop = FindingsEvaluator.Evaluate(laptopOff, true, null, null, "off", 3, FixedNow);
        var fLaptop = Assert.Single(resLaptop.Findings);
        Assert.Equal(FindingSeverity.Important, fLaptop.Severity);

        var emptyProt = desktopOff with { Bitlocker = [new SecurityBitLockerVolume { Mount = "C:", Protection = "" }] };
        var resEmpty = FindingsEvaluator.Evaluate(emptyProt, true, null, null, "off", 3, FixedNow);
        Assert.Empty(resEmpty.Findings);
        Assert.Contains(resEmpty.UnknownItems, u => u.Contains("Šifrování C:"));
    }

    [Fact]
    public void FindingsEvaluator_AvOutdated_And_DefenderSignatures_7DayBoundary()
    {
        var avOutdated = CreateCleanStatus() with
        {
            Antivirus = [new SecurityAntivirusItem { Name = "AV", Enabled = true, Outdated = true }]
        };
        Assert.Contains(
            FindingsEvaluator.Evaluate(avOutdated, true, null, null, "off", 3, FixedNow).Findings,
            f => f.Severity == FindingSeverity.Warning && f.Title.Contains("zastaralé"));

        var defAt7d = CreateCleanStatus() with
        {
            Antivirus = null,
            Defender = new SecurityDefenderInfo { Realtime = true, Signatures = FixedNow.AddDays(-7) }
        };
        Assert.Empty(FindingsEvaluator.Evaluate(defAt7d, true, null, null, "off", 3, FixedNow).Findings);

        var defOver7d = defAt7d with
        {
            Defender = new SecurityDefenderInfo { Realtime = true, Signatures = FixedNow.AddDays(-7).AddMinutes(-1) }
        };
        Assert.Single(FindingsEvaluator.Evaluate(defOver7d, true, null, null, "off", 3, FixedNow).Findings);
    }

    [Fact]
    public void FindingsEvaluator_WindowsUpdates_35DayBoundary_And_RebootPending()
    {
        var at35d = CreateCleanStatus() with
        {
            Updates = new SecurityUpdatesInfo { LastInstall = FixedNow.AddDays(-35), RebootPending = false }
        };
        Assert.Empty(FindingsEvaluator.Evaluate(at35d, true, null, null, "off", 3, FixedNow).Findings);

        var over35d = CreateCleanStatus() with
        {
            Updates = new SecurityUpdatesInfo { LastInstall = FixedNow.AddDays(-35).AddMinutes(-1), RebootPending = true }
        };
        var res = FindingsEvaluator.Evaluate(over35d, true, null, null, "off", 3, FixedNow);
        Assert.Equal(2, res.Findings.Count);
        Assert.All(res.Findings, f => Assert.Equal(FindingSeverity.Warning, f.Severity));
    }

    [Fact]
    public void FindingsEvaluator_OsLastBoot_30DayBoundary()
    {
        var at30d = CreateCleanStatus() with
        {
            Os = new SecurityOsInfo { Caption = "Win 11", Build = "26300", LastBoot = FixedNow.AddDays(-30) }
        };
        Assert.Empty(FindingsEvaluator.Evaluate(at30d, true, null, null, "off", 3, FixedNow).Findings);

        var over30d = CreateCleanStatus() with
        {
            Os = new SecurityOsInfo { Caption = "Win 11", Build = "26300", LastBoot = FixedNow.AddDays(-30).AddMinutes(-1) }
        };
        Assert.Single(FindingsEvaluator.Evaluate(over30d, true, null, null, "off", 3, FixedNow).Findings);
    }

    [Fact]
    public void FindingsEvaluator_RdpNla_Smb1_SecureBoot_OutdatedCount()
    {
        var status = CreateCleanStatus() with
        {
            Rdp = new SecurityRdpInfo { Enabled = true, Nla = false },
            Smb1 = true,
            SecureBoot = false,
            OutdatedCount = 3
        };
        var res = FindingsEvaluator.Evaluate(status, true, null, null, "off", 3, FixedNow);
        Assert.Equal(4, res.Findings.Count);
        Assert.Contains(res.Findings, f => f.Title.Contains("NLA"));
        Assert.Contains(res.Findings, f => f.Title.Contains("SMBv1"));
        Assert.Contains(res.Findings, f => f.Title.Contains("Secure Boot"));
        var outdated = Assert.Single(res.Findings, f => f.HasUpdatesAction);
        Assert.Contains("3", outdated.Title);
    }

    [Fact]
    public void FindingsEvaluator_CrashesAndBatteryHealth_BoundaryChecks()
    {
        var below = CreateCleanStatus() with
        {
            Crashes = new SecurityCrashSummary { Days = 30, Bluescreen = 0, Unexpected = 1 },
            Battery = new SecurityBatteryHealth { HealthPct = 60 }
        };
        Assert.Empty(FindingsEvaluator.Evaluate(below, true, null, null, "off", 3, FixedNow).Findings);

        var atAndAbove = CreateCleanStatus() with
        {
            Crashes = new SecurityCrashSummary { Days = 14, Bluescreen = 1, Unexpected = 2 },
            Battery = new SecurityBatteryHealth { HealthPct = 59 }
        };
        var res = FindingsEvaluator.Evaluate(atAndAbove, true, null, null, "off", 3, FixedNow);
        Assert.Equal(3, res.Findings.Count);
        Assert.Contains(res.Findings, f => f.Title.Contains("Modré obrazovky") && f.Title.Contains("14"));
        Assert.Contains(res.Findings, f => f.Title.Contains("Restarty") && f.Title.Contains("14"));
        Assert.Contains(res.Findings, f => f.Title.Contains("59 %"));
    }

    [Fact]
    public void FindingsEvaluator_AllNullStatus_ProducesNoFindings_OnlyUnknowns_AndNotClean()
    {
        var allNull = new SecurityStatus { Schema = 1 };
        var res = FindingsEvaluator.Evaluate(allNull, true, null, null, "off", 3, FixedNow);

        Assert.Empty(res.Findings);
        Assert.False(res.IsFullyClean);
        Assert.Equal("Žádné nálezy ve zjištěných údajích", res.SummaryHeadline);
        Assert.NotEmpty(res.UnknownItems);
        Assert.StartsWith("Nezjištěno:", res.UnknownSummaryText);
    }

    [Fact]
    public void FindingsEvaluator_StaleOrFailedAudit_NeverClaimsFullyClean()
    {
        var stale = CreateCleanStatus() with { CollectedAt = FixedNow.AddDays(-11) };
        var resStale = FindingsEvaluator.Evaluate(stale, true, null, CreateCleanBackup(), "auto", 3, FixedNow);
        Assert.False(resStale.IsFullyClean);
        Assert.Equal("Žádné nálezy ve zjištěných údajích", resStale.SummaryHeadline);
        Assert.Contains("10 dní", resStale.SummaryReason);

        var failed = CreateCleanStatus() with
        {
            LastAttempt = new SecurityLastAttempt { At = FixedNow.AddHours(-1), Ok = false, Error = "timeout" }
        };
        var resFailed = FindingsEvaluator.Evaluate(failed, true, null, CreateCleanBackup(), "auto", 3, FixedNow);
        Assert.False(resFailed.IsFullyClean);
        Assert.Contains("selhal", resFailed.SummaryReason);

        var invalid = FindingsEvaluator.Evaluate(null, true, "Stav nelze přečíst", CreateCleanBackup(), "auto", 3, FixedNow);
        Assert.False(invalid.IsFullyClean);
        Assert.Contains("Stav nelze přečíst", invalid.SummaryReason);
    }

    [Fact]
    public void FindingsEvaluator_OrdersImportantBeforeWarning()
    {
        var status = CreateCleanStatus() with
        {
            Smb1 = true, // Warning
            Firewall = new SecurityFirewallInfo { Domain = false, Private = true, Public = true } // Important
        };
        var res = FindingsEvaluator.Evaluate(status, true, null, null, "off", 3, FixedNow);

        Assert.Equal(2, res.Findings.Count);
        Assert.Equal(FindingSeverity.Important, res.Findings[0].Severity);
        Assert.Equal(FindingSeverity.Warning, res.Findings[1].Severity);
    }

    // --- F7.6 & F7.7: Veeam Backup Event Evaluation & Backup Modes ---

    [Fact]
    public void VeeamBackup_Success_WarningWithDetails_MultipleWarningsNoAgeFinding()
    {
        string longReason = new string('X', 250);
        var events = new[]
        {
            new BackupRawEvent(190, 3, FixedNow.AddHours(-2), $"Backup job 'Daily' finished with Warning. Job details: {longReason}"),
            new BackupRawEvent(190, 3, FixedNow.AddDays(-2), "Backup job 'Daily' finished with Warning. Job details: Low space"),
            new BackupRawEvent(190, 4, FixedNow.AddDays(-10), "Backup job 'Daily' finished with Success.")
        };

        var snap = VeeamEventLogBackupSource.EvaluateEvents(events);
        Assert.Equal(BackupSourceAvailability.Available, snap.Availability);
        var job = Assert.Single(snap.Jobs);
        Assert.Equal("Daily", job.JobName);
        Assert.Equal(BackupJobResultKind.Warning, job.LastRunResult);
        Assert.Equal(FixedNow.AddHours(-2), job.LastCompletedAt);
        Assert.NotNull(job.WarningDetail);
        Assert.True(job.WarningDetail!.Length <= SecurityStatusService.MaxDisplayTextLength);
        Assert.Equal(longReason, job.WarningDetailFull);

        // Multiple warnings in a row count as completed -> NO age finding even though last Success was 10 days ago!
        var eval = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, snap, "auto", 3, FixedNow);
        var finding = Assert.Single(eval.Findings);
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Contains("upozorněním", finding.Title);
        Assert.Equal(job.WarningDetail, finding.Detail);
    }

    [Fact]
    public void VeeamBackup_WarningWithoutJobDetails_Running_Retry191_ErrorAfterOlderSuccess_TwoJobs()
    {
        var events = new[]
        {
            // Job A: Warning without "Job details:"
            new BackupRawEvent(190, 3, FixedNow.AddHours(-1), "Backup job 'JobA' finished with Warning."),
            // Job B: Running (110 newer than 190), plus 191 ignored
            new BackupRawEvent(110, 4, FixedNow.AddMinutes(-5), "Backup job 'JobB' started."),
            new BackupRawEvent(191, 3, FixedNow.AddMinutes(-10), "Backup job 'JobB' will retry."),
            new BackupRawEvent(190, 4, FixedNow.AddDays(-1), "Backup job 'JobB' finished."),
            // Job C: Error after older Success
            new BackupRawEvent(190, 2, FixedNow.AddHours(-3), "Backup job 'JobC' failed."),
            new BackupRawEvent(190, 4, FixedNow.AddDays(-2), "Backup job 'JobC' finished.")
        };

        var snap = VeeamEventLogBackupSource.EvaluateEvents(events);
        Assert.Equal(3, snap.Jobs.Count);

        var jobA = snap.Jobs.Single(j => j.JobName == "JobA");
        Assert.Equal(BackupJobResultKind.Warning, jobA.LastRunResult);
        Assert.Null(jobA.WarningDetail);

        var jobB = snap.Jobs.Single(j => j.JobName == "JobB");
        Assert.Equal(BackupJobResultKind.Running, jobB.LastRunResult);
        Assert.Equal(FixedNow.AddDays(-1), jobB.LastCompletedAt);

        var jobC = snap.Jobs.Single(j => j.JobName == "JobC");
        Assert.Equal(BackupJobResultKind.Error, jobC.LastRunResult);
        Assert.Equal(FixedNow.AddDays(-2), jobC.LastCompletedAt);
    }

    [Fact]
    public void VeeamBackup_AgentMessageFormat_KeepsJobsSeparate()
    {
        var events = new[]
        {
            new BackupRawEvent(190, 4, FixedNow.AddHours(-1), "Veeam Agent 'Job DEMO-PC' finished with Success.\nJob details: Backup has been created."),
            new BackupRawEvent(110, 4, FixedNow.AddHours(-2), "Veeam Agent 'Backup Job DEMO-PC' has been started."),
            new BackupRawEvent(190, 2, FixedNow.AddHours(-3), "Veeam Agent 'Documents' finished with Error.")
        };

        var snap = VeeamEventLogBackupSource.EvaluateEvents(events);
        Assert.Equal(2, snap.Jobs.Count);
        Assert.Equal(BackupJobResultKind.Success, snap.Jobs.Single(j => j.JobName == "DEMO-PC").LastRunResult);
        Assert.Equal(BackupJobResultKind.Error, snap.Jobs.Single(j => j.JobName == "Documents").LastRunResult);
    }

    [Fact]
    public void BackupAge_AtLimit_OverLimit_AtDoubleLimit_OverDoubleLimit()
    {
        BackupStatusSnapshot MakeSnap(TimeSpan age) => new(
            "Veeam Agent",
            BackupSourceAvailability.Available,
            [new BackupJobStatus("Daily", BackupJobResultKind.Success, FixedNow - age, FixedNow - age)]);

        // Limit = 3 days
        Assert.Empty(FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, MakeSnap(TimeSpan.FromDays(3)), "auto", 3, FixedNow).Findings);

        var overLimit = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, MakeSnap(TimeSpan.FromDays(3) + TimeSpan.FromMinutes(1)), "auto", 3, FixedNow);
        Assert.Equal(FindingSeverity.Warning, Assert.Single(overLimit.Findings).Severity);

        var atDouble = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, MakeSnap(TimeSpan.FromDays(6)), "auto", 3, FixedNow);
        Assert.Equal(FindingSeverity.Warning, Assert.Single(atDouble.Findings).Severity);

        var overDouble = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, MakeSnap(TimeSpan.FromDays(6) + TimeSpan.FromMinutes(1)), "auto", 3, FixedNow);
        Assert.Equal(FindingSeverity.Important, Assert.Single(overDouble.Findings).Severity);
    }

    [Fact]
    public void BackupUnavailable_MissingOrAccessDenied_IsUnknownNeverFinding_AndBackupModesWork()
    {
        var missing = new BackupStatusSnapshot("Veeam Agent", BackupSourceAvailability.LogMissing, [], "Protokol nenalezen.");
        var denied = new BackupStatusSnapshot("Veeam Agent", BackupSourceAvailability.AccessDenied, [], "Odepřený přístup.");

        var resMissing = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, missing, "auto", 3, FixedNow);
        Assert.Empty(resMissing.Findings);
        Assert.False(resMissing.IsFullyClean);
        Assert.Contains(resMissing.UnknownItems, u => u.Contains("Zálohování"));

        var resDenied = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, denied, "auto", 3, FixedNow);
        Assert.Empty(resDenied.Findings);
        Assert.False(resDenied.IsFullyClean);
        Assert.Contains(resDenied.UnknownItems, u => u.Contains("Odepřený přístup"));

        // External and Off modes ignore backup completely -> clean when security status is clean
        var resExternal = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, missing, "external", 3, FixedNow);
        Assert.True(resExternal.IsFullyClean);

        var resOff = FindingsEvaluator.Evaluate(CreateCleanStatus(), true, null, missing, "off", 3, FixedNow);
        Assert.True(resOff.IsFullyClean);
    }

    // --- F7.1: Fixed-scale 60-slot Sparkline ---

    [Fact]
    public void MetricSparkline_FixedScale_Maps0_50_100_And_1_2_60_61_Samples()
    {
        const double width = 118.0; // stepX = 118 / 59 = 2.0
        const double height = 100.0;

        Assert.Equal(100.0, MetricSparkline.MapPercentToY(0, height), 3);
        Assert.Equal(50.0, MetricSparkline.MapPercentToY(50, height), 3);
        Assert.Equal(0.0, MetricSparkline.MapPercentToY(100, height), 3);

        // 1 sample -> short segment at the far right
        var p1 = MetricSparkline.ComputeFixedScalePoints([50], width, height, 60);
        Assert.Equal(2, p1.Count);
        Assert.Equal(width - 2.0, p1[0].X, 3);
        Assert.Equal(width, p1[1].X, 3);
        Assert.Equal(50.0, p1[0].Y, 3);

        // 2 samples -> slots 58 and 59 (left side stays empty!)
        var p2 = MetricSparkline.ComputeFixedScalePoints([0, 100], width, height, 60);
        Assert.Equal(2, p2.Count);
        Assert.Equal(58 * 2.0, p2[0].X, 3);
        Assert.Equal(100.0, p2[0].Y, 3);
        Assert.Equal(width, p2[1].X, 3);
        Assert.Equal(0.0, p2[1].Y, 3);

        // 60 samples -> spans 0..width
        var s60 = Enumerable.Range(0, 60).Select(i => (double)i).ToList();
        var p60 = MetricSparkline.ComputeFixedScalePoints(s60, width, height, 60);
        Assert.Equal(60, p60.Count);
        Assert.Equal(0.0, p60[0].X, 3);
        Assert.Equal(width, p60[^1].X, 3);

        // 61 samples -> capped to newest 60
        var s61 = Enumerable.Range(0, 61).Select(i => (double)i).ToList();
        var p61 = MetricSparkline.ComputeFixedScalePoints(s61, width, height, 60);
        Assert.Equal(60, p61.Count);
        Assert.Equal(MetricSparkline.MapPercentToY(1, height), p61[0].Y, 3);
        Assert.Equal(MetricSparkline.MapPercentToY(60, height), p61[^1].Y, 3);
    }

    // --- F7.2: ComputerName & WindowTitle update after audit load ---

    [Fact]
    public async Task MainViewModel_ComputerNameAndWindowTitle_UpdateWhenSecurityAuditLoads()
    {
        var fakeSec = new FakeSecurityService(CreateCleanStatus() with { Device = "LAB-PC-99" });
        var settings = new InMemorySettingsService(new AppSettings { SecurityAgentConfig = @"C:\Demo\gui.json" });
        var vm = new MainViewModel(
            new EmptyWingetService(),
            settings,
            _ => { },
            new NullAuditLogService(),
            fakeSec,
            (_, _) => { },
            () => FixedNow,
            backupStatusSource: new FakeBackupSource(CreateCleanBackup()));

        var notified = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null)
            {
                notified.Add(e.PropertyName);
            }
        };

        await vm.Security.RefreshAsync();

        Assert.Equal("LAB-PC-99", vm.ComputerName);
        Assert.Equal("LAB-PC-99 – Winget-Updater", vm.WindowTitle);
        Assert.Contains(nameof(MainViewModel.ComputerName), notified);
        Assert.Contains(nameof(MainViewModel.WindowTitle), notified);
    }

    // --- F5.7: Contrast check for FindingImportantColor ---

    [Fact]
    public void FindingImportantColors_MeetContrastRatio45InBothThemes()
    {
        double lightRatio = SettingsViewModel.ComputeContrastRatio(
            SettingsViewModel.LightFindingImportantColor, Colors.White);
        double darkRatio = SettingsViewModel.ComputeContrastRatio(
            SettingsViewModel.DarkFindingImportantColor, Color.FromRgb(0x2B, 0x2B, 0x2B));

        Assert.True(lightRatio >= 4.5, $"Light contrast {lightRatio:F2} < 4.5");
        Assert.True(darkRatio >= 4.5, $"Dark contrast {darkRatio:F2} < 4.5");
    }

    // --- STA Rendering of FindingsPage and AboutPage in both themes ---

    [Fact]
    public void NewPages_FindingsAndAbout_RenderCleanlyInDarkAndLightThemes()
    {
        WpfStaTestRunner.Run(() =>
        {
            var fakeSec = new FakeSecurityService(CreateCleanStatus() with { Smb1 = true });
            var settings = new InMemorySettingsService(new AppSettings { SecurityAgentConfig = @"C:\Demo\gui.json" });
            var vm = new MainViewModel(
                new EmptyWingetService(),
                settings,
                _ => { },
                new NullAuditLogService(),
                fakeSec,
                (_, _) => { },
                () => FixedNow,
                backupStatusSource: new FakeBackupSource(CreateCleanBackup()));

            vm.Security.RefreshAsync().GetAwaiter().GetResult();
            vm.Home.RefreshBackupStatusAsync().GetAwaiter().GetResult();
            vm.Findings.Reevaluate();

            Assert.Equal(1, vm.Findings.FindingsCount);
            Assert.True(vm.Findings.HasFindingsBadge);
            Assert.NotEmpty(vm.About.ChangelogText);
            vm.Findings.AcknowledgeMonthCommand.Execute(vm.Findings.Findings[0]);   // renders the accepted section too
            Assert.True(vm.Findings.HasAccepted);

            foreach (var theme in new[] { ApplicationTheme.Dark, ApplicationTheme.Light })
            {
                var resources = new ResourceDictionary();
                SettingsViewModel.ApplyDynamicBrushes(resources, theme, "app");

                var findingsPage = new FindingsPage(vm.Findings);
                findingsPage.Resources.MergedDictionaries.Add(resources);
                findingsPage.Measure(new Size(900, 700));
                findingsPage.Arrange(new Rect(0, 0, 900, 700));
                findingsPage.UpdateLayout();

                var aboutPage = new AboutPage(vm.About);
                aboutPage.Resources.MergedDictionaries.Add(resources);
                aboutPage.Measure(new Size(900, 700));
                aboutPage.Arrange(new Rect(0, 0, 900, 700));
                aboutPage.UpdateLayout();
            }
        });
    }

    private sealed class EmptyWingetService : IWingetService
    {
        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPackage>>([]);

        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);

        public Task<PackageUpgradeResult> UpgradePackageAsync(WingetPackage package, UpgradeOptions options, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0, null));

        public Task<PackageUpgradeResult> PinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0, null));

        public Task<PackageUpgradeResult> UnpinPackageAsync(WingetPackage package, Action<string>? onLog = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(true, 0, null));
    }

    private sealed class InMemorySettingsService(AppSettings initial) : ISettingsService
    {
        private AppSettings _current = initial;
        public string SettingsFilePath => @"C:\Demo\settings-wpf.json";
        public AppSettings Load() => _current;
        public void Save(AppSettings settings) => _current = settings;
    }

    private sealed class NullAuditLogService : IAuditLogService
    {
        public string LogFilePath => @"C:\Demo\audit-log.jsonl";
        public string ActiveLogFilePath => LogFilePath;
        public void Append(AuditLogEntry entry) { }
        public IReadOnlyList<AuditLogEntry> ReadEntries() => [];
        public void OpenLogFile() { }
    }

    private sealed class FakeSecurityService(SecurityStatus status) : ISecurityStatusService
    {
        public DateTimeOffset UtcNow => FixedNow;
        public bool IsRunningAsAdministrator() => false;
        public Task<SecurityConfigLoadResult> LoadConfigAsync(string path, CancellationToken ct = default)
            => Task.FromResult(new SecurityConfigLoadResult(
                SecurityLoadStatus.Ok,
                new SecurityAgentConfig { Schema = 1, TaskName = @"\Example\Audit", StatusFile = @"C:\Demo\status.json", PortalUrl = "https://portal.example/devices" },
                null));
        public Task<SecurityStatusLoadResult> LoadStatusAsync(string path, CancellationToken ct = default)
            => Task.FromResult(new SecurityStatusLoadResult(SecurityLoadStatus.Ok, status, null));
        public Task<SecurityTaskRunResult> RunAuditTaskAsync(string taskName, CancellationToken ct = default)
            => Task.FromResult(new SecurityTaskRunResult(true, 0, null));
        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default) => Task.CompletedTask;
        public void OpenPortalUrl(string url) { }
    }

    private sealed class FakeBackupSource(BackupStatusSnapshot snapshot) : IBackupStatusSource
    {
        public string ToolName => snapshot.ToolName;
        public BackupStatusSnapshot ReadStatus() => snapshot;
    }
}
