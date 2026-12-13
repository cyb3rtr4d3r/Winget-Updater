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
            "--disable-interactivity"
        };

        if (includeUnknown)
        {
            args.Add("--include-unknown");
        }

        onLog?.Invoke($"> winget {string.Join(' ', args)}");

        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        int exitCode = await RunWingetProcessAsync(
            args,
            onStdOut: line => outputBuilder.AppendLine(line),
            onStdErr: line => errorBuilder.AppendLine(line),
            cancellationToken);

        var packages = WingetOutputParser.ParseUpgradeList(outputBuilder.ToString());

        if (packages.Count == 0 && exitCode != 0 && errorBuilder.Length > 0)
        {
            var errText = WingetOutputParser.SanitizeLine(errorBuilder.ToString());
            if (!string.IsNullOrWhiteSpace(errText))
            {
                onLog?.Invoke($"[winget] {errText}");
            }
        }

        onLog?.Invoke($"Nalezeno dostupných aktualizací: {packages.Count}");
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
