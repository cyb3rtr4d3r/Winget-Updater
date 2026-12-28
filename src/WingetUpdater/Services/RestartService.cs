using System.Diagnostics;
using System.IO;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IRestartService
{
    void Restart();
}

public sealed class RestartService : IRestartService
{
    /// <summary>Without <c>/f</c>: programs with unsaved work can still stop the restart.</summary>
    public const string Arguments = "/r /t 0";

    public static string ExecutablePath => Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    public static DateTimeOffset LastBootUtc => DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    public void Restart()
    {
        using var process = Process.Start(new ProcessStartInfo(ExecutablePath, Arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }
}

public enum ReminderDecision
{
    Wait,
    Remind,
    Drop
}

/// <summary>Reminders of a pending restart. The app never restarts the computer by itself.</summary>
public static class RestartReminders
{
    public static readonly TimeOnly RemindTime = new(20, 0);
    private static readonly TimeSpan MaxAhead = TimeSpan.FromDays(2);

    public static DateTimeOffset GetTime(DateTimeOffset now, TimeZoneInfo zone, int daysAhead)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).AddDays(daysAhead);
        var local = day.ToDateTime(RemindTime);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public static bool CanRemindToday(DateTimeOffset now, TimeZoneInfo zone) => now < GetTime(now, zone, 0);

    /// <param name="stillPending"><c>null</c> when it is not known now.</param>
    public static ReminderDecision Decide(RestartReminder reminder, DateTimeOffset now, DateTimeOffset? lastBoot, bool? stillPending)
    {
        // Restarted meanwhile, resolved, or set with a wrong clock
        if (lastBoot > reminder.SetAt || stillPending == false || reminder.RemindAt - now > MaxAhead)
        {
            return ReminderDecision.Drop;
        }

        return now >= reminder.RemindAt ? ReminderDecision.Remind : ReminderDecision.Wait;
    }
}
