using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WingetUpdater.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        SystemThemeWatcher.Watch(this);

        _viewModel = new MainViewModel(new WingetService(), new SettingsService(), auditLogService: new AuditLogService());
        DataContext = _viewModel;

        RestoreWindowPlacement(_viewModel.CurrentSettings);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.ShowHistory)
        {
            _viewModel.CloseHistoryCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _viewModel.InitializeThemeState();
        await _viewModel.RefreshAsync();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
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

    private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LogTextBox.ScrollToEnd();
    }
}
