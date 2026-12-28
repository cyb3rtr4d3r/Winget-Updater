namespace WingetUpdater.Models;

public enum FindingSeverity
{
    Important,
    Warning
}

/// <param name="Code">Stable code from <see cref="FindingCodes"/>, independent of the displayed text.</param>
public sealed record SecurityFinding(
    string Code,
    FindingSeverity Severity,
    string Title,
    string ActionText,
    string? Detail = null,
    string? DetailTooltip = null,
    bool HasUpdatesAction = false,
    string? SourceText = null)
{
    /// <inheritdoc cref="FindingState"/>
    public int? Level { get; init; }

    public IReadOnlyList<string>? Items { get; init; }

    public bool IsImportant => Severity == FindingSeverity.Important;

    public bool IsWarning => Severity == FindingSeverity.Warning;

    public string SeverityText => Severity == FindingSeverity.Important ? "Důležité" : "Upozornění";

    public bool HasSource => !string.IsNullOrWhiteSpace(SourceText);

    public bool HasRestartAction => Code == FindingCodes.RebootPending;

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

    /// <summary>Findings the user takes note of; not counted.</summary>
    public IReadOnlyList<AcceptedFinding> Accepted { get; init; } = [];

    /// <summary>Acknowledgements still in force, including those whose source is not available now.</summary>
    public IReadOnlyList<FindingAcknowledgement> Acknowledgements { get; init; } = [];

    public int FindingsCount => Findings.Count;

    public bool HasFindings => Findings.Count > 0;

    public bool HasUnknownItems => UnknownItems.Count > 0;

    public string UnknownSummaryText => UnknownItems.Count > 0
        ? $"Nezjištěno: {string.Join(", ", UnknownItems)}"
        : string.Empty;
}
