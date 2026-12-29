using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WingetUpdater.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    public static readonly Color DarkPrimaryAccent = Color.FromRgb(0x35, 0xB8, 0xC9);   // #35B8C9
    public static readonly Color DarkSecondaryAccent = Color.FromRgb(0x2E, 0xA6, 0xB6); // #2EA6B6
    public static readonly Color DarkTertiaryAccent = Color.FromRgb(0x27, 0x92, 0xA1);  // #2792A1

    public static readonly Color LightPrimaryAccent = Color.FromRgb(0x0B, 0x7A, 0x8A);   // #0B7A8A
    public static readonly Color LightSecondaryAccent = Color.FromRgb(0x09, 0x69, 0x77); // #096977
    public static readonly Color LightTertiaryAccent = Color.FromRgb(0x07, 0x58, 0x64);  // #075864

    public static readonly Color DarkLowSpaceWarningColor = Color.FromRgb(0xE8, 0x9E, 0x25);  // #E89E25
    public static readonly Color LightLowSpaceWarningColor = Color.FromRgb(0x9A, 0x5B, 0x00); // #9A5B00 (>= 4.5:1 on white)

    public static readonly Color DarkFindingImportantColor = Color.FromRgb(0xFF, 0x7A, 0x7F);  // #FF7A7F (>= 4.5:1 on dark card)
    public static readonly Color LightFindingImportantColor = Color.FromRgb(0xB8, 0x1D, 0x24); // #B81D24 (>= 4.5:1 on white)

    private readonly AppSettingsStore _settingsStore;
    private readonly Action<ApplicationTheme, string> _applyAppearanceAction;
    private readonly IAppUpdateService? _appUpdateService;
    private readonly Func<bool> _isAnyWorkRunning;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Func<string> _targetDataDirectoryProvider;
    private readonly Action? _onDataImported;
    private bool _isApplyingAppearance;

    public event Action<bool>? FollowSystemThemeChanged;

    public event Action? BackupSettingsChanged;

    public SettingsViewModel(
        AppSettingsStore settingsStore,
        string appVersionText,
        Action<ApplicationTheme, string>? applyAppearanceAction = null,
        IAppUpdateService? appUpdateService = null,
        Func<bool>? isAnyWorkRunning = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        Func<string>? targetDataDirectoryProvider = null,
        Action? onDataImported = null)
    {
        _settingsStore = settingsStore;
        AppVersionText = appVersionText;
        _applyAppearanceAction = applyAppearanceAction ?? ApplyAppearanceDefault;
        _appUpdateService = appUpdateService;
        _isAnyWorkRunning = isAnyWorkRunning ?? (() => false);
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _targetDataDirectoryProvider = targetDataDirectoryProvider ?? (() => AppDataPaths.LocalAppDataFolder);
        _onDataImported = onDataImported;

        var current = _settingsStore.Current;
        _themePreference = string.IsNullOrWhiteSpace(current.ThemePreference) ? "System" : current.ThemePreference;
        _accentSource = AppSettings.NormalizeAccentSource(current.AccentSource);
        _isDarkTheme = string.Equals(_themePreference, "Dark", StringComparison.OrdinalIgnoreCase);
        _backupMode = AppSettings.NormalizeBackupMode(current.BackupMode);
        _backupMaxAgeDays = AppSettings.NormalizeBackupMaxAgeDays(current.BackupMaxAgeDays);
        _autoUpdateApp = current.AutoUpdateApp;

        IsInstalledMode = _appUpdateService?.IsInstalled ?? false;
        _appUpdateStatusText = IsInstalledMode
            ? "Zatím nezkontrolováno"
            : AppUpdateService.PortableStatusMessage;
    }

    public string AppVersionText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeDisplayText))]
    [NotifyPropertyChangedFor(nameof(FollowSystemTheme))]
    private string _themePreference;

    public bool FollowSystemTheme =>
        string.Equals(ThemePreference, "System", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeDisplayText))]
    private bool _isDarkTheme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppAccent))]
    [NotifyPropertyChangedFor(nameof(IsWindowsAccent))]
    [NotifyPropertyChangedFor(nameof(AccentSourceDisplayText))]
    private string _accentSource;

    public bool IsAppAccent => string.Equals(AccentSource, "app", StringComparison.OrdinalIgnoreCase);

    public bool IsWindowsAccent => string.Equals(AccentSource, "windows", StringComparison.OrdinalIgnoreCase);

    public string ThemeDisplayText => IsDarkTheme ? "Tmavý motiv" : "Světlý motiv";

    public string AccentSourceDisplayText => IsWindowsAccent ? "Podle Windows" : "Vlastní tyrkysová";

    // --- Backup settings (F7.7) ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBackupModeAuto))]
    [NotifyPropertyChangedFor(nameof(IsBackupModeExternal))]
    [NotifyPropertyChangedFor(nameof(IsBackupModeOff))]
    [NotifyPropertyChangedFor(nameof(BackupModeDisplayText))]
    private string _backupMode;

    [ObservableProperty]
    private int _backupMaxAgeDays;

    public bool IsBackupModeAuto => string.Equals(BackupMode, "auto", StringComparison.Ordinal);
    public bool IsBackupModeExternal => string.Equals(BackupMode, "external", StringComparison.Ordinal);
    public bool IsBackupModeOff => string.Equals(BackupMode, "off", StringComparison.Ordinal);

    public string BackupModeDisplayText => BackupMode switch
    {
        "external" => "Zálohuje se mimo tento počítač",
        "off" => "Nesledovat",
        _ => "Automaticky"
    };

    // --- Self-Update (F6.4–F6.9) ---
    public bool IsInstalledMode { get; }

    public bool IsPortableMode => !IsInstalledMode;

    [ObservableProperty]
    private bool _autoUpdateApp = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheckForAppUpdates))]
    private bool _isCheckingAppUpdate;

    [ObservableProperty]
    private string _appUpdateStatusText = AppUpdateService.PortableStatusMessage;

    [ObservableProperty]
    private string _appUpdateLastCheckedText = "Zatím nezkontrolováno";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAppUpdateWarning))]
    private string? _appUpdateWarningMessage;

    public bool HasAppUpdateWarning => !string.IsNullOrWhiteSpace(AppUpdateWarningMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadyAppUpdate))]
    [NotifyPropertyChangedFor(nameof(ReadyAppUpdateBannerText))]
    [NotifyPropertyChangedFor(nameof(CanRestartAndApplyAppUpdate))]
    private string? _readyAppUpdateVersion;

    public bool HasReadyAppUpdate => !string.IsNullOrWhiteSpace(ReadyAppUpdateVersion);

    public string ReadyAppUpdateBannerText => HasReadyAppUpdate
        ? $"Nová verze {ReadyAppUpdateVersion} je připravená"
        : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvailableAppUpdateToDownload))]
    [NotifyPropertyChangedFor(nameof(AvailableAppUpdateText))]
    private string? _availableAppUpdateVersion;

    public bool HasAvailableAppUpdateToDownload =>
        !string.IsNullOrWhiteSpace(AvailableAppUpdateVersion) && !HasReadyAppUpdate;

    public string AvailableAppUpdateText => HasAvailableAppUpdateToDownload
        ? $"Je dostupná nová verze {AvailableAppUpdateVersion}"
        : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortableImportMessage))]
    private string? _portableImportMessage;

    public bool HasPortableImportMessage => !string.IsNullOrWhiteSpace(PortableImportMessage);

    public bool CanCheckForAppUpdates => IsInstalledMode && !IsCheckingAppUpdate;

    public bool CanRestartAndApplyAppUpdate => HasReadyAppUpdate && !_isAnyWorkRunning();

    public string TargetDataDirectory => _targetDataDirectoryProvider();

    partial void OnAutoUpdateAppChanged(bool value)
    {
        if (_settingsStore.Current.AutoUpdateApp != value)
        {
            _settingsStore.Update(s => s with { AutoUpdateApp = value });
        }
    }

    public void NotifyWorkRunningChanged()
    {
        OnPropertyChanged(nameof(CanRestartAndApplyAppUpdate));
        RestartAndApplyAppUpdateCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanCheckForAppUpdates))]
    public async Task CheckForAppUpdatesManualAsync()
    {
        await CheckForAppUpdatesAsync(isManualCheck: true);
    }

    public async Task CheckForAppUpdatesAsync(bool isManualCheck, CancellationToken cancellationToken = default)
    {
        if (!IsInstalledMode || _appUpdateService is null)
        {
            AppUpdateStatusText = AppUpdateService.PortableStatusMessage;
            return;
        }

        if (IsCheckingAppUpdate)
        {
            return;
        }

        IsCheckingAppUpdate = true;
        CheckForAppUpdatesManualCommand.NotifyCanExecuteChanged();
        try
        {
            var result = await _appUpdateService.CheckForUpdatesAsync(
                autoDownload: AutoUpdateApp,
                isManualCheck: isManualCheck,
                cancellationToken: cancellationToken);

            AppUpdateLastCheckedText = SecurityViewModel.FormatLocalDateTime(_utcNowProvider());

            switch (result.Status)
            {
                case AppUpdateCheckStatus.UpToDate:
                    AppUpdateWarningMessage = null;
                    AvailableAppUpdateVersion = null;
                    AppUpdateStatusText = result.Message;
                    break;

                case AppUpdateCheckStatus.UpdateAvailableNotDownloaded:
                    AppUpdateWarningMessage = null;
                    AvailableAppUpdateVersion = result.TargetVersion;
                    AppUpdateStatusText = result.Message;
                    break;

                case AppUpdateCheckStatus.UpdateReadyToInstall:
                    AppUpdateWarningMessage = null;
                    AvailableAppUpdateVersion = null;
                    ReadyAppUpdateVersion = result.TargetVersion;
                    AppUpdateStatusText = result.Message;
                    break;

                case AppUpdateCheckStatus.UnsignedOrInvalidSignature:
                    AppUpdateWarningMessage = result.Message;
                    AppUpdateStatusText = result.Message;
                    break;

                case AppUpdateCheckStatus.NetworkError:
                    if (!result.IsSilentFailure)
                    {
                        AppUpdateStatusText = result.Message;
                    }
                    break;

                default:
                    AppUpdateStatusText = result.Message;
                    break;
            }
        }
        finally
        {
            IsCheckingAppUpdate = false;
            CheckForAppUpdatesManualCommand.NotifyCanExecuteChanged();
            RestartAndApplyAppUpdateCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    public async Task DownloadAppUpdateAsync()
    {
        if (!IsInstalledMode || _appUpdateService is null || IsCheckingAppUpdate)
        {
            return;
        }

        IsCheckingAppUpdate = true;
        CheckForAppUpdatesManualCommand.NotifyCanExecuteChanged();
        try
        {
            var result = await _appUpdateService.DownloadAvailableUpdateAsync();
            if (result.Status == AppUpdateCheckStatus.UpdateReadyToInstall)
            {
                AvailableAppUpdateVersion = null;
                ReadyAppUpdateVersion = result.TargetVersion;
                AppUpdateStatusText = result.Message;
                AppUpdateWarningMessage = null;
            }
            else
            {
                AppUpdateStatusText = result.Message;
            }
        }
        finally
        {
            IsCheckingAppUpdate = false;
            CheckForAppUpdatesManualCommand.NotifyCanExecuteChanged();
            RestartAndApplyAppUpdateCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestartAndApplyAppUpdate))]
    public void RestartAndApplyAppUpdate()
    {
        if (_appUpdateService is null)
        {
            return;
        }

        if (_isAnyWorkRunning())
        {
            AppUpdateStatusText = "Aktualizace proběhne po dokončení běžící operace.";
            return;
        }

        _appUpdateService.TryApplyUpdateAndRestart(_isAnyWorkRunning);
    }

    public bool TryScheduleAppUpdateOnExit()
    {
        if (_appUpdateService is null || !HasReadyAppUpdate)
        {
            return false;
        }

        return _appUpdateService.TryScheduleApplyOnExit(_isAnyWorkRunning);
    }

    /// <summary>Replaces the version while the window is hidden. On success the caller must close the app.</summary>
    public bool TryScheduleAppUpdateInBackground()
    {
        if (_appUpdateService is null || !HasReadyAppUpdate)
        {
            return false;
        }

        try
        {
            return _appUpdateService.TryScheduleApplyAndRestart(_isAnyWorkRunning, [Program.BackgroundArgument]);
        }
        catch (Exception ex)
        {
            AppUpdateStatusText = SecurityStatusService.TruncateText(ex.Message) ?? "Aktualizaci se nepodařilo spustit.";
            return false;
        }
    }

    public PortableImportResult ImportPortableData(string sourceDirectory, bool overwriteExisting)
    {
        var result = PortableDataImporter.Import(sourceDirectory, _targetDataDirectoryProvider(), overwriteExisting);
        PortableImportMessage = result.SettingsCopied
            ? $"{result.Message} Restartujte aplikaci, do té doby se další změny nastavení neukládají."
            : result.Message;
        if (result.SettingsCopied)
        {
            _settingsStore.SuspendSaving();
        }

        if (result.Status == PortableImportStatus.Succeeded)
        {
            _onDataImported?.Invoke();
        }

        return result;
    }

    [RelayCommand]
    public void SetBackupMode(string? mode)
    {
        string normalized = AppSettings.NormalizeBackupMode(mode);
        if (string.Equals(BackupMode, normalized, StringComparison.Ordinal))
        {
            return;
        }

        BackupMode = normalized;
        _settingsStore.Update(s => s with { BackupMode = normalized });
        BackupSettingsChanged?.Invoke();
    }

    partial void OnBackupMaxAgeDaysChanged(int value)
    {
        int normalized = AppSettings.NormalizeBackupMaxAgeDays(value);
        if (normalized != value)
        {
            BackupMaxAgeDays = normalized;
            return;
        }

        if (_settingsStore.Current.BackupMaxAgeDays != normalized)
        {
            _settingsStore.Update(s => s with { BackupMaxAgeDays = normalized });
            BackupSettingsChanged?.Invoke();
        }
    }

    public void InitializeThemeAndAccent()
    {
        ApplicationTheme effectiveTheme;
        if (string.Equals(ThemePreference, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            effectiveTheme = ApplicationTheme.Dark;
            IsDarkTheme = true;
        }
        else if (string.Equals(ThemePreference, "Light", StringComparison.OrdinalIgnoreCase))
        {
            effectiveTheme = ApplicationTheme.Light;
            IsDarkTheme = false;
        }
        else
        {
            effectiveTheme = ApplicationThemeManager.GetAppTheme();
            if (effectiveTheme == ApplicationTheme.Unknown)
            {
                effectiveTheme = ApplicationTheme.Dark;
            }
            IsDarkTheme = effectiveTheme == ApplicationTheme.Dark;
        }

        InvokeApplyAppearance(effectiveTheme, AccentSource);
    }

    public void HandleSystemThemeChanged(ApplicationTheme? changedTheme = null)
    {
        if (_isApplyingAppearance || !FollowSystemTheme)
        {
            return;
        }

        var current = changedTheme ?? ApplicationThemeManager.GetAppTheme();
        if (current == ApplicationTheme.Unknown)
        {
            current = ApplicationTheme.Dark;
        }

        IsDarkTheme = current == ApplicationTheme.Dark;
        InvokeApplyAppearance(current, AccentSource);
    }

    [RelayCommand]
    public void ToggleTheme()
    {
        bool wasFollowingSystem = FollowSystemTheme;
        IsDarkTheme = !IsDarkTheme;
        ThemePreference = IsDarkTheme ? "Dark" : "Light";

        var targetTheme = IsDarkTheme ? ApplicationTheme.Dark : ApplicationTheme.Light;
        InvokeApplyAppearance(targetTheme, AccentSource);

        _settingsStore.Update(s => s with { ThemePreference = ThemePreference });
        if (wasFollowingSystem)
        {
            FollowSystemThemeChanged?.Invoke(false);
        }
    }

    [RelayCommand]
    public void SetAccentSource(string? source)
    {
        string normalized = AppSettings.NormalizeAccentSource(source);
        if (string.Equals(AccentSource, normalized, StringComparison.Ordinal))
        {
            return;
        }

        AccentSource = normalized;
        var targetTheme = IsDarkTheme ? ApplicationTheme.Dark : ApplicationTheme.Light;
        InvokeApplyAppearance(targetTheme, AccentSource);

        _settingsStore.Update(s => s with { AccentSource = normalized });
    }

    private void InvokeApplyAppearance(ApplicationTheme theme, string accentSource)
    {
        if (_isApplyingAppearance)
        {
            return;
        }

        _isApplyingAppearance = true;
        try
        {
            _applyAppearanceAction(theme, accentSource);
        }
        finally
        {
            _isApplyingAppearance = false;
        }
    }

    public static Color GetSecurityTurquoiseColor(ApplicationTheme theme) =>
        theme == ApplicationTheme.Light ? LightPrimaryAccent : DarkPrimaryAccent;

    public static Color GetLowSpaceWarningColor(ApplicationTheme theme) =>
        theme == ApplicationTheme.Light ? LightLowSpaceWarningColor : DarkLowSpaceWarningColor;

    public static Color GetFindingImportantColor(ApplicationTheme theme) =>
        theme == ApplicationTheme.Light ? LightFindingImportantColor : DarkFindingImportantColor;

    public static void ApplyAppearanceDefault(ApplicationTheme theme, string accentSource)
    {
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: false);

        if (string.Equals(accentSource, "windows", StringComparison.OrdinalIgnoreCase))
        {
            ApplicationAccentColorManager.ApplySystemAccent();
        }
        else if (theme == ApplicationTheme.Light)
        {
            ApplicationAccentColorManager.Apply(
                LightPrimaryAccent,
                LightPrimaryAccent,
                LightSecondaryAccent,
                LightTertiaryAccent);
        }
        else
        {
            ApplicationAccentColorManager.Apply(
                DarkPrimaryAccent,
                DarkPrimaryAccent,
                DarkSecondaryAccent,
                DarkTertiaryAccent);
        }

        var resources = System.Windows.Application.Current?.Resources;
        if (resources is not null)
        {
            ApplyDynamicBrushes(resources, theme, accentSource);
        }
    }

    public static void ApplyDynamicBrushes(
        System.Windows.ResourceDictionary resources,
        ApplicationTheme theme,
        string accentSource,
        Color? windowsPrimaryOverride = null,
        Color? windowsSecondaryOverride = null)
    {
        Color secTurquoise = GetSecurityTurquoiseColor(theme);
        Color secOnFill = theme == ApplicationTheme.Light
            ? Colors.White
            : Color.FromRgb(0x06, 0x20, 0x25);
        Color lowSpaceWarning = GetLowSpaceWarningColor(theme);
        Color findingImportant = GetFindingImportantColor(theme);

        Color primary;
        Color secondary;
        if (string.Equals(accentSource, "windows", StringComparison.OrdinalIgnoreCase))
        {
            primary = windowsPrimaryOverride ?? ApplicationAccentColorManager.PrimaryAccent;
            secondary = windowsSecondaryOverride ?? ApplicationAccentColorManager.SecondaryAccent;
        }
        else if (theme == ApplicationTheme.Light)
        {
            primary = LightPrimaryAccent;
            secondary = LightSecondaryAccent;
        }
        else
        {
            primary = DarkPrimaryAccent;
            secondary = DarkSecondaryAccent;
        }

        static SolidColorBrush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        var primaryBrush = Frozen(primary);
        var secondaryBrush = Frozen(secondary);

        resources["AppAccentBrush"] = primaryBrush;
        resources["ProgressBarForeground"] = primaryBrush;
        resources["ProgressRingForegroundThemeBrush"] = primaryBrush;
        resources["RadioButtonOuterEllipseCheckedStroke"] = primaryBrush;
        resources["RadioButtonOuterEllipseCheckedStrokePointerOver"] = secondaryBrush;
        if (string.Equals(accentSource, "windows", StringComparison.OrdinalIgnoreCase))
        {
            resources.Remove("NavigationViewSelectionIndicatorForeground");
        }
        else
        {
            resources["NavigationViewSelectionIndicatorForeground"] = primaryBrush;
        }
        resources["SecurityTurquoiseBrush"] = Frozen(secTurquoise);
        resources["SecurityTurquoiseOnFillBrush"] = Frozen(secOnFill);
        resources["LowSpaceWarningBrush"] = Frozen(lowSpaceWarning);
        resources["FindingImportantBrush"] = Frozen(findingImportant);
    }

    public static double ComputeContrastRatio(Color foreground, Color background)
    {
        double l1 = RelativeLuminance(foreground);
        double l2 = RelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
