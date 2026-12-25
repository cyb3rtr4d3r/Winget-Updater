using System.IO;
using System.Text;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Xunit;

namespace WingetUpdater.Tests;

public class AuditLogServiceTests : IDisposable
{
    private readonly string _tempDir;

    public AuditLogServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterAuditTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void DefaultPath_UsesPortableAuditLogJsonlNextToExecutable()
    {
        var service = new AuditLogService();

        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "audit-log.jsonl"),
            service.LogFilePath);
    }

    [Fact]
    public void AppendAndReadEntries_WritesCompactCamelCaseJsonlWithoutBomAndReadsNewestFirst()
    {
        string logPath = Path.Combine(_tempDir, "audit-log.jsonl");
        string fallbackPath = Path.Combine(_tempDir, "fallback", "audit-log.jsonl");
        var service = new AuditLogService(logPath, fallbackPath);

        var first = new AuditLogEntry
        {
            Timestamp = "2026-12-13T18:10:00Z",
            Variant = "wpf",
            Action = "upgrade",
            PackageId = "7zip.7zip",
            PackageName = "7-Zip",
            FromVersion = "25.01",
            ToVersion = "26.06",
            Source = "winget",
            Status = "succeeded",
            ExitCode = 0,
            DurationMs = 1520,
            ErrorMessage = null
        };

        var second = new AuditLogEntry
        {
            Timestamp = "2026-12-13T18:12:30Z",
            Variant = "wpf",
            Action = "pin",
            PackageId = "Git.Git",
            PackageName = "Git",
            FromVersion = "2.48.0",
            ToVersion = "2.49.0",
            Source = "winget",
            Status = "failed",
            ExitCode = 1,
            DurationMs = 430,
            ErrorMessage = "Access denied"
        };

        service.Append(first);
        service.Append(second);

        byte[] rawBytes = File.ReadAllBytes(logPath);
        Assert.False(
            rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
            "audit-log.jsonl must be UTF-8 without BOM.");

        string[] lines = File.ReadAllLines(logPath, new UTF8Encoding(false));
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"timestamp\":\"2026-12-13T18:10:00Z\"", lines[0]);
        Assert.Contains("\"variant\":\"wpf\"", lines[0]);
        Assert.Contains("\"action\":\"upgrade\"", lines[0]);
        Assert.Contains("\"packageId\":\"7zip.7zip\"", lines[0]);
        Assert.Contains("\"packageName\":\"7-Zip\"", lines[0]);
        Assert.Contains("\"fromVersion\":\"25.01\"", lines[0]);
        Assert.Contains("\"toVersion\":\"26.06\"", lines[0]);
        Assert.Contains("\"source\":\"winget\"", lines[0]);
        Assert.Contains("\"status\":\"succeeded\"", lines[0]);
        Assert.Contains("\"exitCode\":0", lines[0]);
        Assert.Contains("\"durationMs\":1520", lines[0]);
        Assert.Contains("\"errorMessage\":null", lines[0]);

        var entries = service.ReadEntries();
        Assert.Equal(2, entries.Count);
        Assert.Equal(second, entries[0]);
        Assert.Equal(first, entries[1]);
    }

    [Fact]
    public void ReadEntries_SkipsCorruptedAndBlankLinesGracefully()
    {
        string logPath = Path.Combine(_tempDir, "audit-log.jsonl");
        string content = string.Join('\n',
        [
            "{\"timestamp\":\"2026-12-13T10:00:00Z\",\"variant\":\"wpf\",\"action\":\"upgrade\",\"packageId\":\"A.App\",\"packageName\":\"App A\",\"fromVersion\":\"1.0\",\"toVersion\":\"2.0\",\"source\":\"winget\",\"status\":\"succeeded\",\"exitCode\":0,\"durationMs\":100,\"errorMessage\":null}",
            "",
            "   ",
            "{ corrupted json line !!!",
            "not even json",
            "{\"timestamp\":\"2026-12-13T11:00:00Z\",\"variant\":\"tauri\",\"action\":\"unpin\",\"packageId\":\"B.App\",\"packageName\":\"App B\",\"fromVersion\":\"3.0\",\"toVersion\":\"3.1\",\"source\":\"winget\",\"status\":\"cancelled\",\"exitCode\":-1,\"durationMs\":50,\"errorMessage\":\"Cancelled\"}"
        ]) + "\n";

        File.WriteAllText(logPath, content, new UTF8Encoding(false));

        var service = new AuditLogService(logPath, Path.Combine(_tempDir, "fallback.jsonl"));
        var entries = service.ReadEntries();

        Assert.Equal(2, entries.Count);
        Assert.Equal("B.App", entries[0].PackageId);
        Assert.Equal("tauri", entries[0].Variant);
        Assert.Equal("A.App", entries[1].PackageId);
        Assert.Equal("wpf", entries[1].Variant);
    }

    [Fact]
    public void Append_WhenSizeReachesThreshold_RotatesToDot1AndOverwritesPreviousBackup()
    {
        string logPath = Path.Combine(_tempDir, "audit-log.jsonl");
        string rotatedPath = Path.Combine(_tempDir, "audit-log.1.jsonl");
        // Small threshold (~150 bytes) so every single entry pushes the file over the limit before the next write.
        var service = new AuditLogService(logPath, Path.Combine(_tempDir, "fallback.jsonl"), maxFileSizeBytes: 150);

        service.Append(new AuditLogEntry { PackageId = "First.Pkg", PackageName = "First Package" });
        Assert.True(File.Exists(logPath));
        Assert.False(File.Exists(rotatedPath));

        service.Append(new AuditLogEntry { PackageId = "Second.Pkg", PackageName = "Second Package" });
        Assert.True(File.Exists(rotatedPath));
        Assert.Contains("First.Pkg", File.ReadAllText(rotatedPath));
        Assert.Single(service.ReadEntries());
        Assert.Equal("Second.Pkg", service.ReadEntries()[0].PackageId);

        // Third append rotates again and overwrites existing audit-log.1.jsonl.
        service.Append(new AuditLogEntry { PackageId = "Third.Pkg", PackageName = "Third Package" });
        Assert.Contains("Second.Pkg", File.ReadAllText(rotatedPath));
        Assert.DoesNotContain("First.Pkg", File.ReadAllText(rotatedPath));
        Assert.Single(service.ReadEntries());
        Assert.Equal("Third.Pkg", service.ReadEntries()[0].PackageId);
    }

    [Fact]
    public void Append_WhenPrimaryPathCannotBeWritten_FallsBackToFallbackPath()
    {
        // Create a regular file where the primary parent directory would need to be created.
        string blockerFile = Path.Combine(_tempDir, "readonly-blocker");
        File.WriteAllText(blockerFile, "blocker");

        string unwritablePrimary = Path.Combine(blockerFile, "audit-log.jsonl");
        string fallbackPath = Path.Combine(_tempDir, "fallback", "audit-log.jsonl");
        var service = new AuditLogService(unwritablePrimary, fallbackPath);

        var entry = new AuditLogEntry
        {
            PackageId = "Fallback.Pkg",
            PackageName = "Fallback Package",
            Status = "succeeded"
        };

        service.Append(entry);

        Assert.True(File.Exists(fallbackPath));
        Assert.Equal(fallbackPath, service.ActiveLogFilePath);

        var entries = service.ReadEntries();
        Assert.Single(entries);
        Assert.Equal("Fallback.Pkg", entries[0].PackageId);
    }

    [Fact]
    public async Task MainViewModel_RecordsUpgradePinUnpinAndFiltersHistory()
    {
        string logPath = Path.Combine(_tempDir, "vm-audit.jsonl");
        var auditService = new AuditLogService(logPath, Path.Combine(_tempDir, "vm-fallback.jsonl"));
        var winget = new SimpleFakeWingetService();
        var vm = new MainViewModel(winget, new SimpleInMemorySettingsService(), _ => { }, auditService);

        await vm.RefreshAsync();

        var alpha = vm.Packages.First(p => p.Id == "Alpha.Tool");
        var beta = vm.Packages.First(p => p.Id == "Beta.Reader");

        await vm.UpgradeSelectedCommand.ExecuteAsync(null);
        await vm.TogglePinCommand.ExecuteAsync(alpha);
        await vm.TogglePinCommand.ExecuteAsync(alpha);

        vm.NavigateTo(AppPage.History);
        vm.History.Refresh();

        Assert.True(vm.ShowHistory);
        Assert.Equal(4, vm.History.TotalCount);
        Assert.False(vm.History.IsEmpty);

        // Newest-first: unpin, pin, upgrade (Beta failed), upgrade (Alpha succeeded)
        Assert.Equal("unpin", vm.History.Entries[0].Action);
        Assert.Equal("pin", vm.History.Entries[1].Action);

        vm.History.StatusFilter = "failed";
        var failedItems = vm.History.FilteredView.Cast<AuditLogItemViewModel>().ToList();
        Assert.Single(failedItems);
        Assert.Equal(beta.Id, failedItems[0].PackageId);
        Assert.Equal("failed", failedItems[0].Status);

        vm.History.StatusFilter = "all";
        vm.History.SearchText = "Alpha.Tool";
        var alphaItems = vm.History.FilteredView.Cast<AuditLogItemViewModel>().ToList();
        Assert.Equal(3, alphaItems.Count);

        vm.NavigateTo(AppPage.Home);
        Assert.False(vm.ShowHistory);
    }

    private sealed class SimpleFakeWingetService : IWingetService
    {
        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(
            bool includeUnknown,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WingetPackage> items =
            [
                new("Alpha Tool", "Alpha.Tool", "1.0", "2.0", "winget"),
                new("Beta Reader", "Beta.Reader", "3.0", "4.0", "winget")
            ];
            return Task.FromResult(items);
        }

        public Task<PackageUpgradeResult> UpgradePackageAsync(
            WingetPackage package,
            UpgradeOptions options,
            Action<string> onLog,
            CancellationToken cancellationToken = default)
        {
            var result = package.Id == "Beta.Reader"
                ? new PackageUpgradeResult(Success: false, ExitCode: 2, ErrorMessage: "Install failed")
                : new PackageUpgradeResult(Success: true, ExitCode: 0);
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WingetPin>>([]);

        public Task<PackageUpgradeResult> PinPackageAsync(
            WingetPackage package,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(Success: true, ExitCode: 0));

        public Task<PackageUpgradeResult> UnpinPackageAsync(
            WingetPackage package,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageUpgradeResult(Success: true, ExitCode: 0));
    }

    private sealed class SimpleInMemorySettingsService : ISettingsService
    {
        public string SettingsFilePath => "memory://settings.json";
        public AppSettings Load() => new();
        public void Save(AppSettings settings) { }
    }
}
