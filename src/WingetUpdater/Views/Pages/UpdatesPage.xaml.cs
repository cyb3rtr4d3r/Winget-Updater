using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class UpdatesPage : Page
{
    public UpdatesPage(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        OptionsPopup.CustomPopupPlacementCallback = PlaceOptionsPopupRightAligned;
    }

    private static CustomPopupPlacement[] PlaceOptionsPopupRightAligned(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        double x = targetSize.Width - popupSize.Width;
        double y = targetSize.Height + 4;
        return [new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Horizontal)];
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
