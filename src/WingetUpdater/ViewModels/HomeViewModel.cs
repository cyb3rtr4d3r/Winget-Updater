using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WingetUpdater.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly SecurityViewModel _security;
    private readonly HistoryViewModel _history;
    private readonly Func<string> _machineNameProvider;
    private readonly Func<string> _osCaptionProvider;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    public HomeViewModel(
        MainViewModel main,
        SecurityViewModel security,
        HistoryViewModel history,
        Func<string>? machineNameProvider = null,
        Func<string>? osCaptionProvider = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _main = main;
        _security = security;
        _history = history;
        _machineNameProvider = machineNameProvider ?? (() => Environment.MachineName);
        _osCaptionProvider = osCaptionProvider ?? ResolveLocalOsSummary;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        _main.PropertyChanged += OnMainPropertyChanged;
        _security.PropertyChanged += OnSecurityPropertyChanged;
        _history.PropertyChanged += OnHistoryPropertyChanged;
    }

    public string ComputerName =>
        _security.HasLoadedFacts && !string.Equals(_security.DeviceName, "nezjištěno", StringComparison.Ordinal)
            ? _security.DeviceName
            : _machineNameProvider();

    public string SystemSummary =>
        _security.HasLoadedFacts && !string.Equals(_security.OsSummaryText, "nezjištěno", StringComparison.Ordinal)
            ? _security.OsSummaryText
            : _osCaptionProvider();

    public bool ShowSecurityCards => _security.IsConfigured;

    public string UpdatesHeadline
    {
        get
        {
            if (_main.IsLoading)
            {
                return "Kontroluji aktualizace…";
            }

            if (_main.IsUpdating)
            {
                return _main.ProgressLabel;
            }

            int count = _main.TotalCount;
            return count switch
            {
                0 => "Všechny aplikace jsou aktuální",
                1 => "1 aktualizace k instalaci",
                <= 4 => $"{count} aktualizace k instalaci",
                _ => $"{count} aktualizací k instalaci"
            };
        }
    }

    public string UpdatesSubtext
    {
        get
        {
            if (_main.IsLoading)
            {
                return "Načítám dostupné aktualizace přes winget…";
            }

            string checkedPart = _main.LastCheckedUtc is DateTimeOffset checkedAt
                ? $"Zkontrolováno {SecurityViewModel.FormatAge(checkedAt, _utcNowProvider())}."
                : "Ještě nezkontrolováno.";

            if (_main.TotalCount == 0)
            {
                return checkedPart;
            }

            var preview = _main.Packages.Take(4).Select(p => p.Name).ToList();
            string names = string.Join(", ", preview);
            if (_main.TotalCount > 4)
            {
                names += $" a dalších {_main.TotalCount - 4}";
            }

            return $"{names}. {checkedPart}";
        }
    }

    public bool CanUpgradeAllFromHome =>
        !_main.IsLoading
        && !_main.IsUpdating
        && _main.Packages.Any(p => !p.IsPinned);

    public string AuditHeadline => _security.AuditHeadlineText;

    public string AuditSubtext => _security.AuditSubtext;

    public bool CanRunAuditFromHome => _security.CanRunAudit;

    public string CompactAntivirusState => _security.CompactAntivirusState;
    public string CompactFirewallState => _security.CompactFirewallState;
    public string CompactBitLockerLabel => _security.CompactBitLockerLabel;
    public string CompactBitLockerState => _security.CompactBitLockerState;
    public string CompactRdpState => _security.CompactRdpState;

    public IReadOnlyList<AuditLogItemViewModel> RecentHistory => _history.RecentEntries;

    public bool HasRecentHistory => RecentHistory.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUpgradeAllFromHome))]
    private async Task UpgradeAllFromHomeAsync()
    {
        await _main.UpgradeAllFromHomeAsync();
    }

    [RelayCommand]
    private void GoToUpdates() => _main.NavigateTo(AppPage.Updates);

    [RelayCommand]
    private void GoToSecurity() => _main.NavigateTo(AppPage.Security);

    [RelayCommand]
    private void GoToHistory() => _main.NavigateTo(AppPage.History);

    [RelayCommand(CanExecute = nameof(CanRunAuditFromHome))]
    private async Task RunAuditFromHomeAsync()
    {
        _main.NavigateTo(AppPage.Security);
        await _security.RunAuditAsync();
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.TotalCount)
            or nameof(MainViewModel.SelectedCount)
            or nameof(MainViewModel.PinnedCount)
            or nameof(MainViewModel.IsLoading)
            or nameof(MainViewModel.IsUpdating)
            or nameof(MainViewModel.ProgressLabel)
            or nameof(MainViewModel.LastCheckedUtc))
        {
            OnPropertyChanged(nameof(UpdatesHeadline));
            OnPropertyChanged(nameof(UpdatesSubtext));
            OnPropertyChanged(nameof(CanUpgradeAllFromHome));
            UpgradeAllFromHomeCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnSecurityPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowSecurityCards));
        OnPropertyChanged(nameof(ComputerName));
        OnPropertyChanged(nameof(SystemSummary));
        OnPropertyChanged(nameof(AuditHeadline));
        OnPropertyChanged(nameof(AuditSubtext));
        OnPropertyChanged(nameof(CanRunAuditFromHome));
        OnPropertyChanged(nameof(CompactAntivirusState));
        OnPropertyChanged(nameof(CompactFirewallState));
        OnPropertyChanged(nameof(CompactBitLockerLabel));
        OnPropertyChanged(nameof(CompactBitLockerState));
        OnPropertyChanged(nameof(CompactRdpState));
        RunAuditFromHomeCommand.NotifyCanExecuteChanged();
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.RecentEntries) or nameof(HistoryViewModel.TotalCount))
        {
            OnPropertyChanged(nameof(RecentHistory));
            OnPropertyChanged(nameof(HasRecentHistory));
        }
    }

    private static string ResolveLocalOsSummary()
    {
        var ver = Environment.OSVersion.Version;
        string edition = ver.Build >= 22000 ? "Windows 11" : "Windows 10";
        return $"{edition}, sestavení {ver.Build}";
    }
}
