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
    private readonly DispatcherTimer _backupTimer;
    private readonly DispatcherTimer _appUpdateTimer;
    private CancellationTokenSource? _appUpdateCts;
    private bool _isHomePageActive = true;
    private bool _isWatchingSystemTheme;

    public MainWindow()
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
            findingsStateStore: new FindingsStateStore(Path.Combine(dataFolder, FindingsStateStore.FileName)));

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
            if (_isHomePageActive && WindowState != WindowState.Minimized)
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
            if (_isHomePageActive && WindowState != WindowState.Minimized)
            {
                await _viewModel.Home.SampleTelemetryTickAsync();
            }
        };

        _backupTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(15)
        };
        _backupTimer.Tick += async (_, _) =>
        {
            await _viewModel.Home.RefreshBackupStatusAsync();
        };

        _appUpdateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromHours(24)
        };
        _appUpdateTimer.Tick += async (_, _) =>
        {
            await CheckForAppUpdatesSafelyAsync();
        };

        RestoreWindowPlacement(_viewModel.CurrentSettings);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        SizeChanged += MainWindow_SizeChanged;
        StateChanged += MainWindow_StateChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    public MainViewModel ViewModel => _viewModel;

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
        RootNavigation.Navigate(typeof(HomePage));
        _relativeTimeTimer.Start();
        _backupTimer.Start();
        _appUpdateTimer.Start();
        StartHomeTelemetry();

        // Load Security, Backup status, and delayed Self-Update check concurrently without delaying Updates refresh.
        _ = LoadSecuritySafelyAsync();
        _ = _viewModel.Home.RefreshBackupStatusAsync();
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
        if (WindowState == WindowState.Minimized || !_isHomePageActive)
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

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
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
            if (WindowState != WindowState.Minimized)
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
        _relativeTimeTimer.Stop();
        _backupTimer.Stop();
        _appUpdateTimer.Stop();
        _appUpdateCts?.Cancel();
        StopHomeTelemetry();
        _viewModel.Settings.TryScheduleAppUpdateOnExit();
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        _viewModel.Settings.FollowSystemThemeChanged -= UpdateSystemThemeWatch;
        if (_isWatchingSystemTheme)
        {
            SystemThemeWatcher.UnWatch(this);
            _isWatchingSystemTheme = false;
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
