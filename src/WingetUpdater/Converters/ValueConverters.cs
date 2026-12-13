using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using WingetUpdater.Models;

namespace WingetUpdater.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PendingBrush = new(Color.FromRgb(130, 130, 130));
    private static readonly SolidColorBrush QueuedBrush = new(Color.FromRgb(100, 149, 237));
    private static readonly SolidColorBrush RunningBrush = new(Color.FromRgb(0, 120, 212));
    private static readonly SolidColorBrush SucceededBrush = new(Color.FromRgb(16, 124, 16));
    private static readonly SolidColorBrush FailedBrush = new(Color.FromRgb(196, 43, 28));
    private static readonly SolidColorBrush CancelledBrush = new(Color.FromRgb(193, 156, 0));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not PackageUpgradeStatus status)
        {
            return PendingBrush;
        }

        return status switch
        {
            PackageUpgradeStatus.Queued => QueuedBrush,
            PackageUpgradeStatus.Running => RunningBrush,
            PackageUpgradeStatus.Succeeded => SucceededBrush,
            PackageUpgradeStatus.Failed => FailedBrush,
            PackageUpgradeStatus.Cancelled => CancelledBrush,
            _ => PendingBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
