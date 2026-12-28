using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

/// <summary>Running in the background after sign-in: the one-time offer, the setting and kinds of notifications.</summary>
public sealed partial class BackgroundViewModel : ObservableObject
{
    private readonly AppSettingsStore _settingsStore;
    private readonly IAutoStartService? _autoStart;
    private bool _isEnabled;

    /// <param name="autoStart"><c>null</c> when the app is not installed.</param>
    public BackgroundViewModel(AppSettingsStore settingsStore, IAutoStartService? autoStart)
    {
        _settingsStore = settingsStore;
        _autoStart = autoStart;

        var settings = settingsStore.Current;
        _notifyFindings = settings.NotifyFindings;
        _notifyBackups = settings.NotifyBackups;
        _notifyUpdates = settings.NotifyUpdates;

        if (autoStart is not null)
        {
            Reconcile(autoStart, settings.RunInBackground);
        }
    }

    public event Action? EnabledChanged;

    public bool IsAvailable => _autoStart is not null;

    public bool IsUnavailable => !IsAvailable;

    public bool ShowOffer => IsAvailable && _settingsStore.Current.RunInBackground is null;

    /// <summary>Explains once why closing the window does not end the app.</summary>
    public bool NeedsTrayHint => !_settingsStore.Current.TrayHintShown;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_autoStart is null || (value == _isEnabled && !ShowOffer))
            {
                return;
            }

            bool changed = value ? _autoStart.TryRegister() : _autoStart.TryUnregister();
            ErrorMessage = changed ? null : "Nastavení spouštění po přihlášení se nepodařilo zapsat do registru.";
            if (changed)
            {
                _isEnabled = value;
                Store(value);
            }

            OnPropertyChanged();
            if (changed)
            {
                EnabledChanged?.Invoke();
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    private bool _notifyFindings;

    [ObservableProperty]
    private bool _notifyBackups;

    [ObservableProperty]
    private bool _notifyUpdates;

    public void MarkTrayHintShown() => _settingsStore.Update(s => s with { TrayHintShown = true });

    [RelayCommand]
    private void Enable() => IsEnabled = true;

    [RelayCommand]
    private void Decline() => IsEnabled = false;

    partial void OnNotifyFindingsChanged(bool value) => _settingsStore.Update(s => s with { NotifyFindings = value });

    partial void OnNotifyBackupsChanged(bool value) => _settingsStore.Update(s => s with { NotifyBackups = value });

    partial void OnNotifyUpdatesChanged(bool value) => _settingsStore.Update(s => s with { NotifyUpdates = value });

    // The setting and the registry entry can part ways: reinstallation, imported settings, entry removed by hand.
    private void Reconcile(IAutoStartService autoStart, bool? stored)
    {
        if (stored == false)
        {
            if (autoStart.IsRegistered)
            {
                autoStart.TryUnregister();
            }

            return;
        }

        _isEnabled = autoStart.IsRegistered && autoStart.TryRegister();
        bool? actual = _isEnabled ? true : null;
        if (stored != actual)
        {
            Store(actual);
        }
    }

    private void Store(bool? value)
    {
        _settingsStore.Update(s => s with { RunInBackground = value });
        OnPropertyChanged(nameof(ShowOffer));
    }
}
