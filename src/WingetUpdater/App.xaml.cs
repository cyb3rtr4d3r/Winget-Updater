using System.Windows;
using WingetUpdater.Services;
using WingetUpdater.Views;

namespace WingetUpdater;

public partial class App(SingleInstance instance, bool startInBackground) : Application
{
    private MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        _window = new MainWindow(startInBackground);
        MainWindow = _window;

        if (startInBackground && !_window.ViewModel.Background.IsEnabled)
        {
            // Turned off meanwhile.
            _window.ExitApplication();
            return;
        }

        instance.Listen(() => Dispatcher.BeginInvoke(() => _window.ShowFromBackground()));
        if (!startInBackground)
        {
            _window.Show();
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _window?.PrepareForSessionEnd();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _window?.ReleaseResources();
        base.OnExit(e);
    }
}
