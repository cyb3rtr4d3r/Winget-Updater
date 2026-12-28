using System.IO;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Xunit;

namespace WingetUpdater.Tests;

public sealed class FindingAcknowledgementTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 20, 0, 0, TimeSpan.Zero);
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterTests_{Guid.NewGuid():N}");

    public FindingAcknowledgementTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private static SecurityStatus Clean() => new()
    {
        Schema = 1,
        CollectedAt = Now,
        LastAttempt = new SecurityLastAttempt { At = Now, Ok = true },
        Os = new SecurityOsInfo { LastBoot = Now.AddDays(-1) },
        Updates = new SecurityUpdatesInfo { LastInstall = Now.AddDays(-1), RebootPending = false },
        Antivirus = [new SecurityAntivirusItem { Name = "Example AV", Enabled = true, Outdated = false }],
        Firewall = new SecurityFirewallInfo { Domain = true, Private = true, Public = true },
        Bitlocker = [new SecurityBitLockerVolume { Mount = "C:", Protection = "On" }],
        Rdp = new SecurityRdpInfo { Enabled = false },
        Smb1 = false,
        SecureBoot = true,
        Disks = [],
        Crashes = new SecurityCrashSummary { Days = 30, Unexpected = 0, Bluescreen = 0 },
        Outdated = [],
        OutdatedCheckedAt = Now
    };

    private static SecurityStatus WithCrashes(int? count) => Clean() with
    {
        Crashes = new SecurityCrashSummary { Days = 30, Unexpected = 0, Bluescreen = count }
    };

    private static SecurityStatus WithOutdated(params string[] ids) => Clean() with
    {
        Outdated = ids.Select(i => new OutdatedProgram { Id = i, Name = i, Current = "1", Available = "2", VersionKnown = true }).ToList()
    };

    private static FindingsEvaluationResult Evaluate(
        SecurityStatus? status,
        IReadOnlyList<FindingAcknowledgement>? acks = null,
        DateTimeOffset? now = null,
        BackupStatusSnapshot? backup = null) =>
        FindingsEvaluator.Evaluate(status, true, null, backup, backup is null ? "off" : "auto", 3, now ?? Now, acknowledgements: acks);

    private static IReadOnlyList<FindingAcknowledgement> Accept(FindingsEvaluationResult result, int days = 30) =>
        result.Findings.GroupBy(f => f.Code).Select(g => FindingAcknowledgement.Create(FindingState.Merge(g), days, Now)).ToList();

    // --- Code and fingerprint ---

    [Fact]
    public void Fingerprint_IsStableAndIgnoresOrderAndCase()
    {
        var a = new FindingState("outdated-programs", FindingSeverity.Warning, 2, ["One.App", "Two.App"]);
        var b = new FindingState("outdated-programs", FindingSeverity.Warning, 2, ["two.app", "one.app"]);

        Assert.Equal(a.Fingerprint, b.Fingerprint);
        Assert.NotEqual(a.Fingerprint, (a with { Level = 3 }).Fingerprint);
        Assert.NotEqual(a.Fingerprint, (a with { Severity = FindingSeverity.Important }).Fingerprint);
        // Fixed value: a change here would drop every stored acknowledgement.
        Assert.Equal("a8f27a8a3e5e5bb87338fb7fa8488c02da3fed76655d6aed6ba98ca675ca852a", new FindingState("smb1", FindingSeverity.Warning).Fingerprint);
    }

    [Fact]
    public void CodeAndState_DoNotDependOnElapsedTimeOrPeriodText()
    {
        var early = Clean() with { Os = new SecurityOsInfo { LastBoot = Now.AddDays(-31) } };
        var late = Clean() with { Os = new SecurityOsInfo { LastBoot = Now.AddDays(-60) } };
        Assert.Equal(FindingState.Merge(Evaluate(early).Findings).Fingerprint, FindingState.Merge(Evaluate(late).Findings).Fingerprint);

        var otherPeriod = WithCrashes(2) with { Crashes = new SecurityCrashSummary { Days = 14, Unexpected = 0, Bluescreen = 2 } };
        Assert.Equal(
            FindingState.Merge(Evaluate(WithCrashes(2)).Findings).Fingerprint,
            FindingState.Merge(Evaluate(otherPeriod).Findings).Fingerprint);
    }

    // --- Accepting ---

    [Fact]
    public void Accepted_IsNotCountedAndHeadlineStaysHonest()
    {
        var result = Evaluate(WithCrashes(2), Accept(Evaluate(WithCrashes(2))));

        Assert.Equal(0, result.FindingsCount);
        Assert.Equal("Žádné nové nálezy, přijaté: 1", result.SummaryHeadline);
        Assert.False(result.IsFullyClean);
        Assert.Equal(Now.AddDays(30), Assert.Single(result.Accepted).ExpiresAt);
    }

    [Fact]
    public void ImportantFinding_IsAcceptedForSevenDaysAtMost()
    {
        var status = Clean() with { Firewall = new SecurityFirewallInfo { Domain = true, Private = true, Public = false } };
        var ack = Assert.Single(Accept(Evaluate(status), days: 90));

        Assert.Equal(Now.AddDays(7), ack.ExpiresAt);
        Assert.Empty(Evaluate(status, [ack with { ExpiresAt = Now.AddDays(90) }]).Accepted);
    }

    [Fact]
    public void Acceptance_EndsAtExpiryAndWithWrongClock()
    {
        var status = WithCrashes(2);
        var acks = Accept(Evaluate(status));

        Assert.Single(Evaluate(status, acks, Now.AddDays(30).AddSeconds(-1)).Accepted);
        var expired = Evaluate(status, acks, Now.AddDays(30));
        Assert.Contains(expired.Findings, f => f.Code == FindingCodes.Bluescreens);
        Assert.Empty(expired.Accepted);
        Assert.Empty(expired.Acknowledgements);
        Assert.Equal(1, Evaluate(status, acks, Now.AddDays(-2)).FindingsCount);
    }

    // --- Worse × better ---

    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    public void HigherCountEndsAcceptance_LowerDoesNot(int count, bool stays) =>
        Assert.Equal(stays ? 1 : 0, Evaluate(WithCrashes(count), Accept(Evaluate(WithCrashes(2)))).Accepted.Count);

    [Fact]
    public void NewProgramEndsAcceptance_EvenWithSameCount()
    {
        var acks = Accept(Evaluate(WithOutdated("One.App", "Two.App")));

        Assert.Single(Evaluate(WithOutdated("two.app"), acks).Accepted);
        Assert.Equal(1, Evaluate(WithOutdated("One.App", "Three.App"), acks).FindingsCount);
    }

    [Fact]
    public void HigherSeverityEndsAcceptance()
    {
        SecurityStatus Disk(string health) => Clean() with
        {
            Disks = [new SecurityDiskHealth { Name = "Disk 0", Health = health, Wear = 1 }]
        };
        var acks = Accept(Evaluate(Disk("Warning")));

        Assert.Single(Evaluate(Disk("Warning"), acks).Accepted);
        Assert.Equal(1, Evaluate(Disk("Unhealthy"), acks).FindingsCount);
    }

    [Fact]
    public void SecondDiskOfTheSameName_IsNotHiddenByAcceptanceOfTheFirst()
    {
        SecurityStatus Disks(params string[] health) => Clean() with
        {
            Disks = health.Select(h => new SecurityDiskHealth { Name = "Same", Health = h, Wear = 1 }).ToList()
        };
        var acks = Accept(Evaluate(Disks("Warning", "Healthy")));

        Assert.Equal(2, Evaluate(Disks("Warning", "Warning"), acks).FindingsCount);
    }

    // --- Resolved × source not available ---

    [Fact]
    public void ResolvedFinding_IsReportedAgainWhenItReturns()
    {
        var acks = Accept(Evaluate(WithCrashes(2)));

        var resolved = Evaluate(WithCrashes(0), acks);
        Assert.Empty(resolved.Acknowledgements);
        Assert.True(resolved.IsFullyClean);
        Assert.Equal(1, Evaluate(WithCrashes(1), resolved.Acknowledgements).FindingsCount);
    }

    [Fact]
    public void MissingSource_KeepsAcceptance()
    {
        var acks = Accept(Evaluate(WithCrashes(2)));

        Assert.Single(Evaluate(null, acks).Acknowledgements);
        Assert.Single(Evaluate(WithCrashes(null), acks).Acknowledgements);
        Assert.Single(Evaluate(Clean() with { Crashes = null }, acks).Acknowledgements);

        var disk = Clean() with { Disks = [new SecurityDiskHealth { Name = "Disk 0", Health = "Warning", Wear = 1 }] };
        var diskAcks = Accept(Evaluate(disk));
        Assert.Single(Evaluate(Clean() with { Disks = null }, diskAcks).Acknowledgements);
        Assert.Empty(Evaluate(Clean(), diskAcks).Acknowledgements);

        var programs = Accept(Evaluate(WithOutdated("One.App")));
        Assert.Single(Evaluate(Clean() with { Outdated = null }, programs).Acknowledgements);
        Assert.Empty(Evaluate(WithOutdated(), programs).Acknowledgements);
    }

    [Fact]
    public void BackupAcceptance_SurvivesUnavailableSourceAndRunningJob()
    {
        BackupStatusSnapshot Backup(BackupJobResultKind kind) => new(
            "Example Backup", BackupSourceAvailability.Available, [new BackupJobStatus("Daily", kind, Now, Now)]);
        var acks = Accept(Evaluate(Clean(), backup: Backup(BackupJobResultKind.Error)));
        Assert.Equal("backup-result:Daily", Assert.Single(acks).State.Code);

        Assert.Single(Evaluate(Clean(), acks).Acknowledgements);
        Assert.Single(Evaluate(Clean(), acks, backup: Backup(BackupJobResultKind.Running)).Acknowledgements);
        Assert.Single(Evaluate(Clean(), acks, backup: Backup(BackupJobResultKind.Unknown)).Acknowledgements);
        Assert.Empty(Evaluate(Clean(), acks, backup: Backup(BackupJobResultKind.Success)).Acknowledgements);
    }

    // --- Storage ---

    [Fact]
    public void Store_RoundTripsAndPutsDamagedFileAside()
    {
        string path = Path.Combine(_tempDir, "data", FindingsStateStore.FileName);
        var store = new FindingsStateStore(path);
        Assert.Empty(store.Load().Acknowledgements);

        var status = WithOutdated("One.App", "Two.App");
        store.Save(new FindingsState { Acknowledgements = Accept(Evaluate(status)) });
        Assert.Single(Evaluate(status, store.Load().Acknowledgements).Accepted);
        Assert.False(File.Exists(path + ".tmp"));

        string valid = File.ReadAllText(path);
        File.WriteAllText(path, valid.Replace("Two.App", "Any.App"));   // edited by hand: fingerprint does not match
        Assert.Empty(Evaluate(status, store.Load().Acknowledgements).Accepted);

        foreach (string bad in new[] { "", "{nic", "null", """{"schema":2,"acknowledgements":[]}""", """{"schema":1,"acknowledgements":[null]}""", """{"schema":1,"acknowledgements":null}""" })
        {
            File.WriteAllText(path, bad);
            Assert.Empty(store.Load().Acknowledgements);
            Assert.False(File.Exists(path));
            Assert.Equal(bad, File.ReadAllText(store.DamagedFilePath));
        }
    }

    [Fact]
    public void Store_LockedFileIsNeitherDamagedNorFatal()
    {
        string path = Path.Combine(_tempDir, FindingsStateStore.FileName);
        var store = new FindingsStateStore(path);
        store.Save(new FindingsState { Acknowledgements = Accept(Evaluate(WithCrashes(2))) });

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(store.Load().Acknowledgements);
            store.Save(new FindingsState());
        }

        Assert.Single(store.Load().Acknowledgements);
    }

    // --- Page ---

    [Fact]
    public async Task Page_AcceptsRevokesAndSurvivesRestart()
    {
        string path = Path.Combine(_tempDir, FindingsStateStore.FileName);
        MainViewModel Create(params WingetPackage[] packages) => new(
            new NavigationRedesignTests.StubWingetService { Packages = packages },
            new NavigationRedesignTests.InMemorySettingsService { Stored = new AppSettings { BackupMode = "off" } },
            _ => { },
            new AuditLogService(Path.Combine(_tempDir, "audit.jsonl")),
            new SecurityStatusService(isAdminProvider: () => false),
            applyAppearanceAction: (_, _) => { },
            utcNowProvider: () => Now,
            findingsStateStore: new FindingsStateStore(path));
        var one = new WingetPackage("One", "One.App", "1.0", "2.0", "winget");
        var two = new WingetPackage("Two", "Two.App", "1.0", "2.0", "winget");

        var vm = Create(one);
        await vm.RefreshAsync();
        vm.Findings.AcknowledgeQuarterCommand.Execute(Assert.Single(vm.Findings.Findings));
        Assert.False(vm.Findings.HasFindingsBadge);
        Assert.Equal("Přijaté (1)", vm.Findings.AcceptedHeaderText);
        Assert.StartsWith("Přijato do ", Assert.Single(vm.Findings.Accepted).UntilText);

        var restarted = Create(one);
        Assert.Empty(restarted.Findings.Accepted);   // winget has not answered yet
        await restarted.RefreshAsync();
        Assert.Single(restarted.Findings.Accepted);
        restarted.Findings.RevokeAcknowledgementCommand.Execute(restarted.Findings.Accepted[0]);
        Assert.True(restarted.Findings.HasFindingsBadge);
        Assert.Empty(new FindingsStateStore(path).Load().Acknowledgements);

        restarted.Findings.AcknowledgeMonthCommand.Execute(restarted.Findings.Findings[0]);
        var worse = Create(one, two);
        await worse.RefreshAsync();
        Assert.True(worse.Findings.HasFindingsBadge);
        Assert.False(worse.Findings.HasAccepted);
    }
}
