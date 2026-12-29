using System.Globalization;
using WingetUpdater.Models;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Services;

/// <param name="Page">Page opened by clicking the notification.</param>
public sealed record AppNotification(string Title, string Text, AppPage Page);

/// <summary>Turns current findings into at most one notification.</summary>
public static class NotificationPlanner
{
    public const int MaxLines = 3;
    public static readonly TimeSpan RepeatAfter = TimeSpan.FromDays(7);
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromHours(1);

    /// <param name="findings">Without acknowledged findings.</param>
    /// <returns>The notification, if any, and the history to store.</returns>
    public static (AppNotification? Notification, IReadOnlyDictionary<string, DateTimeOffset> Notified) Plan(
        IEnumerable<SecurityFinding> findings,
        AppSettings settings,
        IReadOnlyDictionary<string, DateTimeOffset> notified,
        DateTimeOffset now)
    {
        var history = notified
            .Where(n => now - n.Value < RepeatAfter && n.Value <= now + ClockTolerance)
            .ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);

        var fresh = findings
            .Where(f => IsEnabled(f.Code, settings) && !history.ContainsKey(f.Code))
            .DistinctBy(f => f.Code)
            .ToList();
        foreach (var finding in fresh)
        {
            history[finding.Code] = now;
        }

        return (fresh.Count == 0 ? null : Compose(fresh), history);
    }

    // Only titles: a backup's detail may contain a network path.
    private static AppNotification Compose(List<SecurityFinding> findings)
    {
        var lines = findings.Take(MaxLines).Select(f => f.Title).ToList();
        if (findings.Count > MaxLines)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"a další: {findings.Count - MaxLines}"));
        }

        string code = findings[0].Code;
        string title = findings.Count > 1
            ? string.Create(CultureInfo.InvariantCulture, $"Nové nálezy: {findings.Count}")
            : code == FindingCodes.OutdatedPrograms ? "Dostupné aktualizace"
            : FindingCodes.IsBackup(code) ? "Zálohování vyžaduje pozornost"
            : "Nový nález";

        return new AppNotification(
            title,
            string.Join(Environment.NewLine, lines),
            findings.All(f => f.Code == FindingCodes.OutdatedPrograms) ? AppPage.Updates : AppPage.Findings);
    }

    private static bool IsEnabled(string code, AppSettings settings) =>
        code == FindingCodes.OutdatedPrograms ? settings.NotifyUpdates
        : FindingCodes.IsBackup(code) ? settings.NotifyBackups
        : settings.NotifyFindings;
}
