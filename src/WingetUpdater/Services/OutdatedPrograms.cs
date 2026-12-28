using System.Globalization;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

/// <summary>
/// Single source of truth for outdated programs: the newer of the app's own winget check and the audit.
/// </summary>
/// <param name="Known">Programs with a newer version available.</param>
/// <param name="Unknown">Programs whose installed version winget cannot determine; not a finding.</param>
/// <param name="CountOnly">Count from an older audit script that does not pass program names.</param>
public sealed record OutdatedPrograms(
    IReadOnlyList<OutdatedProgram> Known,
    IReadOnlyList<OutdatedProgram> Unknown,
    string? SourceText,
    int? CountOnly = null)
{
    public const int PreviewCount = 5;

    private static readonly TimeSpan ClockTolerance = TimeSpan.FromHours(1);

    /// <returns><c>null</c> when neither source has a usable result.</returns>
    public static OutdatedPrograms? Select(SecurityStatus? audit, WingetCheck? check, DateTimeOffset nowUtc)
    {
        // A result "from the future" (wrong clock at that time) would otherwise win forever.
        DateTimeOffset latest = nowUtc + ClockTolerance;
        DateTimeOffset? checkAt = check is not null && check.CheckedAt <= latest ? check.CheckedAt : null;
        DateTimeOffset? auditAt = audit is { Outdated: not null, OutdatedCheckedAt: DateTimeOffset at } && at <= latest ? at : null;

        if (checkAt is not null && (auditAt is null || checkAt >= auditAt))
        {
            var items = check!.Packages
                .Where(p => !p.IsPinned && p.UpgradedAt is null)
                .Select(p => new OutdatedProgram
                {
                    Id = p.Id,
                    Name = p.Name,
                    Current = p.Current,
                    Available = p.Available,
                    VersionKnown = WingetPackage.IsKnownVersion(p.Current)
                });
            return Create(items, $"Zdroj: kontrola v aplikaci {FormatTime(checkAt.Value)}");
        }

        if (auditAt is not null)
        {
            var skipped = (check?.Packages ?? [])
                .Where(p => p.IsPinned || p.UpgradedAt > auditAt)
                .Select(p => p.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var items = audit!.Outdated!.Where(p => p is not null && (p.Id is null || !skipped.Contains(p.Id)));
            return Create(items, $"Zdroj: audit zařízení {FormatTime(auditAt.Value)}");
        }

        return audit is { OutdatedReported: false, OutdatedCount: int count }
            ? new OutdatedPrograms([], [], null, count)
            : null;
    }

    public static string Describe(OutdatedProgram program)
    {
        string name = SecurityStatusService.TruncateText(program.Name ?? program.Id, 80) ?? "Program";
        string? available = SecurityStatusService.TruncateText(program.Available, 40);
        if (available is null)
        {
            return name;
        }

        return program.VersionKnown == false
            ? $"{name} (nabízí se {available})"
            : $"{name} {SecurityStatusService.TruncateText(program.Current, 40) ?? "?"} → {available}";
    }

    public static string Preview(IReadOnlyList<OutdatedProgram> programs)
    {
        string text = string.Join(", ", programs.Take(PreviewCount).Select(Describe));
        return programs.Count > PreviewCount
            ? string.Create(CultureInfo.InvariantCulture, $"{text} a další {programs.Count - PreviewCount}")
            : text;
    }

    public static string FormatUnknown(IReadOnlyList<OutdatedProgram> programs)
    {
        string noun = programs.Count == 1 ? "programu" : "programů";
        return string.Create(CultureInfo.InvariantCulture, $"U {programs.Count} {noun} nelze zjistit nainstalovanou verzi: {Preview(programs)}");
    }

    private static OutdatedPrograms Create(IEnumerable<OutdatedProgram> items, string sourceText)
    {
        var sorted = items.OrderBy(p => p.Name ?? p.Id, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new OutdatedPrograms(
            sorted.Where(p => p.VersionKnown != false).ToList(),
            sorted.Where(p => p.VersionKnown == false).ToList(),
            sourceText);
    }

    private static string FormatTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString("d. M. yyyy H:mm", CultureInfo.InvariantCulture);
}
