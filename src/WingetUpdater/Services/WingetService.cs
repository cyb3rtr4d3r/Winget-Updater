using System.Diagnostics;
using System.IO;
using System.Text;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed class WingetService : IWingetService
{
    private const int ExitCodeUpdateNotApplicable = unchecked((int)0x8A15002B);

    public async Task<IReadOnlyList<WingetPackage>> GetAvailableUpgradesAsync(
        bool includeUnknown,
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string>
        {
            "upgrade",
            "--accept-source-agreements",
            "--disable-interactivity",
            "--include-pinned"
        };

        if (includeUnknown)
        {
            args.Add("--include-unknown");
        }

        onLog?.Invoke($"> winget {string.Join(' ', args)}");

        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        var pinsTask = GetPinnedPackagesAsync(onLog: null, cancellationToken);

        int exitCode = await RunWingetProcessAsync(
            args,
            onStdOut: line => outputBuilder.AppendLine(line),
            onStdErr: line => errorBuilder.AppendLine(line),
            cancellationToken);

        var parsedPackages = WingetOutputParser.ParseUpgradeList(outputBuilder.ToString());
        var pins = await pinsTask;
        var pinById = pins
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var packages = parsedPackages
            .Select(pkg => pinById.TryGetValue(pkg.Id, out var pin)
                ? pkg with { IsPinned = true, PinType = pin.PinType }
                : pkg)
            .ToList();

        if (packages.Count == 0 && exitCode != 0 && errorBuilder.Length > 0)
        {
            var errText = WingetOutputParser.SanitizeLine(errorBuilder.ToString());
            if (!string.IsNullOrWhiteSpace(errText))
            {
                onLog?.Invoke($"[winget] {errText}");
            }
        }

        int pinnedCount = packages.Count(p => p.IsPinned);
        onLog?.Invoke(pinnedCount > 0
            ? $"Nalezeno dostupných aktualizací: {packages.Count} (z toho připnutých: {pinnedCount})"
            : $"Nalezeno dostupných aktualizací: {packages.Count}");
        return packages;
    }

    public async Task<PackageUpgradeResult> UpgradePackageAsync(
        WingetPackage package,
        UpgradeOptions options,
        Action<string> onLog,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string>
        {
            "upgrade",
            "--id", package.Id,
            "--exact",
            "--accept-source-agreements",
            "--disable-interactivity"
        };

        if (!string.IsNullOrWhiteSpace(package.Source))
        {
            args.Add("--source");
            args.Add(package.Source);
        }

        if (options.Silent)
        {
            args.Add("--silent");
        }

        if (options.AcceptPackageAgreements)
        {
            args.Add("--accept-package-agreements");
        }

        if (options.IncludeUnknown)
        {
            args.Add("--include-unknown");
        }

        if (package.IsPinned)
        {
            args.Add("--include-pinned");
        }

        onLog($"────────────────────────────────────────────────────────────");
        onLog($"▶ {package.Name} ({package.Id}): {package.CurrentVersion} → {package.AvailableVersion}");
        onLog($"> winget {string.Join(' ', args)}");

        string? lastMeaningfulLine = null;

        void HandleLine(string rawLine, bool isError)
        {
            var cleaned = WingetOutputParser.SanitizeLine(rawLine);
            if (WingetOutputParser.IsNoisyProgressLine(cleaned))
            {
                return;
            }

            lastMeaningfulLine = cleaned;
            onLog(isError ? $"[stderr] {cleaned}" : cleaned);
        }

        int exitCode = await RunWingetProcessAsync(
            args,
            onStdOut: line => HandleLine(line, isError: false),
            onStdErr: line => HandleLine(line, isError: true),
            cancellationToken);

        if (exitCode == 0)
        {
            onLog($"✓ {package.Name} úspěšně aktualizováno.");
            return new PackageUpgradeResult(Success: true, ExitCode: 0);
        }

        string errorMessage = exitCode == ExitCodeUpdateNotApplicable
            ? "Instalační balíček není pro tento systém použitelný nebo je již aktuální."
            : lastMeaningfulLine ?? $"Proces winget skončil s kódem {exitCode} (0x{exitCode:X8}).";

        onLog($"✗ {package.Name} selhalo (kód {exitCode}): {errorMessage}");
        return new PackageUpgradeResult(Success: false, ExitCode: exitCode, ErrorMessage: errorMessage);
    }

    public async Task<IReadOnlyList<WingetPin>> GetPinnedPackagesAsync(
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string>
        {
            "pin",
            "list",
            "--disable-interactivity"
        };

        onLog?.Invoke($"> winget {string.Join(' ', args)}");

        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        try
        {
            await RunWingetProcessAsync(
                args,
                onStdOut: line => outputBuilder.AppendLine(line),
                onStdErr: line => errorBuilder.AppendLine(line),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }

        return WingetOutputParser.ParsePinList(outputBuilder.ToString());
    }

    public Task<PackageUpgradeResult> PinPackageAsync(
        WingetPackage package,
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default)
    {
        return ExecutePinCommandAsync(package, addPin: true, onLog, cancellationToken);
    }

    public Task<PackageUpgradeResult> UnpinPackageAsync(
        WingetPackage package,
        Action<string>? onLog = null,
        CancellationToken cancellationToken = default)
    {
        return ExecutePinCommandAsync(package, addPin: false, onLog, cancellationToken);
    }

    private static async Task<PackageUpgradeResult> ExecutePinCommandAsync(
        WingetPackage package,
        bool addPin,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        var args = new List<string>
        {
            "pin",
            addPin ? "add" : "remove",
            "--id", package.Id,
            "--exact",
            "--accept-source-agreements",
            "--disable-interactivity"
        };

        if (!string.IsNullOrWhiteSpace(package.Source))
        {
            args.Add("--source");
            args.Add(package.Source);
        }

        onLog?.Invoke($"> winget {string.Join(' ', args)}");

        string? lastMeaningfulLine = null;
        void HandleLine(string rawLine, bool isError)
        {
            var cleaned = WingetOutputParser.SanitizeLine(rawLine);
            if (WingetOutputParser.IsNoisyProgressLine(cleaned))
            {
                return;
            }

            lastMeaningfulLine = cleaned;
            onLog?.Invoke(isError ? $"[stderr] {cleaned}" : cleaned);
        }

        int exitCode = await RunWingetProcessAsync(
            args,
            onStdOut: line => HandleLine(line, isError: false),
            onStdErr: line => HandleLine(line, isError: true),
            cancellationToken);

        if (exitCode == 0)
        {
            onLog?.Invoke(addPin
                ? $"📌 {package.Name} ({package.Id}) připnuto (ignorováno při aktualizacích)."
                : $"✓ Připnutí odebráno u {package.Name} ({package.Id}).");
            return new PackageUpgradeResult(Success: true, ExitCode: 0);
        }

        string errorMessage = lastMeaningfulLine ?? $"Proces winget pin skončil s kódem {exitCode}.";
        onLog?.Invoke($"✗ Operace pin selhala u {package.Name}: {errorMessage}");
        return new PackageUpgradeResult(Success: false, ExitCode: exitCode, ErrorMessage: errorMessage);
    }

    private static async Task<int> RunWingetProcessAsync(
        IReadOnlyList<string> arguments,
        Action<string> onStdOut,
        Action<string> onStdErr,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "winget",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Nepodařilo se spustit proces winget.");
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Nepodařilo se spustit 'winget'. Ověř, že je App Installer (winget) nainstalovaný a v PATH.", ex);
        }

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore race condition if process already exited.
            }
        });

        var stdOutTask = ReadStreamAsync(process.StandardOutput, onStdOut, cancellationToken);
        var stdErrTask = ReadStreamAsync(process.StandardError, onStdErr, cancellationToken);

        await Task.WhenAll(stdOutTask, stdErrTask, process.WaitForExitAsync(cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();

        return process.ExitCode;
    }

    private static async Task ReadStreamAsync(
        StreamReader reader,
        Action<string> onLine,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            onLine(line);
        }
    }
}
