using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;
using WingetUpdater.Views;
using WingetUpdater.Views.Pages;
using Wpf.Ui.Animations;
using Wpf.Ui.Controls;
using Xunit;
using static WingetUpdater.Tests.NavigationRedesignTests;

namespace WingetUpdater.Tests;

/// <summary>
/// NavigationView wraps pages in an outer scroll viewer with unlimited height unless the page
/// opts out; the page's own ScrollViewer then never scrolls and swallows the mouse wheel.
/// </summary>
public class PageScrollingTests
{
    [Fact]
    public void AllPages_FitNavigationViewHeight()
    {
        RunInNavigationView((navigation, pages) =>
        {
            foreach (var page in pages)
            {
                Show(navigation, page);
                Assert.True(
                    page.ActualHeight <= navigation.ActualHeight,
                    $"{page.GetType().Name}: {page.ActualHeight} > {navigation.ActualHeight}");
            }
        });
    }

    [Fact]
    public void SettingsPage_ShowsScrollBarAndScrollsWithMouseWheel()
    {
        RunInNavigationView((navigation, pages) =>
        {
            var page = pages.OfType<SettingsPage>().Single();
            Show(navigation, page);
            var viewer = Assert.IsType<ScrollViewer>(page.Content);

            Assert.True(viewer.ScrollableHeight > 0, "content does not overflow the viewport");
            Assert.Equal(Visibility.Visible, viewer.ComputedVerticalScrollBarVisibility);

            var target = (UIElement)viewer.Content;
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = UIElement.MouseWheelEvent
            });
            Pump();
            Assert.True(viewer.VerticalOffset > 0, "mouse wheel did not scroll");

            viewer.ScrollToEnd();
            Pump();
            Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset, 1);
        });
    }

    private static void RunInNavigationView(Action<NavigationView, IReadOnlyList<Page>> action)
    {
        WpfStaTestRunner.Run(() =>
        {
            var vm = new MainViewModel(
                new StubWingetService(),
                new InMemorySettingsService(),
                _ => { },
                new InMemoryAuditLogService(),
                new SecurityStatusService(isAdminProvider: () => false),
                applyAppearanceAction: (_, _) => { });
            Page[] pages =
            [
                new HomePage(vm.Home),
                new UpdatesPage(vm),
                new SecurityPage(vm.Security),
                new FindingsPage(vm.Findings),
                new HistoryPage(vm.History),
                new SettingsPage(vm),
                new AboutPage(vm.About)
            ];

            var navigation = new NavigationView { Transition = Transition.None };
            navigation.SetPageProviderService(new AppPageProvider(pages));
            var window = new Window
            {
                Content = navigation,
                Width = 900,
                Height = 340,
                Left = -5000,
                Top = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            try
            {
                window.Show();
                Pump();
                action(navigation, pages);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void Show(NavigationView navigation, Page page)
    {
        Assert.True(navigation.Navigate(page.GetType()), $"navigation to {page.GetType().Name} failed");
        for (int i = 0; i < 50 && !page.IsLoaded; i++)
        {
            Pump();
        }

        Pump();
        Assert.True(page.IsLoaded, $"{page.GetType().Name} was not loaded");
        navigation.UpdateLayout();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }
}
