using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WingetUpdater.Models;

/// <summary>
/// The substance of a finding: what must not get worse while it is acknowledged.
/// Never contains displayed text or elapsed time.
/// </summary>
/// <param name="Level">Higher is worse (count, wear); <c>null</c> when the finding has no amount.</param>
/// <param name="Items">Identifiers the finding consists of; <c>null</c> when not reported.</param>
/// <param name="Occurrences">Number of findings sharing the code, e.g. two disks of the same name.</param>
public sealed record FindingState(
    string Code,
    FindingSeverity Severity,
    int? Level = null,
    IReadOnlyList<string>? Items = null,
    int Occurrences = 1)
{
    /// <summary>SHA-256 of the canonical form; the order of items does not matter.</summary>
    [JsonIgnore]
    public string Fingerprint
    {
        get
        {
            var items = Items?.Select(i => i.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal).ToArray();
            byte[] canonical = JsonSerializer.SerializeToUtf8Bytes(
                new object?[] { Code, Severity.ToString(), Level, items, Occurrences });
            return Convert.ToHexStringLower(SHA256.HashData(canonical));
        }
    }

    public bool IsWorseThan(FindingState accepted) =>
        (Severity == FindingSeverity.Important && accepted.Severity != FindingSeverity.Important)
        || Occurrences > accepted.Occurrences
        || (Level is int level && level > (accepted.Level ?? int.MinValue))
        || (Items is not null && accepted.Items is not null
            && Items.Except(accepted.Items, StringComparer.OrdinalIgnoreCase).Any());

    public static FindingState Merge(IEnumerable<SecurityFinding> sameCode)
    {
        var all = sameCode.ToList();
        return new FindingState(
            all[0].Code,
            all.Any(f => f.IsImportant) ? FindingSeverity.Important : FindingSeverity.Warning,
            all.Max(f => f.Level),
            all.All(f => f.Items is null) ? null : all.SelectMany(f => f.Items ?? []).ToList(),
            all.Count);
    }
}

/// <summary>A finding the user takes note of until <see cref="ExpiresAt"/>, or until it gets worse.</summary>
public sealed record FindingAcknowledgement(
    FindingState State,
    string Fingerprint,
    DateTimeOffset AcceptedAt,
    DateTimeOffset ExpiresAt)
{
    public const int ShortDays = 7;
    public const int MonthDays = 30;
    public const int QuarterDays = 90;

    private static readonly TimeSpan ClockTolerance = TimeSpan.FromHours(1);

    public static int MaxDays(FindingSeverity severity) =>
        severity == FindingSeverity.Important ? ShortDays : QuarterDays;

    public static FindingAcknowledgement Create(FindingState state, int days, DateTimeOffset nowUtc) =>
        new(state, state.Fingerprint, nowUtc, nowUtc.AddDays(Math.Clamp(days, 1, MaxDays(state.Severity))));

    /// <summary>False once expired, and for entries that were edited, damaged or made with a wrong clock.</summary>
    public bool IsValid(DateTimeOffset nowUtc) =>
        nowUtc < ExpiresAt
        && AcceptedAt <= nowUtc + ClockTolerance
        && ExpiresAt - AcceptedAt <= TimeSpan.FromDays(MaxDays(State.Severity))
        && string.Equals(Fingerprint, State.Fingerprint, StringComparison.Ordinal);
}

/// <summary>Content of <c>findings-state.json</c>.</summary>
public sealed record FindingsState
{
    public int Schema { get; init; } = 1;
    public IReadOnlyList<FindingAcknowledgement> Acknowledgements { get; init; } = [];

    /// <summary>Finding code and the time of its last notification.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Notified { get; init; } = new Dictionary<string, DateTimeOffset>();

    public RestartReminder? RestartReminder { get; init; }

    public UpdateAttempt? LastUpdateAttempt { get; init; }
}

/// <summary>The user asked to be reminded of a pending restart.</summary>
public sealed record RestartReminder(DateTimeOffset SetAt, DateTimeOffset RemindAt);

/// <summary>Last unattended replacement of the app; stops a failing update from restarting the app over and over.</summary>
public sealed record UpdateAttempt(string Version, DateTimeOffset At);

/// <summary>An acknowledged finding as shown on the page.</summary>
public sealed record AcceptedFinding(SecurityFinding Finding, DateTimeOffset ExpiresAt)
{
    public string UntilText => $"Přijato do {ExpiresAt.ToLocalTime():d. M. yyyy}";
}
