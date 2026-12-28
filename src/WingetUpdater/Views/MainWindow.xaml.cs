using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using WingetUpdater.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WingetUpdater.Views;

public partial class MainWindow : FluentWindow
{
    private const double CompactPaneWidthThreshold = 1000.0;

    private readonly MainViewModel _viewModel;
    private readonly AppPageProvider _pageProvider;
    private readonly DispatcherTimer _relativeTimeTimer;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _backgroundTimer;
    private readonly BackgroundCoordinator _coordinator;
    private readonly TrayIcon _trayIcon;
    private CancellationTokenSource? _appUpdateCts;
    private bool _isHomePageActive = true;
    private bool _isWatchingSystemTheme;
    private bool _isExiting;
    private bool _skipUpdateOnExit;
    private bool _isReleased;
    private AppPage _startPage = AppPage.Home;

    public MainWindow(bool startInBackground = false)
    {
        InitializeComponent();

        var settingsService = new SettingsService();
        string dataFolder = Path.GetDirectoryName(settingsService.SettingsFilePath) ?? AppContext.BaseDirectory;

        _viewModel = new MainViewModel(
            new WingetService(),
            settingsService,
            auditLogService: new AuditLogService(),
            securityStatusService: new SecurityStatusService(),
            wingetCheckStore: new WingetCheckStore(Path.Combine(dataFolder, WingetCheckStore.FileName)),
            automaticConfigPathProvider: AutomaticConfigLocator.Find,
            findingsStateStore: new FindingsStateStore(Path.Combine(dataFolder, FindingsStateStore.FileName)),
            autoStartService: new AutoStartService(),
            restartService: new RestartService(),
            confirm: ConfirmRestart,
            lastBootProvider: () => RestartService.LastBootUtc);

        DataContext = _viewModel;

        _pageProvider = new AppPageProvider(
        [
            new HomePage(_viewModel.Home),
            new UpdatesPage(_viewModel),
            new SecurityPage(_viewModel.Security),
            new FindingsPage(_viewModel.Findings),
            new HistoryPage(_viewModel.History),
            new SettingsPage(_viewModel),
            new AboutPage(_viewModel.About)
        ]);

        RootNavigation.SetPageProviderService(_pageProvider);
        _viewModel.NavigationRequested += OnNavigationRequested;
        _viewModel.Settings.FollowSystemThemeChanged += UpdateSystemThemeWatch;
        ApplicationThemeManager.Changed += OnApplicationThemeChanged;

        _relativeTimeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _relativeTimeTimer.Tick += (_, _) =>
        {
            if (_isHomePageActive && IsOnScreen)
            {
                _viewModel.Home.RefreshRelativeTimes();
            }
        };

        _telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _telemetryTimer.Tick += async (_, _) =>
        {
            if (_isHomePageActive && IsOnScreen)
            {
                await _viewModel.Home.SampleTelemetryTickAsync();
            }
        };

        using (var iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream)
        {
            _trayIcon = new TrayIcon(iconStream);
        }

        _trayIcon.OpenRequested += ShowFromBackground;
        _trayIcon.CheckRequested += async () => await RunSafelyAsync(_coordinator!.CheckNowAsync);
        _trayIcon.ExitRequested += ExitApplication;
        _viewModel.Background.EnabledChanged += UpdateTrayIcon;
        UpdateTrayIcon();

        _coordinator = new BackgroundCoordinator(
            _viewModel,
            new BackgroundSchedule(DateTimeOffset.UtcNow, startInBackground),
            isWindowHidden: () => !IsVisible,
            notify: _trayIcon.Notify,
            exitForUpdate: ExitForUpdate);
        _backgroundTimer = new DispatcherTimer
        {
            Interval = BackgroundSchedule.TickInterval
        };
        _backgroundTimer.Tick += async (_, _) => await RunSafelyAsync(_coordinator.TickAsync);
        _backgroundTimer.Start();

        RestoreWindowPlacement(_viewModel.CurrentSettings);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        IsVisibleChanged += (_, _) => UpdateDisplayRefresh();
        SizeChanged += MainWindow_SizeChanged;
        StateChanged += MainWindow_StateChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    public MainViewModel ViewModel => _viewModel;

    private bool IsOnScreen => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>Shows the window from the notification area or when the app is started again.</summary>
    public void ShowFromBackground(AppPage? page = null)
    {
        if (_isExiting)
        {
            return;
        }

        if (page is not null)
        {
            // A window that was never shown opens its first page only once it is loaded.
            if (IsLoaded)
            {
                NavigateToPage(page.Value);
            }
            else
            {
                _startPage = page.Value;
            }
        }

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
        }

        Activate();
    }

    public void ExitApplication()
    {
        _isExiting = true;
        Application.Current.Shutdown();
    }

    /// <summary>Windows is signing out or shutting down: never keep the window open, never start replacing files.</summary>
    public void PrepareForSessionEnd()
    {
        _isExiting = true;
        _skipUpdateOnExit = true;
    }

    /// <summary>Stops timers and removes the icon. Safe to call repeatedly.</summary>
    public void ReleaseResources()
    {
        if (_isReleased)
        {
            return;
        }

        _isReleased = true;
        _relativeTimeTimer.Stop();
        _backgroundTimer.Stop();
        _appUpdateCts?.Cancel();
        StopHomeTelemetry();
        _trayIcon.Dispose();
    }

    // The updater is already waiting for this process to end.
    private void ExitForUpdate()
    {
        _skipUpdateOnExit = true;
        ReleaseResources();
        ExitApplication();
    }

    private void UpdateTrayIcon()
    {
        if (!_isReleased)
        {
            _trayIcon.IsVisible = _viewModel.Background.IsEnabled;
        }
    }

    private static bool ConfirmRestart(string question) =>
        System.Windows.MessageBox.Show(
            question,
            "Restart počítače",
            System.Windows.MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;

    private static async Task RunSafelyAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch
        {
            // Background work must never crash the application; it is repeated later.
        }
    }

    public void NavigateToPage(AppPage page)
    {
        Type targetType = page switch
        {
            AppPage.Home => typeof(HomePage),
            AppPage.Updates => typeof(UpdatesPage),
            AppPage.Security => typeof(SecurityPage),
            AppPage.Findings => typeof(FindingsPage),
            AppPage.History => typeof(HistoryPage),
            AppPage.Settings => typeof(SettingsPage),
            AppPage.About => typeof(AboutPage),
            _ => typeof(HomePage)
        };

        RootNavigation.Navigate(targetType);
    }

    private void OnNavigationRequested(AppPage page)
    {
        NavigateToPage(page);
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdatePaneResponsiveness(ActualWidth);
    }

    private void UpdatePaneResponsiveness(double width)
    {
        RootNavigation.IsPaneOpen = width >= CompactPaneWidthThreshold;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_viewModel.IsOptionsPopupOpen)
            {
                _viewModel.IsOptionsPopupOpen = false;
                e.Handled = true;
                return;
            }

            if (_viewModel.IsLogExpanded)
            {
                _viewModel.IsLogExpanded = false;
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!_viewModel.IsBusy)
            {
                _ = _viewModel.RefreshAsync();
                e.Handled = true;
            }

            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            AppPage? target = e.Key switch
            {
                Key.D1 or Key.NumPad1 => AppPage.Home,
                Key.D2 or Key.NumPad2 => AppPage.Updates,
                Key.D3 or Key.NumPad3 => AppPage.Security,
                Key.D4 or Key.NumPad4 => AppPage.Findings,
                Key.D5 or Key.NumPad5 => AppPage.History,
                Key.OemComma => AppPage.Settings,
                _ => null
            };

            if (target.HasValue)
            {
                NavigateToPage(target.Value);
                e.Handled = true;
            }
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSystemThemeWatch(_viewModel.Settings.FollowSystemTheme);
        _viewModel.InitializeThemeState();
        UpdatePaneResponsiveness(ActualWidth);
        NavigateToPage(_startPage);
        UpdateDisplayRefresh();
        _coordinator.MarkAllDone();

        // Load Security, Backup status, and delayed Self-Update check concurrently without delaying Updates refresh.
        _ = RunSafelyAsync(_coordinator.RefreshStatusAsync);
        _ = StartDelayedAppUpdateCheckAsync();
        await _viewModel.RefreshAsync();
    }

    private async Task StartDelayedAppUpdateCheckAsync()
    {
        if (!_viewModel.Settings.IsInstalledMode)
        {
            return;
        }

        _appUpdateCts?.Dispose();
        _appUpdateCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), _appUpdateCts.Token);
            await CheckForAppUpdatesSafelyAsync(_appUpdateCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Window closed before startup update check ran.
        }
    }

    private async Task CheckForAppUpdatesSafelyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _viewModel.Settings.CheckForAppUpdatesAsync(isManualCheck: false, cancellationToken);
        }
        catch
        {
            // Self-update check must never crash the application.
        }
    }

    private void StartHomeTelemetry()
    {
        if (!IsOnScreen || !_isHomePageActive)
        {
            return;
        }

        _viewModel.Home.StartTelemetry();
        _telemetryTimer.Start();
        _ = _viewModel.Home.SampleTelemetryTickAsync(forceDisks: true, forceProcesses: true);
    }

    private void StopHomeTelemetry()
    {
        _telemetryTimer.Stop();
        _viewModel.Home.StopTelemetry();
    }

    private void UpdateSystemThemeWatch(bool followSystem)
    {
        if (followSystem && !_isWatchingSystemTheme)
        {
            SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: false);
            _isWatchingSystemTheme = true;
        }
        else if (!followSystem && _isWatchingSystemTheme)
        {
            SystemThemeWatcher.UnWatch(this);
            _isWatchingSystemTheme = false;
        }
    }

    private void OnApplicationThemeChanged(ApplicationTheme currentApplicationTheme, Color systemAccent)
    {
        _viewModel.Settings.HandleSystemThemeChanged(currentApplicationTheme);
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e) => UpdateDisplayRefresh();

    /// <summary>Charts, measuring and relative times run only while somebody can see them.</summary>
    private void UpdateDisplayRefresh()
    {
        if (!IsOnScreen)
        {
            _relativeTimeTimer.Stop();
            StopHomeTelemetry();
        }
        else if (_isHomePageActive)
        {
            _viewModel.Home.RefreshRelativeTimes();
            _relativeTimeTimer.Start();
            StartHomeTelemetry();
        }
    }

    private async Task LoadSecuritySafelyAsync()
    {
        try
        {
            if ((_viewModel.Security.IsConfigured || _viewModel.Security.IsAutomaticMode) && !_viewModel.Security.IsLoading && !_viewModel.Security.IsAuditRunning)
            {
                await _viewModel.Security.RefreshAsync();
            }
        }
        catch
        {
            // Security refresh failure must never block or crash startup.
        }
    }

    private void RootNavigation_Navigated(NavigationView sender, NavigatedEventArgs args)
    {
        _isHomePageActive = args.Page is HomePage;

        if (_isHomePageActive)
        {
            _viewModel.Home.RefreshRelativeTimes();
            _ = _viewModel.Home.RefreshBackupStatusAsync();
            if (IsOnScreen)
            {
                _relativeTimeTimer.Start();
                StartHomeTelemetry();
            }
        }
        else
        {
            _relativeTimeTimer.Stop();
            StopHomeTelemetry();
        }

        if (args.Page is SecurityPage)
        {
            _ = LoadSecuritySafelyAsync();
        }
        else if (args.Page is FindingsPage)
        {
            _ = LoadSecuritySafelyAsync();
            _ = _viewModel.Home.RefreshBackupStatusAsync();
            _viewModel.Findings.Reevaluate();
        }
        else if (args.Page is HistoryPage)
        {
            _viewModel.History.Refresh();
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        SavePlacement();

        if (!_isExiting && _viewModel.Background.IsEnabled)
        {
            e.Cancel = true;
            Hide();
            if (_viewModel.Background.NeedsTrayHint)
            {
                _viewModel.Background.MarkTrayHintShown();
                _trayIcon.Notify(new AppNotification(
                    "Winget-Updater běží dál",
                    "Okno otevřete ikonou u hodin. Úplně ukončit jde pravým tlačítkem na ikonu a volbou Ukončit.",
                    AppPage.Home));
            }

            return;
        }

        _isExiting = true;
        ReleaseResources();
        if (!_skipUpdateOnExit)
        {
            _viewModel.Settings.TryScheduleAppUpdateOnExit();
        }

        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        _viewModel.Settings.FollowSystemThemeChanged -= UpdateSystemThemeWatch;
        if (_isWatchingSystemTheme)
        {
            SystemThemeWatcher.UnWatch(this);
            _isWatchingSystemTheme = false;
        }
    }

    private void SavePlacement()
    {
        // A window that was never shown has no position yet.
        if (!IsLoaded)
        {
            return;
        }

        bool isMaximized = WindowState == WindowState.Maximized;
        Rect bounds = isMaximized ? RestoreBounds : new Rect(Left, Top, Width, Height);

        if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
        {
            _viewModel.SaveWindowPlacement(bounds.Width, bounds.Height, bounds.Left, bounds.Top, isMaximized);
        }
    }

    private void RestoreWindowPlacement(AppSettings settings)
    {
        if (settings.WindowWidth is >= 820 and <= 4000)
        {
            Width = settings.WindowWidth.Value;
        }

        if (settings.WindowHeight is >= 560 and <= 3000)
        {
            Height = settings.WindowHeight.Value;
        }

        if (settings.WindowLeft is double left && settings.WindowTop is double top)
        {
            double virtualLeft = SystemParameters.VirtualScreenLeft;
            double virtualTop = SystemParameters.VirtualScreenTop;
            double virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            double virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

            bool isVisible = left + Width > virtualLeft + 60
                && left < virtualRight - 60
                && top + Height > virtualTop + 60
                && top < virtualBottom - 60;

            if (isVisible)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }

        if (settings.IsWindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }
}
