using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class SecurityPage : Page
{
    public SecurityPage(SecurityViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void BrowseConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SecurityViewModel vm)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Vyberte konfigurační soubor gui.json",
            Filter = "JSON soubory (*.json)|*.json|Všechny soubory (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            await vm.SetConfigPathAsync(dialog.FileName);
        }
    }
}
