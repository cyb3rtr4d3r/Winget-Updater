using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WingetUpdater.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IWingetService _wingetService;
    private readonly StringBuilder _logBuffer = new();
    private CancellationTokenSource? _activeCts;
    private bool _suppressReloadOnOptionChange;

    public MainViewModel(IWingetService wingetService)
    {
        _wingetService = wingetService;
        FilteredPackagesView = CollectionViewSource.GetDefaultView(Packages);
        FilteredPackagesView.Filter = FilterPackage;
    }

    public ObservableCollection<PackageItemViewModel> Packages { get; } = [];

    public ICollectionView FilteredPackagesView { get; }

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _useSilent = true;

    [ObservableProperty]
    private bool _acceptPackageAgreements = true;

    [ObservableProperty]
    private bool _includeUnknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartUpgrade))]
    [NotifyPropertyChangedFor(nameof(CanInteractWithList))]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartUpgrade))]
    [NotifyPropertyChangedFor(nameof(CanInteractWithList))]
    [NotifyPropertyChangedFor(nameof(HasFailedPackages))]
    [NotifyPropertyChangedFor(nameof(ShowSummaryBanner))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isUpdating;

    [ObservableProperty]
    private string _statusMessage = "Připraveno k načtení aktualizací.";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _progressLabel = string.Empty;

    [ObservableProperty]
    private bool _isLogExpanded;

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSummaryBanner))]
    private bool _hasSummary;

    [ObservableProperty]
    private int _succeededCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailedPackages))]
    private int _failedCount;

    [ObservableProperty]
    private int _cancelledCount;

    [ObservableProperty]
    private string? _errorBannerMessage;

    [ObservableProperty]
    private bool _isDarkTheme;

    public bool IsBusy => IsLoading || IsUpdating;

    public bool CanInteractWithList => !IsLoading && !IsUpdating;

    public int TotalCount => Packages.Count;

    public int SelectedCount => Packages.Count(p => p.IsSelected);

    public bool CanStartUpgrade => !IsLoading && !IsUpdating && SelectedCount > 0;

    public bool HasFailedPackages => FailedCount > 0 && !IsUpdating && !IsLoading;

    public bool ShowSummaryBanner => HasSummary && !IsUpdating;

    public bool IsEmptyState => !IsLoading && TotalCount == 0 && string.IsNullOrWhiteSpace(ErrorBannerMessage);

    public string UpgradeButtonText
    {
        get
        {
            if (TotalCount == 0)
            {
                return "Aktualizovat";
            }

            if (SelectedCount == 0)
            {
                return "Vyberte balíčky";
            }

            return SelectedCount == TotalCount
                ? $"Aktualizovat vše ({TotalCount})"
                : $"Aktualizovat vybrané ({SelectedCount})";
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        FilteredPackagesView.Refresh();
    }

    partial void OnIncludeUnknownChanged(bool value)
    {
        if (!_suppressReloadOnOptionChange && !IsBusy)
        {
            _ = RefreshAsync();
        }
    }

    private bool FilterPackage(object obj)
    {
        if (obj is not PackageItemViewModel item)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        string query = SearchText.Trim();
        return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Source.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void NotifySelectionProperties()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CanStartUpgrade));
        OnPropertyChanged(nameof(UpgradeButtonText));
        OnPropertyChanged(nameof(IsEmptyState));
        UpgradeSelectedCommand.NotifyCanExecuteChanged();
        RetryFailedCommand.NotifyCanExecuteChanged();
    }

    private void AppendLog(string line)
    {
        void Write()
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            _logBuffer.Append('[').Append(timestamp).Append("] ").AppendLine(line);
            LogText = _logBuffer.ToString();
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Write();
        }
        else
        {
            dispatcher.InvokeAsync(Write);
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsLoading = true;
        ErrorBannerMessage = null;
        HasSummary = false;
        SucceededCount = 0;
        FailedCount = 0;
        CancelledCount = 0;
        ProgressValue = 0;
        ProgressLabel = "Vyhledávám dostupné aktualizace přes winget…";
        StatusMessage = ProgressLabel;

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            var list = await _wingetService.GetAvailableUpgradesAsync(
                IncludeUnknown,
                onLog: AppendLog,
                cancellationToken: _activeCts.Token);

            Packages.Clear();
            foreach (var pkg in list)
            {
                Packages.Add(new PackageItemViewModel(pkg, NotifySelectionProperties));
            }

            FilteredPackagesView.Refresh();
            StatusMessage = list.Count switch
            {
                0 => "Všechny sledované aplikace jsou aktuální.",
                1 => "Nalezena 1 dostupná aktualizace.",
                <= 4 => $"Nalezeny {list.Count} dostupné aktualizace.",
                _ => $"Nalezeno {list.Count} dostupných aktualizací."
            };
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Načítání aktualizací bylo zrušeno.";
            AppendLog("Načítání aktualizací bylo zrušeno uživatelem.");
        }
        catch (Exception ex)
        {
            ErrorBannerMessage = ex.Message;
            StatusMessage = "Chyba při načítání seznamu aktualizací.";
            AppendLog($"CHYBA: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
            ProgressLabel = string.Empty;
            NotifySelectionProperties();
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        if (!CanInteractWithList)
        {
            return;
        }

        foreach (var item in Packages)
        {
            item.IsSelected = true;
        }
    }

    [RelayCommand]
    private void DeselectAll()
    {
        if (!CanInteractWithList)
        {
            return;
        }

        foreach (var item in Packages)
        {
            item.IsSelected = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartUpgrade))]
    private async Task UpgradeSelectedAsync()
    {
        var targets = Packages.Where(p => p.IsSelected).ToList();
        await RunUpgradeBatchAsync(targets);
    }

    [RelayCommand(CanExecute = nameof(HasFailedPackages))]
    private async Task RetryFailedAsync()
    {
        var targets = Packages.Where(p => p.Status == PackageUpgradeStatus.Failed).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        await RunUpgradeBatchAsync(targets);
    }

    private async Task RunUpgradeBatchAsync(IReadOnlyList<PackageItemViewModel> targets)
    {
        if (targets.Count == 0 || IsBusy)
        {
            return;
        }

        IsUpdating = true;
        ErrorBannerMessage = null;
        HasSummary = false;
        SucceededCount = 0;
        FailedCount = 0;
        CancelledCount = 0;
        ProgressValue = 0;

        foreach (var item in targets)
        {
            item.Status = PackageUpgradeStatus.Queued;
            item.StatusDetail = string.Empty;
        }

        var options = new UpgradeOptions(
            Silent: UseSilent,
            AcceptPackageAgreements: AcceptPackageAgreements,
            IncludeUnknown: IncludeUnknown);

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();
        var ct = _activeCts.Token;

        int completed = 0;
        AppendLog($"Spouštím aktualizaci {targets.Count} balíčků…");

        try
        {
            foreach (var item in targets)
            {
                if (ct.IsCancellationRequested)
                {
                    item.Status = PackageUpgradeStatus.Cancelled;
                    CancelledCount++;
                    continue;
                }

                item.Status = PackageUpgradeStatus.Running;
                ProgressLabel = $"{completed + 1} / {targets.Count} — Aktualizuji {item.Name}…";
                StatusMessage = ProgressLabel;

                try
                {
                    var result = await _wingetService.UpgradePackageAsync(
                        item.Package,
                        options,
                        onLog: AppendLog,
                        cancellationToken: ct);

                    if (result.Success)
                    {
                        item.Status = PackageUpgradeStatus.Succeeded;
                        item.IsSelected = false;
                        SucceededCount++;
                    }
                    else
                    {
                        item.Status = PackageUpgradeStatus.Failed;
                        item.StatusDetail = result.ErrorMessage ?? $"Chybový kód {result.ExitCode}";
                        FailedCount++;
                    }
                }
                catch (OperationCanceledException)
                {
                    item.Status = PackageUpgradeStatus.Cancelled;
                    item.StatusDetail = "Zrušeno uživatelem";
                    CancelledCount++;
                    AppendLog($"⊘ {item.Name} zrušeno.");
                }
                catch (Exception ex)
                {
                    item.Status = PackageUpgradeStatus.Failed;
                    item.StatusDetail = ex.Message;
                    FailedCount++;
                    AppendLog($"✗ {item.Name}: {ex.Message}");
                }

                completed++;
                ProgressValue = (double)completed / targets.Count * 100.0;
            }
        }
        finally
        {
            // Mark any remaining queued items as cancelled if aborted early.
            foreach (var item in targets.Where(t => t.Status == PackageUpgradeStatus.Queued))
            {
                item.Status = PackageUpgradeStatus.Cancelled;
                CancelledCount++;
            }

            IsUpdating = false;
            HasSummary = true;
            ProgressLabel = $"Dokončeno: {SucceededCount} úspěšných, {FailedCount} neúspěšných"
                + (CancelledCount > 0 ? $", {CancelledCount} zrušených" : string.Empty);
            StatusMessage = ProgressLabel;
            AppendLog($"=== Souhrn: {ProgressLabel} ===");
            NotifySelectionProperties();
        }
    }

    [RelayCommand]
    private void CancelOperation()
    {
        if (_activeCts is { IsCancellationRequested: false })
        {
            StatusMessage = "Zastavuji probíhající operaci…";
            AppendLog("Požadavek na zastavení operace…");
            _activeCts.Cancel();
        }
    }

    [RelayCommand]
    private void ClearLog()
    {
        _logBuffer.Clear();
        LogText = string.Empty;
    }

    [RelayCommand]
    private void CopyLog()
    {
        if (!string.IsNullOrEmpty(LogText))
        {
            Clipboard.SetText(LogText);
            StatusMessage = "Log zkopírován do schránky.";
        }
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        ApplicationThemeManager.Apply(
            IsDarkTheme ? ApplicationTheme.Dark : ApplicationTheme.Light,
            WindowBackdropType.Mica,
            updateAccent: true);
    }

    public void InitializeThemeState()
    {
        _suppressReloadOnOptionChange = true;
        IsDarkTheme = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
        _suppressReloadOnOptionChange = false;
    }
}
