using System.Windows.Controls;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class FindingsPage : Page
{
    public FindingsPage(FindingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
