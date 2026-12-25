using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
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
    private readonly ISettingsService _settingsService;
    private readonly IAuditLogService _auditLogService;
    private readonly Action<string> _copyToClipboard;
    private readonly StringBuilder _logBuffer = new();
    private AppSettings _settings;
    private CancellationTokenSource? _activeCts;
    private bool _suppressReloadOnOptionChange;
    private bool _suppressSettingsSave;

    public MainViewModel(
        IWingetService wingetService,
        ISettingsService? settingsService = null,
        Action<string>? copyToClipboard = null,
        IAuditLogService? auditLogService = null,
        ISecurityStatusService? securityStatusService = null)
    {
        _wingetService = wingetService;
        _settingsService = settingsService ?? new SettingsService();
        _auditLogService = auditLogService ?? new AuditLogService();
        _copyToClipboard = copyToClipboard ?? Clipboard.SetText;
        _settings = _settingsService.Load();

        Security = new SecurityViewModel(
            securityStatusService ?? new SecurityStatusService(),
            _settings.SecurityAgentConfig,
            OnSecurityConfigPathChanged);

        FilteredPackagesView = CollectionViewSource.GetDefaultView(Packages);
        FilteredPackagesView.Filter = FilterPackage;

        FilteredHistoryView = CollectionViewSource.GetDefaultView(HistoryEntries);
        FilteredHistoryView.Filter = FilterHistoryEntry;

        _suppressReloadOnOptionChange = true;
        _suppressSettingsSave = true;
        UseSilent = _settings.UseSilent;
        AcceptPackageAgreements = _settings.AcceptPackageAgreements;
        IncludeUnknown = _settings.IncludeUnknown;
        ShowPinned = _settings.ShowPinned;
        SortColumn = string.IsNullOrWhiteSpace(_settings.SortColumn) ? "Name" : _settings.SortColumn;
        SortDescending = _settings.SortDescending;
        _suppressSettingsSave = false;
        _suppressReloadOnOptionChange = false;

        ApplySort();
    }

    public AppSettings CurrentSettings => _settings;

    public SecurityViewModel Security { get; }

    [ObservableProperty]
    private bool _showSecurity;

    public string AppVersionText { get; } = ResolveAppVersion();

    public ObservableCollection<PackageItemViewModel> Packages { get; } = [];

    public ICollectionView FilteredPackagesView { get; }

    public ObservableCollection<AuditLogItemViewModel> HistoryEntries { get; } = [];

    public ICollectionView FilteredHistoryView { get; }

    [ObservableProperty]
    private bool _showHistory;

    [ObservableProperty]
    private string _historySearchText = string.Empty;

    [ObservableProperty]
    private string _historyStatusFilter = "all";

    public int HistoryTotalCount => HistoryEntries.Count;

    public bool IsHistoryEmpty => !FilteredHistoryView.Cast<object>().Any();

    public string AuditLogFilePath => _auditLogService.ActiveLogFilePath;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _useSilent = true;

    [ObservableProperty]
    private bool _acceptPackageAgreements = true;

    [ObservableProperty]
    private bool _includeUnknown;

    [ObservableProperty]
    private bool _showPinned = true;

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
    [NotifyPropertyChangedFor(nameof(ShowPostUpgradeAuditOffer))]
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
    [NotifyPropertyChangedFor(nameof(ShowPostUpgradeAuditOffer))]
    private bool _hasSummary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPostUpgradeAuditOffer))]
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameSortIndicator))]
    [NotifyPropertyChangedFor(nameof(SourceSortIndicator))]
    [NotifyPropertyChangedFor(nameof(StatusSortIndicator))]
    private string _sortColumn = "Name";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameSortIndicator))]
    [NotifyPropertyChangedFor(nameof(SourceSortIndicator))]
    [NotifyPropertyChangedFor(nameof(StatusSortIndicator))]
    private bool _sortDescending;

    public string NameSortIndicator => GetSortIndicator("Name");
    public string SourceSortIndicator => GetSortIndicator("Source");
    public string StatusSortIndicator => GetSortIndicator("Status");

    public bool IsBusy => IsLoading || IsUpdating;

    public bool CanInteractWithList => !IsLoading && !IsUpdating;

    public int TotalCount => Packages.Count;

    public int SelectedCount => Packages.Count(p => p.IsSelected);

    public int PinnedCount => Packages.Count(p => p.IsPinned);

    public string ShowPinnedLabel => PinnedCount > 0
        ? $"Zobrazit připnuté ({PinnedCount})"
        : "Zobrazit připnuté";

    public bool CanStartUpgrade => !IsLoading && !IsUpdating && SelectedCount > 0;

    public bool HasFailedPackages => FailedCount > 0 && !IsUpdating && !IsLoading;

    public bool ShowSummaryBanner => HasSummary && !IsUpdating;

    public bool ShowPostUpgradeAuditOffer => ShowSummaryBanner && Security.IsConfigured && SucceededCount > 0;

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

    partial void OnUseSilentChanged(bool value)
    {
        PersistOptions();
    }

    partial void OnAcceptPackageAgreementsChanged(bool value)
    {
        PersistOptions();
    }

    partial void OnIncludeUnknownChanged(bool value)
    {
        PersistOptions();

        if (!_suppressReloadOnOptionChange && !IsBusy)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnShowPinnedChanged(bool value)
    {
        PersistOptions();
        FilteredPackagesView.Refresh();
    }

    partial void OnHistorySearchTextChanged(string value)
    {
        FilteredHistoryView.Refresh();
        OnPropertyChanged(nameof(IsHistoryEmpty));
    }

    partial void OnHistoryStatusFilterChanged(string value)
    {
        FilteredHistoryView.Refresh();
        OnPropertyChanged(nameof(IsHistoryEmpty));
    }

    private string GetSortIndicator(string column)
    {
        if (!string.Equals(SortColumn, column, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        return SortDescending ? " ▼" : " ▲";
    }

    private void ApplySort()
    {
        using (FilteredPackagesView.DeferRefresh())
        {
            FilteredPackagesView.SortDescriptions.Clear();
            var direction = SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            FilteredPackagesView.SortDescriptions.Add(new SortDescription(SortColumn, direction));

            if (!string.Equals(SortColumn, nameof(PackageItemViewModel.Name), StringComparison.Ordinal))
            {
                FilteredPackagesView.SortDescriptions.Add(
                    new SortDescription(nameof(PackageItemViewModel.Name), ListSortDirection.Ascending));
            }
        }
    }

    private void PersistOptions()
    {
        if (_suppressSettingsSave)
        {
            return;
        }

        _settings = _settings with
        {
            UseSilent = UseSilent,
            AcceptPackageAgreements = AcceptPackageAgreements,
            IncludeUnknown = IncludeUnknown,
            ShowPinned = ShowPinned,
            SortColumn = SortColumn,
            SortDescending = SortDescending
        };

        _settingsService.Save(_settings);
    }

    private static string ResolveAppVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+');
            string clean = plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion;
            return $"v{clean}";
        }

        var version = assembly.GetName().Version;
        return version is null ? "v0.0.0" : $"v{version.Major}.{version.Minor}.{version.Build}";
    }

    private bool FilterPackage(object obj)
    {
        if (obj is not PackageItemViewModel item)
        {
            return false;
        }

        if (!ShowPinned && item.IsPinned)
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

    private bool FilterHistoryEntry(object obj)
    {
        if (obj is not AuditLogItemViewModel item)
        {
            return false;
        }

        if (!string.Equals(HistoryStatusFilter, "all", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Status, HistoryStatusFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(HistorySearchText))
        {
            return true;
        }

        string query = HistorySearchText.Trim();
        return item.PackageName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.PackageId.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Source.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Variant.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Action.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ActionText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.ErrorMessage?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void RecordAudit(
        PackageItemViewModel item,
        string action,
        string status,
        int exitCode,
        long durationMs,
        string? errorMessage = null)
    {
        _auditLogService.Append(new AuditLogEntry
        {
            Timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Variant = "wpf",
            Action = action,
            PackageId = item.Id,
            PackageName = item.Name,
            FromVersion = string.IsNullOrWhiteSpace(item.CurrentVersion) ? null : item.CurrentVersion,
            ToVersion = string.IsNullOrWhiteSpace(item.AvailableVersion) ? null : item.AvailableVersion,
            Source = item.Source,
            Status = status,
            ExitCode = exitCode,
            DurationMs = durationMs,
            ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? null : errorMessage
        });
    }

    private void NotifySelectionProperties()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(PinnedCount));
        OnPropertyChanged(nameof(ShowPinnedLabel));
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

        foreach (var item in Packages.Where(p => !p.IsPinned))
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

    [RelayCommand]
    private async Task UpgradeSingleAsync(PackageItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        await RunUpgradeBatchAsync([item]);
    }

    [RelayCommand]
    private async Task TogglePinAsync(PackageItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        IsLoading = true;
        ErrorBannerMessage = null;
        bool willPin = !item.IsPinned;
        string action = willPin ? "pin" : "unpin";
        ProgressLabel = willPin
            ? $"Připínám {item.Name} přes winget pin…"
            : $"Odepínám {item.Name} přes winget pin…";
        StatusMessage = ProgressLabel;

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = willPin
                ? await _wingetService.PinPackageAsync(item.CurrentPackage, onLog: AppendLog)
                : await _wingetService.UnpinPackageAsync(item.CurrentPackage, onLog: AppendLog);
            stopwatch.Stop();

            if (result.Success)
            {
                item.IsPinned = willPin;
                item.PinType = willPin ? "Pinning" : null;
                item.IsSelected = !willPin;
                StatusMessage = willPin
                    ? $"{item.Name} bylo připnuto (vynecháno z hromadných aktualizací)."
                    : $"Připnutí u {item.Name} bylo odebráno.";
                FilteredPackagesView.Refresh();
                RecordAudit(item, action, "succeeded", result.ExitCode, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                string errorMsg = result.ErrorMessage ?? $"Operace winget pin selhala (kód {result.ExitCode}).";
                ErrorBannerMessage = errorMsg;
                StatusMessage = $"Chyba při změně připnutí u {item.Name}.";
                RecordAudit(item, action, "failed", result.ExitCode, stopwatch.ElapsedMilliseconds, errorMsg);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            ErrorBannerMessage = ex.Message;
            StatusMessage = $"Chyba při změně připnutí u {item.Name}.";
            AppendLog($"CHYBA pin: {ex.Message}");
            RecordAudit(item, action, "failed", -1, stopwatch.ElapsedMilliseconds, ex.Message);
        }
        finally
        {
            IsLoading = false;
            ProgressLabel = string.Empty;
            NotifySelectionProperties();
        }
    }

    [RelayCommand]
    private void SortBy(string? column)
    {
        if (string.IsNullOrWhiteSpace(column))
        {
            return;
        }

        if (string.Equals(SortColumn, column, StringComparison.Ordinal))
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortColumn = column;
            SortDescending = false;
        }

        ApplySort();
        PersistOptions();
    }

    [RelayCommand]
    private void CopyPackageId(PackageItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id))
        {
            return;
        }

        _copyToClipboard(item.Id);
        StatusMessage = $"ID '{item.Id}' zkopírováno do schránky.";
    }

    [RelayCommand]
    private void CopyPackageName(PackageItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Name))
        {
            return;
        }

        _copyToClipboard(item.Name);
        StatusMessage = $"Název '{item.Name}' zkopírován do schránky.";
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
                    item.StatusDetail = "Zrušeno uživatelem";
                    CancelledCount++;
                    RecordAudit(item, "upgrade", "cancelled", -1, 0, "Zrušeno uživatelem");
                    continue;
                }

                item.Status = PackageUpgradeStatus.Running;
                ProgressLabel = $"{completed + 1} / {targets.Count} — Aktualizuji {item.Name}…";
                StatusMessage = ProgressLabel;

                var stopwatch = Stopwatch.StartNew();
                try
                {
                    var result = await _wingetService.UpgradePackageAsync(
                        item.CurrentPackage,
                        options,
                        onLog: AppendLog,
                        cancellationToken: ct);
                    stopwatch.Stop();

                    if (result.Success)
                    {
                        item.Status = PackageUpgradeStatus.Succeeded;
                        item.IsSelected = false;
                        SucceededCount++;
                        RecordAudit(item, "upgrade", "succeeded", result.ExitCode, stopwatch.ElapsedMilliseconds);
                    }
                    else
                    {
                        string errorMsg = result.ErrorMessage ?? $"Chybový kód {result.ExitCode}";
                        item.Status = PackageUpgradeStatus.Failed;
                        item.StatusDetail = errorMsg;
                        FailedCount++;
                        RecordAudit(item, "upgrade", "failed", result.ExitCode, stopwatch.ElapsedMilliseconds, errorMsg);
                    }
                }
                catch (OperationCanceledException)
                {
                    stopwatch.Stop();
                    item.Status = PackageUpgradeStatus.Cancelled;
                    item.StatusDetail = "Zrušeno uživatelem";
                    CancelledCount++;
                    AppendLog($"⊘ {item.Name} zrušeno.");
                    RecordAudit(item, "upgrade", "cancelled", -1, stopwatch.ElapsedMilliseconds, "Zrušeno uživatelem");
                }
                catch (Exception ex)
                {
                    stopwatch.Stop();
                    item.Status = PackageUpgradeStatus.Failed;
                    item.StatusDetail = ex.Message;
                    FailedCount++;
                    AppendLog($"✗ {item.Name}: {ex.Message}");
                    RecordAudit(item, "upgrade", "failed", -1, stopwatch.ElapsedMilliseconds, ex.Message);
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
                item.StatusDetail = "Zrušeno uživatelem";
                CancelledCount++;
                RecordAudit(item, "upgrade", "cancelled", -1, 0, "Zrušeno uživatelem");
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
            _copyToClipboard(LogText);
            StatusMessage = "Log zkopírován do schránky.";
        }
    }

    [RelayCommand]
    private void OpenHistory()
    {
        ShowSecurity = false;
        RefreshHistory();
        ShowHistory = true;
    }

    [RelayCommand]
    private void CloseHistory()
    {
        ShowHistory = false;
    }

    [RelayCommand]
    private async Task OpenSecurityAsync()
    {
        if (!Security.IsConfigured)
        {
            return;
        }

        ShowHistory = false;
        ShowSecurity = true;
        await Security.RefreshAsync();
    }

    [RelayCommand]
    private void CloseSecurity()
    {
        ShowSecurity = false;
    }

    [RelayCommand]
    private async Task RunPostUpgradeAuditAsync()
    {
        if (!Security.IsConfigured)
        {
            return;
        }

        ShowHistory = false;
        ShowSecurity = true;
        await Security.RefreshAsync();
        if (Security.CanRunAudit)
        {
            await Security.RunAuditAsync();
        }
    }

    private void OnSecurityConfigPathChanged(string? path)
    {
        _settings = _settings with { SecurityAgentConfig = path };
        _settingsService.Save(_settings);
        if (!Security.IsConfigured)
        {
            ShowSecurity = false;
        }

        OnPropertyChanged(nameof(ShowPostUpgradeAuditOffer));
    }

    [RelayCommand]
    private void RefreshHistory()
    {
        var entries = _auditLogService.ReadEntries();
        HistoryEntries.Clear();
        foreach (var entry in entries)
        {
            HistoryEntries.Add(new AuditLogItemViewModel(entry));
        }

        FilteredHistoryView.Refresh();
        OnPropertyChanged(nameof(HistoryTotalCount));
        OnPropertyChanged(nameof(IsHistoryEmpty));
        OnPropertyChanged(nameof(AuditLogFilePath));
    }

    [RelayCommand]
    private void OpenAuditLogFile()
    {
        try
        {
            _auditLogService.OpenLogFile();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Nepodařilo se otevřít soubor logu: {ex.Message}";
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

        _settings = _settings with
        {
            ThemePreference = IsDarkTheme ? "Dark" : "Light"
        };
        _settingsService.Save(_settings);
    }

    public void InitializeThemeState()
    {
        _suppressReloadOnOptionChange = true;
        _suppressSettingsSave = true;

        if (string.Equals(_settings.ThemePreference, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, updateAccent: true);
            IsDarkTheme = true;
        }
        else if (string.Equals(_settings.ThemePreference, "Light", StringComparison.OrdinalIgnoreCase))
        {
            ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica, updateAccent: true);
            IsDarkTheme = false;
        }
        else
        {
            IsDarkTheme = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
        }

        _suppressSettingsSave = false;
        _suppressReloadOnOptionChange = false;
    }

    public void SaveWindowPlacement(double width, double height, double left, double top, bool isMaximized)
    {
        _settings = _settings with
        {
            WindowWidth = width,
            WindowHeight = height,
            WindowLeft = left,
            WindowTop = top,
            IsWindowMaximized = isMaximized
        };
        _settingsService.Save(_settings);
    }
}
