using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly IAuditLogService _auditLogService;
    private readonly Func<string, bool> _isPackageCurrentlyAvailable;
    private readonly Func<string, Task> _retryPackageAsync;
    private readonly Func<bool> _isBusy;
    private readonly Action<string> _reportStatus;
    private readonly object _entriesLock = new();

    public HistoryViewModel(
        IAuditLogService auditLogService,
        Func<string, bool> isPackageCurrentlyAvailable,
        Func<string, Task> retryPackageAsync,
        Action<string>? reportStatus = null,
        Func<bool>? isBusy = null)
    {
        _auditLogService = auditLogService;
        _isPackageCurrentlyAvailable = isPackageCurrentlyAvailable;
        _retryPackageAsync = retryPackageAsync;
        _reportStatus = reportStatus ?? (_ => { });
        _isBusy = isBusy ?? (() => false);

        BindingOperations.EnableCollectionSynchronization(Entries, _entriesLock);
        FilteredView = CollectionViewSource.GetDefaultView(Entries);
        FilteredView.Filter = FilterEntry;
    }

    public ObservableCollection<AuditLogItemViewModel> Entries { get; } = [];

    public ICollectionView FilteredView { get; }

    public IReadOnlyList<AuditLogItemViewModel> RecentEntries => Entries.Take(4).ToList();

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnlyErrors))]
    private string _statusFilter = "all";

    public bool OnlyErrors
    {
        get => string.Equals(StatusFilter, "failed", StringComparison.OrdinalIgnoreCase);
        set => StatusFilter = value ? "failed" : "all";
    }

    public int TotalCount => Entries.Count;

    public bool IsEmpty => !FilteredView.Cast<object>().Any();

    public string AuditLogFilePath => _auditLogService.ActiveLogFilePath;

    partial void OnSearchTextChanged(string value)
    {
        FilteredView.Refresh();
        OnPropertyChanged(nameof(IsEmpty));
    }

    partial void OnStatusFilterChanged(string value)
    {
        FilteredView.Refresh();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private bool FilterEntry(object obj)
    {
        if (obj is not AuditLogItemViewModel item)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(StatusFilter)
            && !string.Equals(StatusFilter, "all", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Status, StatusFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        string query = SearchText.Trim();
        return item.PackageName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.PackageId.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ActionText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Variant.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.ErrorMessage?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    [RelayCommand]
    public void Refresh()
    {
        var entries = _auditLogService.ReadEntries();
        lock (_entriesLock)
        {
            Entries.Clear();
            foreach (var entry in entries)
            {
                bool canRetry = ComputeCanRetry(entry.Action, entry.Status, entry.PackageId);
                Entries.Add(new AuditLogItemViewModel(entry, canRetry));
            }
        }

        RefreshViewSafely();
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(AuditLogFilePath));
        OnPropertyChanged(nameof(RecentEntries));
        RetryEntryCommand.NotifyCanExecuteChanged();
    }

    private void RefreshViewSafely()
    {
        if (FilteredView is System.Windows.Threading.DispatcherObject dispatcherObject
            && !dispatcherObject.CheckAccess())
        {
            if (!dispatcherObject.Dispatcher.HasShutdownStarted
                && !dispatcherObject.Dispatcher.HasShutdownFinished)
            {
                dispatcherObject.Dispatcher.BeginInvoke(() =>
                {
                    FilteredView.Refresh();
                    OnPropertyChanged(nameof(IsEmpty));
                });
            }
            return;
        }

        FilteredView.Refresh();
        OnPropertyChanged(nameof(IsEmpty));
    }

    public void RefreshRetryAvailability()
    {
        foreach (var item in Entries)
        {
            item.CanRetry = ComputeCanRetry(item.Action, item.Status, item.PackageId);
        }

        RetryEntryCommand.NotifyCanExecuteChanged();
    }

    public void NotifyBusyStateChanged()
    {
        RetryEntryCommand.NotifyCanExecuteChanged();
    }

    private bool CanExecuteRetryEntry(AuditLogItemViewModel? item) =>
        item is { CanRetry: true } && !_isBusy();

    [RelayCommand(CanExecute = nameof(CanExecuteRetryEntry))]
    private async Task RetryEntryAsync(AuditLogItemViewModel? item)
    {
        if (!CanExecuteRetryEntry(item) || string.IsNullOrWhiteSpace(item!.PackageId))
        {
            return;
        }

        await _retryPackageAsync(item.PackageId);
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
            _reportStatus($"Nepodařilo se otevřít soubor logu: {ex.Message}");
        }
    }

    private bool ComputeCanRetry(string action, string status, string packageId)
    {
        return string.Equals(action, "upgrade", StringComparison.OrdinalIgnoreCase)
            && string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(packageId)
            && _isPackageCurrentlyAvailable(packageId);
    }
}
