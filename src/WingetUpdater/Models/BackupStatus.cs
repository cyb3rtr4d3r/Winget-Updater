namespace WingetUpdater.Models;

public enum BackupJobResultKind
{
    Unknown,
    Success,
    Warning,
    Error,
    Running
}

public enum BackupSourceAvailability
{
    Available,
    LogMissing,
    LogEmpty,
    AccessDenied,
    Error
}

public sealed record BackupRawEvent(
    int EventId,
    int Level,
    DateTimeOffset TimeCreated,
    string Message);

public sealed record BackupJobStatus(
    string JobName,
    BackupJobResultKind LastRunResult,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? LastCompletedAt,
    string? WarningDetail = null,
    string? WarningDetailFull = null);

public sealed record BackupStatusSnapshot(
    string ToolName,
    BackupSourceAvailability Availability,
    IReadOnlyList<BackupJobStatus> Jobs,
    string? AvailabilityReason = null);
