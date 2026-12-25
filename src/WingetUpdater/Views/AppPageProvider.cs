using Wpf.Ui.Abstractions;

namespace WingetUpdater.Views;

/// <summary>
/// Provides shared page instances to WPF-UI <see cref="Wpf.Ui.Controls.NavigationView"/>
/// so switching pages preserves visual state and ongoing work.
/// </summary>
public sealed class AppPageProvider : INavigationViewPageProvider
{
    private readonly Dictionary<Type, object> _pages;

    public AppPageProvider(IEnumerable<object> pages)
    {
        _pages = pages.ToDictionary(p => p.GetType(), p => p);
    }

    public object? GetPage(Type pageType)
    {
        return _pages.TryGetValue(pageType, out var page) ? page : null;
    }
}
