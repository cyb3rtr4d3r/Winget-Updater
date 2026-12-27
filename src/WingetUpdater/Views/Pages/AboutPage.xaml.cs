using System.Windows.Controls;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class AboutPage : Page
{
    public AboutPage(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
