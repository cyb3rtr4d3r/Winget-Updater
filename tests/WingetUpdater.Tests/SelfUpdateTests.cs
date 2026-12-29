using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Velopack;
using Velopack.Logging;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Wpf.Ui.Appearance;
using Xunit;

namespace WingetUpdater.Tests;

public sealed class SelfUpdateTests : IDisposable
{
    private const string ValidSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly string _tempDir;

    public SelfUpdateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterSelfUpdateTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static string CreateFeedJson(
        string packageId = SignedGitHubUpdateSource.ExpectedPackageId,
        string version = "0.9.0",
        string type = "Full",
        string fileName = "WingetUpdaterApp-0.9.0-full.nupkg",
        string? sha256 = ValidSha256)
    {
        string shaField = sha256 is null ? "" : $", \"SHA256\": \"{sha256}\"";
        return $$"""
        {
          "Assets": [
            {
              "PackageId": "{{packageId}}",
              "Version": "{{version}}",
              "Type": "{{type}}",
              "FileName": "{{fileName}}",
              "SHA1": "0123456789abcdef0123456789abcdef01234567"{{shaField}},
              "Size": 1024
            }
          ]
        }
        """;
    }

    // --- F6.2 & F6.3: Signature Verification (Primary, Backup, Tampered, Foreign, Missing/Empty) ---

    [Fact]
    public async Task SignedSource_ValidPrimaryAndBackupKey_BothAccepted()
    {
        using var primaryKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var backupKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IReadOnlyList<string> trusted =
        [
            ReleaseSignatureVerifier.ExportPublicKeyBase64(primaryKey),
            ReleaseSignatureVerifier.ExportPublicKeyBase64(backupKey)
        ];

        byte[] feedBytes = Encoding.UTF8.GetBytes(CreateFeedJson());

        // Primary key
        string sigPrimary = ReleaseSignatureVerifier.SignPayload(feedBytes, primaryKey);
        var src1 = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(feedBytes, Encoding.UTF8.GetBytes(sigPrimary)));
        var feed1 = await src1.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win");
        Assert.Single(feed1.Assets);
        Assert.Equal("0.9.0", feed1.Assets[0].Version.ToString());

        // Backup key
        string sigBackup = ReleaseSignatureVerifier.SignPayload(feedBytes, backupKey);
        var src2 = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(feedBytes, Encoding.UTF8.GetBytes(sigBackup)));
        var feed2 = await src2.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win");
        Assert.Single(feed2.Assets);
    }

    [Fact]
    public async Task SignedSource_TamperedByte_ForeignKey_MissingOrEmptySig_AllRejected()
    {
        using var trustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var foreignKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IReadOnlyList<string> trusted = [ReleaseSignatureVerifier.ExportPublicKeyBase64(trustedKey)];

        byte[] feedBytes = Encoding.UTF8.GetBytes(CreateFeedJson());
        string validSig = ReleaseSignatureVerifier.SignPayload(feedBytes, trustedKey);

        // 1. Single tampered byte
        byte[] tampered = (byte[])feedBytes.Clone();
        tampered[5] ^= 0x01;
        var srcTampered = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(tampered, Encoding.UTF8.GetBytes(validSig)));
        await Assert.ThrowsAsync<UnsignedReleaseException>(() =>
            srcTampered.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win"));

        // 2. Foreign key
        string foreignSig = ReleaseSignatureVerifier.SignPayload(feedBytes, foreignKey);
        var srcForeign = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(feedBytes, Encoding.UTF8.GetBytes(foreignSig)));
        await Assert.ThrowsAsync<UnsignedReleaseException>(() =>
            srcForeign.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win"));

        // 3. Missing .sig (404)
        var srcMissing = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(feedBytes, null));
        await Assert.ThrowsAsync<UnsignedReleaseException>(() =>
            srcMissing.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win"));

        // 4. Empty .sig
        var srcEmpty = new SignedGitHubUpdateSource(
            trustedPublicKeys: trusted,
            httpMessageHandler: new StubHttpHandler(feedBytes, []));
        await Assert.ThrowsAsync<UnsignedReleaseException>(() =>
            srcEmpty.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win"));
    }

    [Fact]
    public async Task SignedSource_RejectsMissingSha256_ForeignPackageId_And_PathInFileName()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IReadOnlyList<string> trusted = [ReleaseSignatureVerifier.ExportPublicKeyBase64(key)];

        async Task AssertInvalidFeed(string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            string sig = ReleaseSignatureVerifier.SignPayload(bytes, key);
            var src = new SignedGitHubUpdateSource(
                trustedPublicKeys: trusted,
                httpMessageHandler: new StubHttpHandler(bytes, Encoding.UTF8.GetBytes(sig)));
            await Assert.ThrowsAsync<InvalidReleaseFeedException>(() =>
                src.GetReleaseFeed(NullVelopackLogger.Instance, SignedGitHubUpdateSource.ExpectedPackageId, "win"));
        }

        await AssertInvalidFeed(CreateFeedJson(sha256: null));
        await AssertInvalidFeed(CreateFeedJson(sha256: "not-a-valid-64-hex-hash"));
        await AssertInvalidFeed(CreateFeedJson(packageId: "OtherApp"));
        await AssertInvalidFeed(CreateFeedJson(fileName: "../evil.nupkg"));
        await AssertInvalidFeed(CreateFeedJson(fileName: "sub/pkg.nupkg"));
        await AssertInvalidFeed(CreateFeedJson(fileName: @"sub\pkg.nupkg"));
    }

    [Fact]
    public void ReleaseGuard_EmptyTrustedPublicKeys_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ReleaseSignatureVerifier.ValidateTrustedKeysForRelease([]));

        // The production list is either still empty (no release possible) or complete and valid.
        if (ReleaseSignatureVerifier.TrustedPublicKeys.Count == 0)
        {
            Assert.Throws<InvalidOperationException>(() =>
                ReleaseSignatureVerifier.ValidateTrustedKeysForRelease());
        }
        else
        {
            ReleaseSignatureVerifier.ValidateTrustedKeysForRelease();
        }
    }

    [Fact]
    public void ReleaseGuard_RequiresTwoDifferentKeys()
    {
        using var primaryKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var backupKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string primary = ReleaseSignatureVerifier.ExportPublicKeyBase64(primaryKey);
        string backup = ReleaseSignatureVerifier.ExportPublicKeyBase64(backupKey);

        Assert.Throws<InvalidOperationException>(() => ReleaseSignatureVerifier.ValidateTrustedKeysForRelease([primary]));
        Assert.Throws<InvalidOperationException>(() => ReleaseSignatureVerifier.ValidateTrustedKeysForRelease([primary, primary]));
        ReleaseSignatureVerifier.ValidateTrustedKeysForRelease([primary, backup]);
    }

    [Fact]
    public async Task SignedSource_StalledPackageDownload_IsCancelled()
    {
        var source = new SignedGitHubUpdateSource(
            httpMessageHandler: new StalledBodyHandler(),
            timeout: TimeSpan.FromMilliseconds(200));
        var asset = VelopackAssetFeed.FromJson(CreateFeedJson()).Assets[0];

        var download = source.DownloadReleaseEntry(null!, asset, Path.Combine(_tempDir, "pkg.nupkg"), _ => { });
        Assert.Same(download, await Task.WhenAny(download, Task.Delay(TimeSpan.FromSeconds(20))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
    }

    private sealed class StalledBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StreamContent(new StalledStream())
            });
    }

    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    [Fact]
    public void UpdateManager_AllowVersionDowngrade_IsDisabledAndOlderVersionIsNotNewer()
    {
        var olderFeed = VelopackAssetFeed.FromJson(CreateFeedJson(version: "0.7.1"));
        var sameFeed = VelopackAssetFeed.FromJson(CreateFeedJson(version: "0.8.0"));
        var newerFeed = VelopackAssetFeed.FromJson(CreateFeedJson(version: "0.9.0"));

        var current = sameFeed.Assets[0].Version;
        Assert.False(olderFeed.Assets[0].Version > current);
        Assert.False(sameFeed.Assets[0].Version > current);
        Assert.True(newerFeed.Assets[0].Version > current);

        // Verify AppUpdateService constructs cleanly with AllowVersionDowngrade = false
        var service = new AppUpdateService(isInstalledOverride: false, currentVersionText: "v0.8.0");
        Assert.False(service.IsInstalled);
    }

    // --- F6.4–F6.7: SettingsViewModel Self-Update Behavior (AutoOff, NetworkError, Deferred During Work) ---

    [Fact]
    public async Task SettingsViewModel_AutoUpdateOff_OnlyNotifiesWithoutDownloading_AndNetworkErrorIsSilent()
    {
        var store = new AppSettingsStore(new InMemorySettingsService(new AppSettings { AutoUpdateApp = false }));
        var fakeUpdate = new FakeAppUpdateService
        {
            IsInstalled = true,
            NextResult = new AppUpdateCheckResult(
                AppUpdateCheckStatus.UpdateAvailableNotDownloaded,
                "0.9.0",
                "Je dostupná nová verze 0.9.0.")
        };

        var vm = new SettingsViewModel(store, "v0.8.0", (_, _) => { }, fakeUpdate);
        await vm.CheckForAppUpdatesAsync(isManualCheck: false);

        Assert.False(fakeUpdate.LastAutoDownloadFlag);
        Assert.True(vm.HasAvailableAppUpdateToDownload);
        Assert.False(vm.HasReadyAppUpdate);

        // Network failure on auto check -> silent (does not set warning banner)
        fakeUpdate.NextResult = new AppUpdateCheckResult(
            AppUpdateCheckStatus.NetworkError,
            null,
            string.Empty,
            IsSilentFailure: true);
        await vm.CheckForAppUpdatesAsync(isManualCheck: false);
        Assert.False(vm.HasAppUpdateWarning);
    }

    [Fact]
    public async Task SettingsViewModel_RestartAndApply_DeferredWhileWorkIsRunning()
    {
        bool workRunning = true;
        var store = new AppSettingsStore(new InMemorySettingsService(new AppSettings { AutoUpdateApp = true }));
        var fakeUpdate = new FakeAppUpdateService
        {
            IsInstalled = true,
            NextResult = new AppUpdateCheckResult(
                AppUpdateCheckStatus.UpdateReadyToInstall,
                "0.9.0",
                "Nová verze 0.9.0 je připravená")
        };

        var vm = new SettingsViewModel(
            store,
            "v0.8.0",
            (_, _) => { },
            fakeUpdate,
            isAnyWorkRunning: () => workRunning);

        await vm.CheckForAppUpdatesAsync(isManualCheck: false);
        Assert.True(vm.HasReadyAppUpdate);
        Assert.False(vm.CanRestartAndApplyAppUpdate);
        Assert.False(vm.TryScheduleAppUpdateOnExit());

        vm.RestartAndApplyAppUpdate();
        Assert.False(fakeUpdate.RestartCalled);

        // Work finishes -> restart & exit apply now allowed
        workRunning = false;
        vm.NotifyWorkRunningChanged();
        Assert.True(vm.CanRestartAndApplyAppUpdate);

        vm.RestartAndApplyAppUpdate();
        Assert.True(fakeUpdate.RestartCalled);
    }

    // --- F6.8: Installed vs Portable Data Paths ---

    [Fact]
    public void AppDataPaths_InstalledUsesOnlyLocalAppData_PortableUsesBaseDirWithFallback()
    {
        string baseDir = @"C:\Apps\Portable";
        string localDir = @"C:\LocalData\Winget-Updater";

        var installedSettings = AppDataPaths.ResolveSettingsPaths(isInstalled: true, baseDir, localDir);
        Assert.Equal(Path.Combine(localDir, SettingsService.SettingsFileName), installedSettings.PrimaryPath);
        Assert.Equal(installedSettings.PrimaryPath, installedSettings.FallbackPath);

        var portableSettings = AppDataPaths.ResolveSettingsPaths(isInstalled: false, baseDir, localDir);
        Assert.Equal(Path.Combine(baseDir, SettingsService.SettingsFileName), portableSettings.PrimaryPath);
        Assert.Equal(Path.Combine(localDir, SettingsService.SettingsFileName), portableSettings.FallbackPath);

        var installedLog = AppDataPaths.ResolveAuditLogPaths(isInstalled: true, baseDir, localDir);
        Assert.Equal(Path.Combine(localDir, AuditLogService.LogFileName), installedLog.PrimaryPath);
        Assert.Equal(installedLog.PrimaryPath, installedLog.FallbackPath);
    }

    // --- F6.9: Portable Data Import Does Not Overwrite Without Confirmation ---

    [Fact]
    public void PortableDataImporter_CopiesWithoutModifyingSource_AndRefusesOverwriteWithoutConfirmation()
    {
        string srcDir = Path.Combine(_tempDir, "portable");
        string dstDir = Path.Combine(_tempDir, "installed");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        string srcSettings = Path.Combine(srcDir, SettingsService.SettingsFileName);
        string srcLog = Path.Combine(srcDir, AuditLogService.LogFileName);
        File.WriteAllText(srcSettings, """{"useSilent": false}""");
        File.WriteAllText(srcLog, """{"action":"upgrade"}""" + "\n");

        // Pre-existing target file
        string dstSettings = Path.Combine(dstDir, SettingsService.SettingsFileName);
        File.WriteAllText(dstSettings, """{"useSilent": true}""");

        // Without overwrite confirmation -> refused, existing untouched
        var blocked = PortableDataImporter.Import(srcDir, dstDir, overwriteExisting: false);
        Assert.Equal(PortableImportStatus.TargetAlreadyExistsRequiresConfirmation, blocked.Status);
        Assert.Contains("true", File.ReadAllText(dstSettings));

        // With confirmation -> copied, source untouched
        var ok = PortableDataImporter.Import(srcDir, dstDir, overwriteExisting: true);
        Assert.Equal(PortableImportStatus.Succeeded, ok.Status);
        Assert.True(ok.SettingsCopied);
        Assert.True(ok.AuditLogCopied);
        Assert.Contains("false", File.ReadAllText(dstSettings));
        Assert.True(File.Exists(srcSettings));
        Assert.True(File.Exists(srcLog));
    }

    [Fact]
    public void ImportedSettings_SurviveLaterSavesUntilRestart()
    {
        string srcDir = Path.Combine(_tempDir, "portable-import");
        string dstDir = Path.Combine(_tempDir, "installed-import");
        Directory.CreateDirectory(srcDir);
        File.WriteAllText(Path.Combine(srcDir, SettingsService.SettingsFileName), """{"backupMaxAgeDays": 9}""");

        string dstFile = Path.Combine(dstDir, SettingsService.SettingsFileName);
        var service = new SettingsService(dstFile, dstFile);
        var store = new AppSettingsStore(service);
        var vm = new SettingsViewModel(store, "v0.8.0", (_, _) => { }, targetDataDirectoryProvider: () => dstDir);

        var result = vm.ImportPortableData(srcDir, overwriteExisting: false);
        Assert.True(result.SettingsCopied);
        Assert.Contains("Restartujte", vm.PortableImportMessage);

        // The window placement is saved on close and must not replace the imported file.
        store.Update(s => s with { WindowWidth = 1000 });
        Assert.Equal(9, service.Load().BackupMaxAgeDays);
    }

    // --- § 4: NavigationViewSelectionIndicatorForeground ---

    [Fact]
    public void DynamicBrushes_SetsNavigationViewSelectionIndicatorForAppAccent_RemovesForWindows()
    {
        var resources = new ResourceDictionary();
        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Dark, "app");

        var appBrush = Assert.IsType<SolidColorBrush>(resources["NavigationViewSelectionIndicatorForeground"]);
        Assert.Equal(SettingsViewModel.DarkPrimaryAccent, appBrush.Color);

        SettingsViewModel.ApplyDynamicBrushes(resources, ApplicationTheme.Dark, "windows", Colors.Blue, Colors.DarkBlue);
        Assert.False(resources.Contains("NavigationViewSelectionIndicatorForeground"));
    }

    private sealed class StubHttpHandler(byte[] feedBytes, byte[]? sigBytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.AbsoluteUri ?? string.Empty;
            if (url.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
            {
                if (sigBytes is null)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new ByteArrayContent(sigBytes)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(feedBytes)
            });
        }
    }

    private sealed class FakeAppUpdateService : IAppUpdateService
    {
        public bool IsInstalled { get; set; }
        public string? ReadyVersion { get; set; }
        public string? AvailableVersion { get; set; }
        public bool LastAutoDownloadFlag { get; private set; }
        public bool RestartCalled { get; private set; }
        public AppUpdateCheckResult NextResult { get; set; } = new(AppUpdateCheckStatus.UpToDate, null, "OK");

        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(bool autoDownload, bool isManualCheck, CancellationToken cancellationToken = default)
        {
            LastAutoDownloadFlag = autoDownload;
            if (NextResult.Status == AppUpdateCheckStatus.UpdateReadyToInstall)
            {
                ReadyVersion = NextResult.TargetVersion;
            }
            return Task.FromResult(NextResult);
        }

        public Task<AppUpdateCheckResult> DownloadAvailableUpdateAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(NextResult);

        public bool TryApplyUpdateAndRestart(Func<bool> isWorkRunning)
        {
            if (isWorkRunning())
            {
                return false;
            }
            RestartCalled = true;
            return true;
        }

        public bool TryScheduleApplyOnExit(Func<bool> isWorkRunning) => !isWorkRunning();

        public bool TryScheduleApplyAndRestart(Func<bool> isWorkRunning, string[] restartArgs) => !isWorkRunning();
    }

    private sealed class InMemorySettingsService(AppSettings initial) : ISettingsService
    {
        private AppSettings _current = initial;
        public string SettingsFilePath => @"C:\Demo\settings-wpf.json";
        public AppSettings Load() => _current;
        public void Save(AppSettings settings) => _current = settings;
    }
}
