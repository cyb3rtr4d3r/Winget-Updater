using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed partial class VeeamEventLogBackupSource : IBackupStatusSource
{
    public const string DefaultLogName = "Veeam Agent";
    public const int MaxEventsToRead = 500;
    public const int EventIdJobStarted = 110;
    public const int EventIdJobFinished = 190;
    public const int EventIdJobRetry = 191;

    private readonly string _logName;

    [GeneratedRegex(@"(?:Veeam\s+Agent|Backup\s+job|Job|Úloha)\s+'(?:(?:Backup\s+)?Job\s+)?([^']+)'", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JobNameSingleQuoteRegex();

    [GeneratedRegex(@"(?:Veeam\s+Agent|Backup\s+job|Job|Úloha)\s+""(?:(?:Backup\s+)?Job\s+)?([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JobNameDoubleQuoteRegex();

    public VeeamEventLogBackupSource(string logName = DefaultLogName)
    {
        _logName = logName;
    }

    public string ToolName => "Veeam Agent";

    public BackupStatusSnapshot ReadStatus()
    {
        try
        {
            var query = new EventLogQuery(_logName, PathType.LogName)
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            var rawEvents = new List<BackupRawEvent>();

            for (int i = 0; i < MaxEventsToRead; i++)
            {
                using EventRecord? record = reader.ReadEvent();
                if (record is null)
                {
                    break;
                }

                DateTimeOffset created = record.TimeCreated.HasValue
                    ? new DateTimeOffset(record.TimeCreated.Value.ToUniversalTime(), TimeSpan.Zero)
                    : DateTimeOffset.MinValue;

                string message = string.Empty;
                try
                {
                    message = record.FormatDescription() ?? string.Empty;
                }
                catch
                {
                    if (record.Properties is { Count: > 0 })
                    {
                        message = string.Join(" ", record.Properties.Select(p => p.Value?.ToString() ?? string.Empty));
                    }
                }

                rawEvents.Add(new BackupRawEvent(
                    record.Id,
                    record.Level ?? 4,
                    created,
                    message));
            }

            if (rawEvents.Count == 0)
            {
                return new BackupStatusSnapshot(
                    ToolName,
                    BackupSourceAvailability.LogEmpty,
                    [],
                    "Protokol zálohování je prázdný.");
            }

            return EvaluateEvents(rawEvents, ToolName);
        }
        catch (EventLogNotFoundException)
        {
            return new BackupStatusSnapshot(
                ToolName,
                BackupSourceAvailability.LogMissing,
                [],
                "Protokol Veeam Agent nebyl v systému nalezen.");
        }
        catch (UnauthorizedAccessException)
        {
            return new BackupStatusSnapshot(
                ToolName,
                BackupSourceAvailability.AccessDenied,
                [],
                "Chybí oprávnění ke čtení protokolu zálohování.");
        }
        catch (EventLogException ex)
        {
            return new BackupStatusSnapshot(
                ToolName,
                BackupSourceAvailability.Error,
                [],
                SecurityStatusService.TruncateText(ex.Message) ?? "Chyba při čtení protokolu zálohování.");
        }
        catch (Exception ex)
        {
            return new BackupStatusSnapshot(
                ToolName,
                BackupSourceAvailability.Error,
                [],
                SecurityStatusService.TruncateText(ex.Message) ?? "Chyba při čtení protokolu zálohování.");
        }
    }

    /// <summary>
    /// Pure evaluation of raw Veeam Agent events (independent of Windows Event Log API).
    /// </summary>
    public static BackupStatusSnapshot EvaluateEvents(
        IEnumerable<BackupRawEvent> events,
        string toolName = "Veeam Agent")
    {
        var relevant = events
            .Where(e => e.EventId is EventIdJobStarted or EventIdJobFinished)
            .OrderByDescending(e => e.TimeCreated)
            .ToList();

        if (relevant.Count == 0)
        {
            return new BackupStatusSnapshot(
                toolName,
                BackupSourceAvailability.LogEmpty,
                [],
                "V protokolu nebyly nalezeny žádné záznamy úloh.");
        }

        var grouped = relevant
            .GroupBy(e => ExtractJobName(e.Message), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        var jobs = new List<BackupJobStatus>();
        foreach (var group in grouped)
        {
            var latestStart = group.FirstOrDefault(e => e.EventId == EventIdJobStarted);
            var latestFinish = group.FirstOrDefault(e => e.EventId == EventIdJobFinished);

            // Completed = Information (4 or 0) or Warning (3). Errors (1 or 2) do NOT count as completed.
            var latestCompleted = group.FirstOrDefault(e =>
                e.EventId == EventIdJobFinished && IsCompletedLevel(e.Level));

            BackupJobResultKind lastRunResult;
            DateTimeOffset? lastRunAt;
            string? warningDetail = null;
            string? warningDetailFull = null;

            if (latestStart is not null && (latestFinish is null || latestStart.TimeCreated > latestFinish.TimeCreated))
            {
                lastRunResult = BackupJobResultKind.Running;
                lastRunAt = latestStart.TimeCreated;
            }
            else if (latestFinish is not null)
            {
                lastRunResult = MapFinishLevel(latestFinish.Level);
                lastRunAt = latestFinish.TimeCreated;

                if (lastRunResult == BackupJobResultKind.Warning)
                {
                    (warningDetail, warningDetailFull) = ExtractWarningDetail(latestFinish.Message);
                }
            }
            else
            {
                lastRunResult = BackupJobResultKind.Unknown;
                lastRunAt = null;
            }

            jobs.Add(new BackupJobStatus(
                JobName: group.Key,
                LastRunResult: lastRunResult,
                LastRunAt: lastRunAt,
                LastCompletedAt: latestCompleted?.TimeCreated,
                WarningDetail: warningDetail,
                WarningDetailFull: warningDetailFull));
        }

        return new BackupStatusSnapshot(toolName, BackupSourceAvailability.Available, jobs);
    }

    public static bool IsCompletedLevel(int level) => level is 0 or 3 or 4;

    public static BackupJobResultKind MapFinishLevel(int level) => level switch
    {
        1 or 2 => BackupJobResultKind.Error,
        3 => BackupJobResultKind.Warning,
        0 or 4 => BackupJobResultKind.Success,
        _ => BackupJobResultKind.Unknown
    };

    public static string ExtractJobName(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Záloha";
        }

        var single = JobNameSingleQuoteRegex().Match(message);
        if (single.Success)
        {
            return SecurityStatusService.TruncateText(single.Groups[1].Value, 80) ?? "Záloha";
        }

        var dbl = JobNameDoubleQuoteRegex().Match(message);
        if (dbl.Success)
        {
            return SecurityStatusService.TruncateText(dbl.Groups[1].Value, 80) ?? "Záloha";
        }

        return "Záloha";
    }

    public static (string? ShortDetail, string? FullDetail) ExtractWarningDetail(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return (null, null);
        }

        const string marker = "Job details:";
        int idx = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return (null, null);
        }

        string after = message[(idx + marker.Length)..].Trim();
        if (string.IsNullOrWhiteSpace(after))
        {
            return (null, null);
        }

        // Collapse newlines into single spaces for clean plain-text display
        string normalized = Regex.Replace(after, @"\s+", " ").Trim();
        string? truncated = SecurityStatusService.TruncateText(normalized, SecurityStatusService.MaxDisplayTextLength);
        return (truncated, normalized);
    }
}
