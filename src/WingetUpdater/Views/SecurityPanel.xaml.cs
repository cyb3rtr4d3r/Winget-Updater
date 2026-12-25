using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views;

public partial class SecurityPanel : UserControl
{
    public SecurityPanel()
    {
        InitializeComponent();
    }

    public event EventHandler? CloseRequested;

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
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

    private async void ClearConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SecurityViewModel vm)
        {
            await vm.SetConfigPathAsync(null);
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
