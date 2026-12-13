using System.Windows;
using System.Windows.Controls;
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

        _viewModel = new MainViewModel(new WingetService());
        DataContext = _viewModel;

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _viewModel.InitializeThemeState();
        await _viewModel.RefreshAsync();
    }

    private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LogTextBox.ScrollToEnd();
    }
}
