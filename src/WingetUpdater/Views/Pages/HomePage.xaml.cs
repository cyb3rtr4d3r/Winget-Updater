using System.Windows.Controls;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class HomePage : Page
{
    public HomePage(HomeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
