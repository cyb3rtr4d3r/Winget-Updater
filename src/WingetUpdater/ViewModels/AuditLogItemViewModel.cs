using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WingetUpdater.Models;

namespace WingetUpdater.ViewModels;

public sealed partial class AuditLogItemViewModel : ObservableObject
{
    private static readonly SolidColorBrush SucceededBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10)));
    private static readonly SolidColorBrush FailedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)));
    private static readonly SolidColorBrush CancelledBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC1, 0x9C, 0x00)));
    private static readonly SolidColorBrush NeutralBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)));

    private static readonly SolidColorBrush WpfBadgeBackground = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0x25, 0x63, 0xEB)));
    private static readonly SolidColorBrush WpfBadgeForeground = Freeze(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)));
    private static readonly SolidColorBrush TauriBadgeBackground = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0x93, 0x33, 0xEA)));
    private static readonly SolidColorBrush TauriBadgeForeground = Freeze(new SolidColorBrush(Color.FromRgb(0xA8, 0x55, 0xF7)));

    public AuditLogItemViewModel(AuditLogEntry entry, bool canRetry = false)
    {
        Entry = entry;
        _canRetry = canRetry;
    }

    public AuditLogEntry Entry { get; }

    [ObservableProperty]
    private bool _canRetry;

    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(Entry.ErrorMessage);

    public bool IsFailed => Status == "failed";

    public string LocalTimestampText => FormatTimestamp(Entry.Timestamp);

    public string Action => Entry.Action;

    public string ActionText => Entry.Action.ToLowerInvariant() switch
    {
        "upgrade" => "Aktualizace",
        "pin" => "Připnutí",
        "unpin" => "Odepnutí",
        "audit" => "Audit",
        "app-update" => "Samoaktualizace",
        _ => Entry.Action
    };

    public string PackageName
    {
        get
        {
            if (string.Equals(Entry.Action, "audit", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(Entry.PackageName)
                && string.IsNullOrWhiteSpace(Entry.PackageId))
            {
                return "Audit zařízení";
            }

            return string.IsNullOrWhiteSpace(Entry.PackageName) ? Entry.PackageId : Entry.PackageName;
        }
    }

    public string PackageId => Entry.PackageId;

    public string Source => Entry.Source;

    public string Variant => string.IsNullOrWhiteSpace(Entry.Variant) ? "wpf" : Entry.Variant.ToLowerInvariant();

    public Brush VariantBackground => Variant == "tauri" ? TauriBadgeBackground : WpfBadgeBackground;

    public Brush VariantForeground => Variant == "tauri" ? TauriBadgeForeground : WpfBadgeForeground;

    public string VersionChangeText
    {
        get
        {
            bool hasFrom = !string.IsNullOrWhiteSpace(Entry.FromVersion);
            bool hasTo = !string.IsNullOrWhiteSpace(Entry.ToVersion);

            if (hasFrom && hasTo)
            {
                return $"{Entry.FromVersion} → {Entry.ToVersion}";
            }

            if (hasFrom)
            {
                return Entry.FromVersion!;
            }

            if (hasTo)
            {
                return Entry.ToVersion!;
            }

            return "—";
        }
    }

    public string Status => Entry.Status.ToLowerInvariant();

    public string StatusText => Status switch
    {
        "succeeded" => "Úspěšné",
        "failed" => "Neúspěšné",
        "cancelled" => "Zrušené",
        _ => Entry.Status
    };

    public Brush StatusBrush => Status switch
    {
        "succeeded" => SucceededBrush,
        "failed" => FailedBrush,
        "cancelled" => CancelledBrush,
        _ => NeutralBrush
    };

    public string DurationText => Entry.DurationMs < 1000
        ? $"{Entry.DurationMs} ms"
        : string.Create(CultureInfo.InvariantCulture, $"{Entry.DurationMs / 1000.0:F1} s");

    public string? ErrorMessage => Entry.ErrorMessage;

    public string StatusToolTip => !string.IsNullOrWhiteSpace(Entry.ErrorMessage)
        ? $"{Entry.ErrorMessage} (kód {Entry.ExitCode})"
        : $"Exit kód: {Entry.ExitCode}";

    private static string FormatTimestamp(string rawTimestamp)
    {
        if (DateTimeOffset.TryParse(
            rawTimestamp,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dto))
        {
            return dto.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return rawTimestamp;
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
