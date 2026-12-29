using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IWingetService _wingetService;
    private readonly AppSettingsStore _settingsStore;
    private readonly IAuditLogService _auditLogService;
    private readonly IWingetCheckStore? _wingetCheckStore;
    private readonly Action<string> _copyToClipboard;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly StringBuilder _logBuffer = new();
    private CancellationTokenSource? _activeCts;
    private bool _suppressSettingsSave;

    public MainViewModel(
        IWingetService wingetService,
        ISettingsService? settingsService = null,
        Action<string>? copyToClipboard = null,
        IAuditLogService? auditLogService = null,
        ISecurityStatusService? securityStatusService = null,
        Action<Wpf.Ui.Appearance.ApplicationTheme, string>? applyAppearanceAction = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        ISystemMetricsService? systemMetricsService = null,
        IBackupStatusSource? backupStatusSource = null,
        IAppUpdateService? appUpdateService = null,
        IWingetCheckStore? wingetCheckStore = null,
        Func<string?>? automaticConfigPathProvider = null,
        IFindingsStateStore? findingsStateStore = null,
        IAutoStartService? autoStartService = null,
        IRestartService? restartService = null,
        Func<string, bool>? confirm = null,
        Func<DateTimeOffset?>? lastBootProvider = null,
        TimeZoneInfo? timeZone = null)
    {
        _wingetService = wingetService;
        var resolvedSettingsService = settingsService ?? new SettingsService();
        _settingsStore = new AppSettingsStore(resolvedSettingsService);
        _auditLogService = auditLogService ?? new AuditLogService();
        _copyToClipboard = copyToClipboard ?? Clipboard.SetText;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        _wingetCheckStore = wingetCheckStore;
        _lastWingetCheck = wingetCheckStore?.Load();

        AppVersionText = ResolveAppVersion();

        var resolvedUpdateService = appUpdateService ?? new AppUpdateService(
            auditLogService: _auditLogService,
            utcNowProvider: _utcNowProvider,
            onAuditRecorded: () => History?.Refresh(),
            currentVersionText: AppVersionText);

        string dataDir = Path.GetDirectoryName(resolvedSettingsService.SettingsFilePath) ?? AppContext.BaseDirectory;

        Settings = new SettingsViewModel(
            _settingsStore,
            AppVersionText,
            applyAppearanceAction,
            resolvedUpdateService,
            isAnyWorkRunning: () => IsAnyWorkRunning,
            utcNowProvider: _utcNowProvider,
            targetDataDirectoryProvider: () => dataDir,
            onDataImported: () => History?.Refresh());
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsDarkTheme))
            {
                OnPropertyChanged(nameof(IsDarkTheme));
            }
            if (e.PropertyName == nameof(SettingsViewModel.AppUpdateStatusText) && About is not null)
            {
                About.SelfUpdateStatusText = Settings.AppUpdateStatusText;
            }
        };

        Background = new BackgroundViewModel(_settingsStore, Settings.IsInstalledMode ? autoStartService : null);

        History = new HistoryViewModel(
            _auditLogService,
            IsPackageAvailable,
            RetryPackageByIdAsync,
            msg => StatusMessage = msg,
            () => IsBusy);

        Security = new SecurityViewModel(
            securityStatusService ?? new SecurityStatusService(),
            _settingsStore.Current.SecurityAgentConfig,
            OnSecurityConfigPathChanged,
            auditLogService: _auditLogService,
            onAuditRecorded: () => History.Refresh(),
            mode: _settingsStore.Current.SecurityAgentMode,
            automaticConfigPathProvider: automaticConfigPathProvider,
            onAutomaticSelected: OnSecurityAutomaticSelected);
        Security.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SecurityViewModel.IsConfigured))
            {
                OnPropertyChanged(nameof(ShowPostUpgradeAuditOffer));
            }

            if (e.PropertyName is nameof(SecurityViewModel.IsAuditRunning))
            {
                OnPropertyChanged(nameof(IsAnyWorkRunning));
                Settings.NotifyWorkRunningChanged();
            }
        };

        FilteredPackagesView = CollectionViewSource.GetDefaultView(Packages);
        FilteredPackagesView.Filter = FilterPackage;
        FilteredPackagesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PackageItemViewModel.GroupName)));

        var initial = _settingsStore.Current;
        _suppressSettingsSave = true;
        UseSilent = initial.UseSilent;
        AcceptPackageAgreements = initial.AcceptPackageAgreements;
        ShowPinned = initial.ShowPinned;
        SortColumn = string.IsNullOrWhiteSpace(initial.SortColumn) ? "Name" : initial.SortColumn;
        SortDescending = initial.SortDescending;
        _suppressSettingsSave = false;

        ApplySort();

        Home = new HomeViewModel(
            this,
            Security,
            History,
            utcNowProvider: _utcNowProvider,
            metricsService: systemMetricsService,
            backupStatusSource: backupStatusSource);
        Home.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HomeViewModel.ComputerName))
            {
                OnPropertyChanged(nameof(ComputerName));
                OnPropertyChanged(nameof(WindowTitle));
            }
        };

        Findings = new FindingsViewModel(
            this,
            Security,
            Home,
            _utcNowProvider,
            findingsStateStore,
            restartService,
            confirm,
            lastBootProvider,
            timeZone);
        About = new AboutViewModel(
            AppVersionText,
            () => dataDir,
            isInstalledMode: Settings.IsInstalledMode,
            initialSelfUpdateStatus: Settings.AppUpdateStatusText);

        History.Refresh();
    }

    public event Action<AppPage>? NavigationRequested;

    public AppSettings CurrentSettings => _settingsStore.Current;

    public AppSettingsStore SettingsStore => _settingsStore;

    public string AppVersionText { get; }

    public string ComputerName => Home.ComputerName;

    public string WindowTitle => $"{ComputerName} – Winget-Updater";

    public HomeViewModel Home { get; }

    public SecurityViewModel Security { get; }

    public FindingsViewModel Findings { get; }

    public HistoryViewModel History { get; }

    public SettingsViewModel Settings { get; }

    public BackgroundViewModel Background { get; }

    public AboutViewModel About { get; }

    public ObservableCollection<PackageItemViewModel> Packages { get; } = [];

    public ICollectionView FilteredPackagesView { get; }

    // Compatibility forwarding for History & Navigation state
    public ObservableCollection<AuditLogItemViewModel> HistoryEntries => History.Entries;

    public ICollectionView FilteredHistoryView => History.FilteredView;

    [ObservableProperty]
    private bool _showSecurity;

    [ObservableProperty]
    private bool _showHistory;

    [ObservableProperty]
    private bool _isOptionsPopupOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    private DateTimeOffset? _lastCheckedUtc;

    /// <summary>Last successful winget check, also from an earlier run of the app.</summary>
    [ObservableProperty]
    private WingetCheck? _lastWingetCheck;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    private bool _wasLastRefreshCancelled;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveOptionsSummary))]
    private bool _useSilent = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveOptionsSummary))]
    private bool _acceptPackageAgreements = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveOptionsSummary))]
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
    [NotifyPropertyChangedFor(nameof(IsAnyWorkRunning))]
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
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    private string? _errorBannerMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    private string? _refreshErrorMessage;

    public bool IsDarkTheme => Settings.IsDarkTheme;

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

    public bool IsAnyWorkRunning => IsUpdating || Security.IsAuditRunning;

    public bool CanInteractWithList => !IsLoading && !IsUpdating;

    public int TotalCount => Packages.Count;

    /// <summary>Upgrades to install: without pinned programs and programs with an unknown installed version.</summary>
    public int RemainingCount => Packages.Count(p => p.IsVersionKnown && !p.IsPinned && p.Status != PackageUpgradeStatus.Succeeded);

    public int SelectableCount => Packages.Count(p => p.Status != PackageUpgradeStatus.Succeeded);

    public int UnknownVersionCount => Packages.Count(p => !p.IsVersionKnown && p.Status != PackageUpgradeStatus.Succeeded);

    public bool HasUpdatesBadge => RemainingCount > 0;

    public int SelectedCount => Packages.Count(p => p.IsSelected);

    public int PinnedCount => Packages.Count(p => p.IsPinned);

    public bool? AllUnpinnedSelected
    {
        get
        {
            var eligible = Packages.Where(p => p.IsVersionKnown && !p.IsPinned && p.Status != PackageUpgradeStatus.Succeeded).ToList();
            if (eligible.Count == 0)
            {
                return false;
            }

            int selected = eligible.Count(p => p.IsSelected);
            if (selected == 0)
            {
                return false;
            }

            return selected == eligible.Count ? true : null;
        }
        set
        {
            if (value == true)
            {
                SelectAll();
            }
            else
            {
                DeselectAll();
            }
        }
    }

    public string SelectionSummaryText => $"Vybráno {SelectedCount} z {SelectableCount}";

    public string ActiveOptionsSummary
    {
        get
        {
            var parts = new List<string>();
            if (UseSilent)
            {
                parts.Add("tichá instalace");
            }

            if (AcceptPackageAgreements)
            {
                parts.Add("licence přijaty");
            }

            if (!ShowPinned && PinnedCount > 0)
            {
                parts.Add("připnuté skryty");
            }

            return parts.Count > 0 ? "· " + string.Join(", ", parts) : string.Empty;
        }
    }

    public string ShowPinnedLabel => PinnedCount > 0
        ? $"Zobrazit připnuté ({PinnedCount})"
        : "Zobrazit připnuté";

    public bool CanStartUpgrade => !IsLoading && !IsUpdating && SelectedCount > 0;

    public bool HasFailedPackages => FailedCount > 0 && !IsUpdating && !IsLoading;

    public bool ShowSummaryBanner => HasSummary && !IsUpdating;

    public bool ShowPostUpgradeAuditOffer => ShowSummaryBanner && Security.IsConfigured && SucceededCount > 0;

    public bool IsEmptyState =>
        !IsLoading
        && LastCheckedUtc is not null
        && !WasLastRefreshCancelled
        && TotalCount == 0
        && string.IsNullOrWhiteSpace(RefreshErrorMessage);

    public string UpgradeButtonText
    {
        get
        {
            if (SelectableCount == 0)
            {
                return "Aktualizovat";
            }

            if (SelectedCount == 0)
            {
                return "Vyberte balíčky";
            }

            return SelectedCount == RemainingCount && Packages.All(p => !p.IsSelected || (p.IsVersionKnown && !p.IsPinned))
                ? $"Aktualizovat vše ({RemainingCount})"
                : $"Aktualizovat vybrané ({SelectedCount})";
        }
    }

    public void NavigateTo(AppPage page)
    {
        ShowSecurity = page == AppPage.Security;
        ShowHistory = page == AppPage.History;
        NavigationRequested?.Invoke(page);
    }

    public bool IsPackageAvailable(string packageId) =>
        Packages.Any(p =>
            p.Status != PackageUpgradeStatus.Succeeded
            && string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase));

    public async Task UpgradeAllFromHomeAsync()
    {
        NavigateTo(AppPage.Updates);
        if (IsBusy)
        {
            return;
        }

        DeselectAll();
        SelectAll();
        if (CanStartUpgrade)
        {
            await UpgradeSelectedAsync();
        }
    }

    public async Task RetryPackageByIdAsync(string packageId)
    {
        var target = Packages.FirstOrDefault(p =>
            string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        NavigateTo(AppPage.Updates);
        await UpgradeSingleAsync(target);
    }

    partial void OnIsLoadingChanged(bool value) => History.NotifyBusyStateChanged();

    partial void OnIsUpdatingChanged(bool value)
    {
        History.NotifyBusyStateChanged();
        Settings.NotifyWorkRunningChanged();
    }

    partial void OnSearchTextChanged(string value)
    {
        FilteredPackagesView.Refresh();
    }

    partial void OnUseSilentChanged(bool value) => PersistOptions();

    partial void OnAcceptPackageAgreementsChanged(bool value) => PersistOptions();

    partial void OnShowPinnedChanged(bool value)
    {
        PersistOptions();
        FilteredPackagesView.Refresh();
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

            // Programs without a known version always come last, in their own group.
            FilteredPackagesView.SortDescriptions.Add(
                new SortDescription(nameof(PackageItemViewModel.IsVersionKnown), ListSortDirection.Descending));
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

        _settingsStore.Update(s => s with
        {
            UseSilent = UseSilent,
            AcceptPackageAgreements = AcceptPackageAgreements,
            ShowPinned = ShowPinned,
            SortColumn = SortColumn,
            SortDescending = SortDescending
        });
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
            Timestamp = _utcNowProvider().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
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

        History.Refresh();
    }

    private void NotifySelectionProperties()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(RemainingCount));
        OnPropertyChanged(nameof(SelectableCount));
        OnPropertyChanged(nameof(UnknownVersionCount));
        OnPropertyChanged(nameof(HasUpdatesBadge));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(PinnedCount));
        OnPropertyChanged(nameof(AllUnpinnedSelected));
        OnPropertyChanged(nameof(SelectionSummaryText));
        OnPropertyChanged(nameof(ActiveOptionsSummary));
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
        RefreshErrorMessage = null;
        WasLastRefreshCancelled = false;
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
                onLog: AppendLog,
                cancellationToken: _activeCts.Token);

            Packages.Clear();
            foreach (var pkg in list)
            {
                Packages.Add(new PackageItemViewModel(pkg, NotifySelectionProperties));
            }

            FilteredPackagesView.Refresh();
            LastCheckedUtc = _utcNowProvider();
            SaveWingetCheck(new WingetCheck
            {
                CheckedAt = LastCheckedUtc.Value,
                Packages = list
                    .Select(p => new WingetCheckItem(p.Id, p.Name, p.CurrentVersion, p.AvailableVersion, p.IsPinned))
                    .ToList()
            });
            History.RefreshRetryAvailability();

            int count = RemainingCount;
            StatusMessage = count switch
            {
                0 when list.Count > 0 => "Žádné aktualizace k instalaci.",
                0 => "Všechny sledované aplikace jsou aktuální.",
                1 => "Nalezena 1 dostupná aktualizace.",
                <= 4 => $"Nalezeny {count} dostupné aktualizace.",
                _ => $"Nalezeno {count} dostupných aktualizací."
            };
        }
        catch (OperationCanceledException)
        {
            WasLastRefreshCancelled = true;
            StatusMessage = "Načítání aktualizací bylo zrušeno.";
            AppendLog("Načítání aktualizací bylo zrušeno uživatelem.");
        }
        catch (Exception ex)
        {
            ErrorBannerMessage = ex.Message;
            RefreshErrorMessage = ex.Message;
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

        foreach (var item in Packages.Where(p => p.IsVersionKnown && !p.IsPinned && p.Status != PackageUpgradeStatus.Succeeded))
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
        string actionName = willPin ? "pin" : "unpin";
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
                item.IsSelected = !willPin && item.IsVersionKnown;
                UpdateWingetCheck(item.Id, p => p with { IsPinned = willPin });
                StatusMessage = willPin
                    ? $"{item.Name} bylo připnuto (vynecháno z hromadných aktualizací)."
                    : $"Připnutí u {item.Name} bylo odebráno.";
                FilteredPackagesView.Refresh();
                RecordAudit(item, actionName, "succeeded", result.ExitCode, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                string err = result.ErrorMessage ?? $"Operace winget pin selhala (kód {result.ExitCode}).";
                ErrorBannerMessage = err;
                StatusMessage = $"Chyba při změně připnutí u {item.Name}.";
                RecordAudit(item, actionName, "failed", result.ExitCode, stopwatch.ElapsedMilliseconds, err);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            ErrorBannerMessage = ex.Message;
            StatusMessage = $"Chyba při změně připnutí u {item.Name}.";
            AppendLog($"CHYBA pin: {ex.Message}");
            RecordAudit(item, actionName, "failed", -1, stopwatch.ElapsedMilliseconds, ex.Message);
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
            AcceptPackageAgreements: AcceptPackageAgreements);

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
                        UpdateWingetCheck(item.Id, p => p with { UpgradedAt = _utcNowProvider() });
                        RecordAudit(item, "upgrade", "succeeded", result.ExitCode, stopwatch.ElapsedMilliseconds);
                    }
                    else
                    {
                        string detail = result.ErrorMessage ?? $"Chybový kód {result.ExitCode}";
                        item.Status = PackageUpgradeStatus.Failed;
                        item.StatusDetail = detail;
                        FailedCount++;
                        RecordAudit(item, "upgrade", "failed", result.ExitCode, stopwatch.ElapsedMilliseconds, detail);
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
            History.RefreshRetryAvailability();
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
    private void ToggleLogExpanded()
    {
        IsLogExpanded = !IsLogExpanded;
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
    private void ToggleOptionsPopup()
    {
        IsOptionsPopupOpen = !IsOptionsPopupOpen;
    }

    [RelayCommand]
    private async Task RunPostUpgradeAuditAsync()
    {
        if (!Security.IsConfigured)
        {
            return;
        }

        NavigateTo(AppPage.Security);
        await Security.RunAuditAsync();
    }

    [RelayCommand]
    private void ToggleTheme() => Settings.ToggleTheme();

    public void InitializeThemeState() => Settings.InitializeThemeAndAccent();

    public void SaveWindowPlacement(double width, double height, double left, double top, bool isMaximized)
    {
        _settingsStore.Update(s => s with
        {
            WindowWidth = width,
            WindowHeight = height,
            WindowLeft = left,
            WindowTop = top,
            IsWindowMaximized = isMaximized
        });
    }

    private void OnSecurityConfigPathChanged(string? path)
    {
        _settingsStore.Update(s => s with
        {
            SecurityAgentConfig = path,
            SecurityAgentMode = path is null ? "off" : "file"
        });
        OnPropertyChanged(nameof(ShowPostUpgradeAuditOffer));
    }

    private void OnSecurityAutomaticSelected()
    {
        _settingsStore.Update(s => s with { SecurityAgentConfig = null, SecurityAgentMode = "auto" });
        OnPropertyChanged(nameof(ShowPostUpgradeAuditOffer));
    }

    private void UpdateWingetCheck(string packageId, Func<WingetCheckItem, WingetCheckItem> change)
    {
        if (LastWingetCheck is not null)
        {
            SaveWingetCheck(LastWingetCheck.WithPackage(packageId, change));
        }
    }

    private void SaveWingetCheck(WingetCheck check)
    {
        LastWingetCheck = check;
        _wingetCheckStore?.Save(check);
    }
}
