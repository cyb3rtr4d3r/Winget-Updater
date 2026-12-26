using System.Windows;
using System.Windows.Controls;
using WingetUpdater.Models;

namespace WingetUpdater.Views.Controls;

public partial class SecurityStateGlyph : UserControl
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State),
        typeof(SecurityStateKind),
        typeof(SecurityStateGlyph),
        new PropertyMetadata(SecurityStateKind.None));

    public SecurityStateGlyph()
    {
        InitializeComponent();
    }

    public SecurityStateKind State
    {
        get => (SecurityStateKind)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }
}
