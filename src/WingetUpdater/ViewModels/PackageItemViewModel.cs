using CommunityToolkit.Mvvm.ComponentModel;
using WingetUpdater.Models;

namespace WingetUpdater.ViewModels;

public sealed partial class PackageItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public PackageItemViewModel(WingetPackage package, Action onSelectionChanged)
    {
        Package = package;
        _onSelectionChanged = onSelectionChanged;
        _isPinned = package.IsPinned;
        _pinType = package.PinType;
        _isSelected = !package.IsPinned;
    }

    public WingetPackage Package { get; }

    public WingetPackage CurrentPackage => Package with { IsPinned = IsPinned, PinType = PinType };

    public string Name => Package.Name;
    public string Id => Package.Id;
    public string CurrentVersion => Package.CurrentVersion;
    public string AvailableVersion => Package.AvailableVersion;
    public string Source => string.IsNullOrWhiteSpace(Package.Source) ? "winget" : Package.Source;

    [ObservableProperty]
    private bool _isSelected = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinActionText))]
    [NotifyPropertyChangedFor(nameof(PinToolTip))]
    [NotifyPropertyChangedFor(nameof(RowOpacity))]
    private bool _isPinned;

    [ObservableProperty]
    private string? _pinType;

    public string PinActionText => IsPinned
        ? "Odepnout balíček"
        : "Připnout (ignorovat aktualizace)";

    public string PinToolTip => IsPinned
        ? "Odebrat připnutí (winget pin remove)"
        : "Připnout balíček – vynechat při hromadných aktualizacích (winget pin add)";

    public double RowOpacity => IsPinned ? 0.68 : 1.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(HasErrorDetail))]
    private PackageUpgradeStatus _status = PackageUpgradeStatus.Pending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorDetail))]
    private string _statusDetail = string.Empty;

    public bool IsRunning => Status == PackageUpgradeStatus.Running;

    public bool HasErrorDetail => !string.IsNullOrWhiteSpace(StatusDetail);

    public string StatusText => Status switch
    {
        PackageUpgradeStatus.Pending => "Připraveno",
        PackageUpgradeStatus.Queued => "Ve frontě",
        PackageUpgradeStatus.Running => "Aktualizuje se…",
        PackageUpgradeStatus.Succeeded => "Hotovo",
        PackageUpgradeStatus.Failed => "Chyba",
        PackageUpgradeStatus.Skipped => "Přeskočeno",
        PackageUpgradeStatus.Cancelled => "Zrušeno",
        _ => string.Empty
    };

    partial void OnIsSelectedChanged(bool value)
    {
        _onSelectionChanged();
    }
}
