namespace WingetUpdater.Models;

public enum FindingSeverity
{
    Important,
    Warning
}

public sealed record SecurityFinding(
    FindingSeverity Severity,
    string Title,
    string ActionText,
    string? Detail = null,
    string? DetailTooltip = null,
    bool HasUpdatesAction = false,
    string? SourceText = null)
{
    public bool IsImportant => Severity == FindingSeverity.Important;

    public bool IsWarning => Severity == FindingSeverity.Warning;

    public string SeverityText => Severity == FindingSeverity.Important ? "Důležité" : "Upozornění";

    public bool HasSource => !string.IsNullOrWhiteSpace(SourceText);

    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

public sealed record FindingsEvaluationResult(
    IReadOnlyList<SecurityFinding> Findings,
    IReadOnlyList<string> UnknownItems,
    string SummaryHeadline,
    string? SummaryReason,
    bool IsFullyClean)
{
    /// <summary>Programs whose installed version winget cannot determine: shown, but not a finding.</summary>
    public string? UnknownVersionsText { get; init; }

    public int FindingsCount => Findings.Count;

    public bool HasFindings => Findings.Count > 0;

    public bool HasUnknownItems => UnknownItems.Count > 0;

    public string UnknownSummaryText => UnknownItems.Count > 0
        ? $"Nezjištěno: {string.Join(", ", UnknownItems)}"
        : string.Empty;
}
