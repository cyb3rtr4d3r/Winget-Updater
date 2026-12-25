using System.Windows.Controls;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class UpdatesPage : Page
{
    public UpdatesPage(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LogTextBox.ScrollToEnd();
    }
}
