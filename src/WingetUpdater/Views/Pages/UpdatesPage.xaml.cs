using System.Windows.Controls;
using System.Windows.Input;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class UpdatesPage : Page
{
    public UpdatesPage(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OptionsButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (OptionsPopup.IsOpen && DataContext is MainViewModel vm)
        {
            vm.IsOptionsPopupOpen = false;
            e.Handled = true;
        }
    }

    private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LogTextBox.ScrollToEnd();
    }
}
