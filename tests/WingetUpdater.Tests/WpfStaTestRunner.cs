using System.Windows;
using System.Windows.Threading;
using WingetUpdater.Converters;
using WingetUpdater.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace WingetUpdater.Tests;

/// <summary>
/// Hosts a single shared STA Dispatcher with WPF-UI Application resources so multiple
/// XAML rendering tests in the same test process never collide on cross-thread Freezables.
/// </summary>
internal static class WpfStaTestRunner
{
    private static readonly object Sync = new();
    private static Dispatcher? _dispatcher;

    public static void Run(Action action)
    {
        EnsureStarted();

        Exception? captured = null;
        _dispatcher!.Invoke(() =>
        {
            var prevContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevContext);
            }
        });

        if (captured is not null)
        {
            throw captured;
        }
    }

    private static void EnsureStarted()
    {
        if (_dispatcher is not null)
        {
            return;
        }

        lock (Sync)
        {
            if (_dispatcher is not null)
            {
                return;
            }

            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                if (Application.Current is null)
                {
                    var app = new Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                    app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
                    app.Resources.MergedDictionaries.Add(new ControlsDictionary());
                    app.Resources["BoolToVis"] = new BoolToVisibilityConverter();
                    app.Resources["InverseBoolToVis"] = new BoolToVisibilityConverter { Invert = true };
                    app.Resources["StatusToBrush"] = new StatusToBrushConverter();
                    SettingsViewModel.ApplyDynamicBrushes(app.Resources, ApplicationTheme.Dark, "app");
                }

                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            ready.Wait();
        }
    }
}
