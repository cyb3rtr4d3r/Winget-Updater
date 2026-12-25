using System.Windows.Controls;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class HistoryPage : Page
{
    public HistoryPage(HistoryViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
