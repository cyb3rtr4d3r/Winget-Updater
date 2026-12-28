using System.Text.RegularExpressions;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public static partial class WingetOutputParser
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"\S+", RegexOptions.Compiled)]
    private static partial Regex HeaderWordRegex();

    // "2 upgrades available." / "2 dostupných aktualizací."
    [GeneratedRegex(@"^\d+ \S+(?: \S+)*\.$", RegexOptions.Compiled)]
    private static partial Regex SummaryLineRegex();

    [GeneratedRegex(@"^-{20,}$", RegexOptions.Compiled)]
    private static partial Regex SeparatorLineRegex();

    [GeneratedRegex(@"^[\s\\|/\-█▓▒░]+$", RegexOptions.Compiled)]
    private static partial Regex SpinnerOrProgressOnlyRegex();

    public static string SanitizeLine(string rawLine)
    {
        if (string.IsNullOrEmpty(rawLine))
        {
            return string.Empty;
        }

        var cleaned = AnsiEscapeRegex().Replace(rawLine, string.Empty);

        // Winget writes spinner/progress updates using carriage returns (\r).
        // Keep the last non-empty visual frame on the line.
        if (cleaned.Contains('\r'))
        {
            var segments = cleaned.Split('\r');
            cleaned = string.Empty;
            for (int i = segments.Length - 1; i >= 0; i--)
            {
                if (!string.IsNullOrWhiteSpace(segments[i]))
                {
                    cleaned = segments[i];
                    break;
                }
            }
        }

        return cleaned.TrimEnd();
    }

    public static bool IsNoisyProgressLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return true;
        }

        var trimmed = line.Trim();
        if (SpinnerOrProgressOnlyRegex().IsMatch(trimmed))
        {
            return true;
        }

        // Progress bars like "  ██████████████░░░░░░░░░░░░░░░░  12.4 MB / 45.0 MB"
        if (trimmed.Contains('█') && (trimmed.Contains('░') || trimmed.Contains('▒')))
        {
            return true;
        }

        return false;
    }

    // Documented winget return codes meaning "nothing to upgrade".
    private const int NoPackagesFoundExitCode = unchecked((int)0x8A150014);
    private const int NoApplicableUpdateExitCode = unchecked((int)0x8A15002B);

    /// <summary>
    /// Parses the output of <c>winget upgrade</c> and refuses to report an empty list when winget itself failed.
    /// </summary>
    public static IReadOnlyList<WingetPackage> ParseUpgradeResult(string rawOutput, string rawError, int exitCode)
    {
        var packages = ParseUpgradeList(rawOutput);
        if (packages.Count > 0 ||
            exitCode is 0 or NoPackagesFoundExitCode or NoApplicableUpdateExitCode)
        {
            return packages;
        }

        string? detail = (rawError + "\n" + rawOutput)
            .Split('\n')
            .Select(SanitizeLine)
            .FirstOrDefault(line => !IsNoisyProgressLine(line));
        throw new InvalidOperationException(
            $"Kontrola aktualizací přes winget selhala (kód 0x{exitCode:X8}). {detail?.Trim()}".TrimEnd());
    }

    /// <exception cref="InvalidOperationException">Winget printed a table that could not be read.</exception>
    public static IReadOnlyList<WingetPackage> ParseUpgradeList(string rawOutput)
    {
        var results = new List<WingetPackage>();
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return results;
        }

        var lines = rawOutput
            .Split('\n')
            .Select(SanitizeLine)
            .ToList();

        // Find the first table separator line (----...) and its header line directly above it.
        int separatorIndex = -1;
        for (int i = 1; i < lines.Count; i++)
        {
            if (SeparatorLineRegex().IsMatch(lines[i].Trim()))
            {
                separatorIndex = i;
                break;
            }
        }

        if (separatorIndex < 1)
        {
            return results;
        }

        var columns = FindColumnStarts(lines, separatorIndex);
        if (columns.Count < 4)
        {
            throw UnreadableTable();
        }

        int nameStart = columns[0];
        int idStart = columns[1];
        int versionStart = columns[2];
        int availableStart = columns[3];
        int? sourceStart = columns.Count >= 5 ? columns[4] : null;

        for (int i = separatorIndex + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                // Empty line usually ends the main table (e.g., before explicit-targeting notes).
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            // Stop if we hit a second separator or summary footer like "30 upgrades available."
            if (SeparatorLineRegex().IsMatch(line.Trim()))
            {
                break;
            }

            if (line.Length <= availableStart)
            {
                // Summary footer lines are shorter than the table columns.
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            string name = SafeSlice(line, nameStart, idStart);
            string id = SafeSlice(line, idStart, versionStart);
            string currentVersion = SafeSlice(line, versionStart, availableStart);
            string availableVersion = sourceStart.HasValue
                ? SafeSlice(line, availableStart, sourceStart.Value)
                : SafeSlice(line, availableStart, line.Length);
            string source = sourceStart.HasValue
                ? SafeSlice(line, sourceStart.Value, line.Length)
                : string.Empty;

            // Validate row: Winget package IDs are never empty and never contain spaces.
            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(id) ||
                id.Contains(' ') ||
                string.IsNullOrWhiteSpace(availableVersion))
            {
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            results.Add(new WingetPackage(
                Name: name,
                Id: id,
                CurrentVersion: currentVersion,
                AvailableVersion: availableVersion,
                Source: source));
        }

        // A winget table always has at least one row; an empty result must never look like "up to date".
        return results.Count > 0 ? results : throw UnreadableTable();
    }

    /// <exception cref="InvalidOperationException">Winget printed a table that could not be read.</exception>
    public static IReadOnlyList<WingetPin> ParsePinList(string rawOutput)
    {
        var results = new List<WingetPin>();
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return results;
        }

        var lines = rawOutput
            .Split('\n')
            .Select(SanitizeLine)
            .ToList();

        int separatorIndex = -1;
        for (int i = 1; i < lines.Count; i++)
        {
            if (SeparatorLineRegex().IsMatch(lines[i].Trim()))
            {
                separatorIndex = i;
                break;
            }
        }

        if (separatorIndex < 1)
        {
            return results;
        }

        var columns = FindColumnStarts(lines, separatorIndex);
        if (columns.Count < 4)
        {
            throw UnreadableTable();
        }

        int nameStart = columns[0];
        int idStart = columns[1];
        int versionStart = columns[2];
        int sourceStart = columns[3];
        int? pinTypeStart = columns.Count >= 5 ? columns[4] : null;
        int? pinnedVersionStart = columns.Count >= 6 ? columns[5] : null;

        for (int i = separatorIndex + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            if (SeparatorLineRegex().IsMatch(line.Trim()) || line.Length <= sourceStart)
            {
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            string name = SafeSlice(line, nameStart, idStart);
            string id = SafeSlice(line, idStart, versionStart);
            string version = SafeSlice(line, versionStart, sourceStart);
            string source = pinTypeStart.HasValue
                ? SafeSlice(line, sourceStart, pinTypeStart.Value)
                : SafeSlice(line, sourceStart, line.Length);
            string pinType = pinTypeStart.HasValue
                ? SafeSlice(line, pinTypeStart.Value, pinnedVersionStart ?? line.Length)
                : "Pinning";

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(id) ||
                id.Contains(' '))
            {
                if (results.Count > 0)
                {
                    break;
                }
                continue;
            }

            results.Add(new WingetPin(
                Name: name,
                Id: id,
                Version: version,
                Source: source,
                PinType: string.IsNullOrWhiteSpace(pinType) ? "Pinning" : pinType));
        }

        // A winget table always has at least one row; an empty result must never look like "up to date".
        return results.Count > 0 ? results : throw UnreadableTable();
    }

    private static InvalidOperationException UnreadableTable() =>
        new("Výstup programu winget se nepodařilo přečíst. Seznam není úplný, ověř ho příkazem „winget upgrade“.");

    /// <summary>
    /// Finds where the table columns start. Winget separates columns by a single space when all values are short
    /// ("Version Available Source"), but localized headers may contain a space too ("K dispozici").
    /// Two or more spaces always start a column; after a single space the rows below decide.
    /// </summary>
    private static List<int> FindColumnStarts(List<string> lines, int separatorIndex)
    {
        string header = lines[separatorIndex - 1];
        var words = HeaderWordRegex().Matches(header).Select(m => m.Index).ToList();
        if (words.Count == 0)
        {
            return [];
        }

        // Skip summary lines such as "2 upgrades available.", which end before the third header word.
        int minLength = words[Math.Min(2, words.Count - 1)];
        var rows = lines
            .Skip(separatorIndex + 1)
            .TakeWhile(line => !string.IsNullOrWhiteSpace(line) && !SeparatorLineRegex().IsMatch(line.Trim()))
            .TakeWhile(line => line.Length > minLength && !SummaryLineRegex().IsMatch(line))
            .ToList();

        return words
            .Where(start =>
                start < 2 ||
                header[start - 2] == ' ' ||
                (rows.Count > 0 && rows.All(row => row.Length < start || row[start - 1] == ' ')))
            .ToList();
    }

    private static string SafeSlice(string line, int startIndex, int endIndex)
    {
        if (startIndex >= line.Length)
        {
            return string.Empty;
        }

        int clampedEnd = Math.Min(endIndex, line.Length);
        if (clampedEnd <= startIndex)
        {
            return string.Empty;
        }

        return line[startIndex..clampedEnd].Trim();
    }
}
