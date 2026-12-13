using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Xunit;

namespace WingetUpdater.Tests;

public class MainViewModelTests
{
    private sealed class FakeWingetService : IWingetService
    {
        public IReadOnlyList<WingetPackage> PackagesToReturn { get; set; } = [];
        public Func<WingetPackage, UpgradeOptions, PackageUpgradeResult>? UpgradeHandler { get; set; }
        public List<string> UpgradedIds { get; } = [];
        public List<string> PinnedIds { get; } = [];
        public List<string> UnpinnedIds { get; } = [];

        public Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(
            bool includeUnknown,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(PackagesToReturn);
        }

        public Task<PackageUpgradeResult> UpgradePackageAsync(
            WingetPackage package,
            UpgradeOptions options,
            Action<string> onLog,
            CancellationToken cancellationToken = default)
        {
            UpgradedIds.Add(package.Id);
            var result = UpgradeHandler?.Invoke(package, options)
                ?? new PackageUpgradeResult(Success: true, ExitCode: 0);
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<WingetPin>>([]);
        }

        public Task<PackageUpgradeResult> PinPackageAsync(
            WingetPackage package,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
        {
            PinnedIds.Add(package.Id);
            return Task.FromResult(new PackageUpgradeResult(Success: true, ExitCode: 0));
        }

        public Task<PackageUpgradeResult> UnpinPackageAsync(
            WingetPackage package,
            Action<string>? onLog = null,
            CancellationToken cancellationToken = default)
        {
            UnpinnedIds.Add(package.Id);
            return Task.FromResult(new PackageUpgradeResult(Success: true, ExitCode: 0));
        }
    }

    private sealed class InMemorySettingsService : ISettingsService
    {
        public AppSettings Stored { get; set; } = new();
        public int SaveCount { get; private set; }
        public string SettingsFilePath => "memory://settings.json";

        public AppSettings Load() => Stored;

        public void Save(AppSettings settings)
        {
            Stored = settings;
            SaveCount++;
        }
    }

    private static IReadOnlyList<WingetPackage> SamplePackages() =>
    [
        new("Zeta App", "Zeta.App", "1.0", "2.0", "winget"),
        new("Alpha Tool", "Alpha.Tool", "3.1", "3.2", "msstore"),
        new("Beta Reader", "Beta.Reader", "0.9", "1.0", "winget")
    ];

    [Fact]
    public async Task RefreshAsync_LoadsPackagesAndAppliesDefaultNameSort()
    {
        var winget = new FakeWingetService { PackagesToReturn = SamplePackages() };
        var settings = new InMemorySettingsService();
        var vm = new MainViewModel(winget, settings, _ => { });

        await vm.RefreshAsync();

        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(3, vm.SelectedCount);
        Assert.Equal("Aktualizovat vše (3)", vm.UpgradeButtonText);

        var ordered = vm.FilteredPackagesView.Cast<PackageItemViewModel>().Select(p => p.Name).ToList();
        Assert.Equal(["Alpha Tool", "Beta Reader", "Zeta App"], ordered);
    }

    [Fact]
    public async Task SearchText_FiltersByNameIdAndSource()
    {
        var winget = new FakeWingetService { PackagesToReturn = SamplePackages() };
        var vm = new MainViewModel(winget, new InMemorySettingsService(), _ => { });
        await vm.RefreshAsync();

        vm.SearchText = "msstore";
        var bySource = vm.FilteredPackagesView.Cast<PackageItemViewModel>().ToList();
        Assert.Single(bySource);
        Assert.Equal("Alpha.Tool", bySource[0].Id);

        vm.SearchText = "Beta.Reader";
        var byId = vm.FilteredPackagesView.Cast<PackageItemViewModel>().ToList();
        Assert.Single(byId);
        Assert.Equal("Beta Reader", byId[0].Name);
    }

    [Fact]
    public async Task SortByCommand_TogglesDirectionAndPersistsSettings()
    {
        var winget = new FakeWingetService { PackagesToReturn = SamplePackages() };
        var settings = new InMemorySettingsService();
        var vm = new MainViewModel(winget, settings, _ => { });
        await vm.RefreshAsync();

        vm.SortByCommand.Execute("Name");
        Assert.True(vm.SortDescending);
        Assert.Equal(" ▼", vm.NameSortIndicator);
        Assert.True(settings.Stored.SortDescending);

        var descending = vm.FilteredPackagesView.Cast<PackageItemViewModel>().Select(p => p.Name).ToList();
        Assert.Equal(["Zeta App", "Beta Reader", "Alpha Tool"], descending);
    }

    [Fact]
    public async Task UpgradeSelectedAndRetryFailed_TracksResultsAccurately()
    {
        bool failBeta = true;
        var winget = new FakeWingetService
        {
            PackagesToReturn = SamplePackages(),
            UpgradeHandler = (pkg, _) => pkg.Id == "Beta.Reader" && failBeta
                ? new PackageUpgradeResult(Success: false, ExitCode: 1, ErrorMessage: "Install error")
                : new PackageUpgradeResult(Success: true, ExitCode: 0)
        };
        var vm = new MainViewModel(winget, new InMemorySettingsService(), _ => { });
        await vm.RefreshAsync();

        await vm.UpgradeSelectedCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.SucceededCount);
        Assert.Equal(1, vm.FailedCount);
        Assert.True(vm.HasFailedPackages);
        Assert.Equal(1, vm.SelectedCount); // Succeeded items deselected, failed remains selected

        failBeta = false;
        winget.UpgradedIds.Clear();
        await vm.RetryFailedCommand.ExecuteAsync(null);

        Assert.Equal(["Beta.Reader"], winget.UpgradedIds);
        Assert.Equal(1, vm.SucceededCount);
        Assert.Equal(0, vm.FailedCount);
        Assert.False(vm.HasFailedPackages);
    }

    [Fact]
    public async Task UpgradeSingleCommand_UpgradesOnlyTargetPackage()
    {
        var winget = new FakeWingetService { PackagesToReturn = SamplePackages() };
        var vm = new MainViewModel(winget, new InMemorySettingsService(), _ => { });
        await vm.RefreshAsync();

        var target = vm.Packages.First(p => p.Id == "Alpha.Tool");
        await vm.UpgradeSingleCommand.ExecuteAsync(target);

        Assert.Equal(["Alpha.Tool"], winget.UpgradedIds);
        Assert.Equal(PackageUpgradeStatus.Succeeded, target.Status);
        Assert.False(target.IsSelected);
        Assert.Equal(2, vm.SelectedCount);
    }

    [Fact]
    public void CopyPackageIdCommand_CopiesIdToClipboard()
    {
        string? copied = null;
        var vm = new MainViewModel(new FakeWingetService(), new InMemorySettingsService(), text => copied = text);
        var item = new PackageItemViewModel(new WingetPackage("7-Zip", "7zip.7zip", "25.01", "26.06", "winget"), () => { });

        vm.CopyPackageIdCommand.Execute(item);

        Assert.Equal("7zip.7zip", copied);
        Assert.Contains("7zip.7zip", vm.StatusMessage);
    }

    [Fact]
    public void Constructor_LoadsSavedOptionsAndPersistsToggles()
    {
        var settings = new InMemorySettingsService
        {
            Stored = new AppSettings
            {
                UseSilent = false,
                AcceptPackageAgreements = false,
                IncludeUnknown = true
            }
        };

        var vm = new MainViewModel(new FakeWingetService(), settings, _ => { });

        Assert.False(vm.UseSilent);
        Assert.False(vm.AcceptPackageAgreements);
        Assert.True(vm.IncludeUnknown);
        Assert.Equal(0, settings.SaveCount);

        vm.UseSilent = true;
        Assert.True(settings.Stored.UseSilent);
        Assert.Equal(1, settings.SaveCount);
    }

    [Fact]
    public async Task PinnedPackages_AreUnselectedByDefaultSkippedBySelectAllAndFilteredByShowPinned()
    {
        var winget = new FakeWingetService
        {
            PackagesToReturn =
            [
                new("Alpha Tool", "Alpha.Tool", "1.0", "2.0", "winget", IsPinned: false),
                new("Pinned App", "Pinned.App", "3.0", "4.0", "winget", IsPinned: true, PinType: "Pinning")
            ]
        };
        var settings = new InMemorySettingsService();
        var vm = new MainViewModel(winget, settings, _ => { });

        await vm.RefreshAsync();

        Assert.Equal(1, vm.PinnedCount);
        Assert.Equal(1, vm.SelectedCount);
        Assert.Equal("Zobrazit připnuté (1)", vm.ShowPinnedLabel);

        vm.DeselectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedCount);

        vm.SelectAllCommand.Execute(null);
        Assert.Equal(1, vm.SelectedCount);
        Assert.False(vm.Packages.First(p => p.Id == "Pinned.App").IsSelected);

        vm.ShowPinned = false;
        Assert.False(settings.Stored.ShowPinned);
        var visible = vm.FilteredPackagesView.Cast<PackageItemViewModel>().ToList();
        Assert.Single(visible);
        Assert.Equal("Alpha.Tool", visible[0].Id);
    }

    [Fact]
    public async Task TogglePinCommand_PinsAndUnpinsPackage()
    {
        var winget = new FakeWingetService { PackagesToReturn = SamplePackages() };
        var vm = new MainViewModel(winget, new InMemorySettingsService(), _ => { });
        await vm.RefreshAsync();

        var item = vm.Packages.First(p => p.Id == "Alpha.Tool");
        Assert.False(item.IsPinned);
        Assert.True(item.IsSelected);

        await vm.TogglePinCommand.ExecuteAsync(item);
        Assert.Equal(["Alpha.Tool"], winget.PinnedIds);
        Assert.True(item.IsPinned);
        Assert.False(item.IsSelected);
        Assert.Equal(1, vm.PinnedCount);

        await vm.TogglePinCommand.ExecuteAsync(item);
        Assert.Equal(["Alpha.Tool"], winget.UnpinnedIds);
        Assert.False(item.IsPinned);
        Assert.True(item.IsSelected);
        Assert.Equal(0, vm.PinnedCount);
    }
}
