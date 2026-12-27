using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views.Pages;

public partial class SettingsPage : Page
{
    public SettingsPage(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void BrowseConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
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
            await vm.Security.SetConfigPathAsync(dialog.FileName);
        }
    }

    private async void ClearConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            await vm.Security.SetConfigPathAsync(null);
        }
    }

    private void ImportPortableDataButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Vyberte složku s přenosnou verzí (settings-wpf.json / audit-log.jsonl)"
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        var firstAttempt = vm.Settings.ImportPortableData(dialog.FolderName, overwriteExisting: false);
        if (firstAttempt.Status == Services.PortableImportStatus.TargetAlreadyExistsRequiresConfirmation)
        {
            var confirm = MessageBox.Show(
                "V cílové složce dat už existuje nastavení nebo historie. Chcete existující soubory přepsat? Zdrojová složka zůstane beze změny.",
                "Přepsat existující data?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm == MessageBoxResult.Yes)
            {
                vm.Settings.ImportPortableData(dialog.FolderName, overwriteExisting: true);
            }
        }
    }
}
