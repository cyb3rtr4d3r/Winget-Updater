using System.Text.RegularExpressions;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public static partial class WingetOutputParser
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"\S+(?: \S+)*", RegexOptions.Compiled)]
    private static partial Regex HeaderColumnRegex();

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

        string headerLine = lines[separatorIndex - 1];
        var headerMatches = HeaderColumnRegex().Matches(headerLine);
        if (headerMatches.Count < 4)
        {
            return results;
        }

        int nameStart = headerMatches[0].Index;
        int idStart = headerMatches[1].Index;
        int versionStart = headerMatches[2].Index;
        int availableStart = headerMatches[3].Index;
        int? sourceStart = headerMatches.Count >= 5 ? headerMatches[4].Index : null;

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

        return results;
    }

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

        string headerLine = lines[separatorIndex - 1];
        var headerMatches = HeaderColumnRegex().Matches(headerLine);
        if (headerMatches.Count < 4)
        {
            return results;
        }

        int nameStart = headerMatches[0].Index;
        int idStart = headerMatches[1].Index;
        int versionStart = headerMatches[2].Index;
        int sourceStart = headerMatches[3].Index;
        int? pinTypeStart = headerMatches.Count >= 5 ? headerMatches[4].Index : null;
        int? pinnedVersionStart = headerMatches.Count >= 6 ? headerMatches[5].Index : null;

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

        return results;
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
