namespace WingetUpdater.Models;

public sealed record SecurityAgentConfig
{
    public int? Schema { get; init; }
    public string? TaskName { get; init; }
    public string? StatusFile { get; init; }
    public string? PortalUrl { get; init; }
}

public enum SecurityLoadStatus
{
    Ok,
    Missing,
    UnsupportedSchema,
    Invalid
}

public sealed record SecurityConfigLoadResult(
    SecurityLoadStatus Status,
    SecurityAgentConfig? Config,
    string? ErrorMessage = null);

public sealed record SecurityStatusLoadResult(
    SecurityLoadStatus Status,
    SecurityStatus? Data,
    string? ErrorMessage = null);

public sealed record SecurityTaskRunResult(
    bool Started,
    int ExitCode,
    string? ErrorMessage = null);
