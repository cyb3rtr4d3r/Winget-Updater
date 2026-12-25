using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed partial class SecurityStatusService : ISecurityStatusService
{
    public const int SupportedSchemaVersion = 1;
    public const int MaxFileSizeBytes = 1024 * 1024;
    public const int MaxDisplayTextLength = 200;
    private const int MaxReadAttempts = 5;
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(200);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayProvider;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<SecurityTaskRunResult>> _processRunner;
    private readonly Func<bool> _isAdminProvider;
    private readonly Action<string> _openUrlAction;

    [GeneratedRegex(@"\A\\[\w .-]+(\\[\w .-]+)*\z", RegexOptions.Compiled)]
    private static partial Regex TaskNameRegex();

    public SecurityStatusService(
        Func<DateTimeOffset>? utcNowProvider = null,
        Func<TimeSpan, CancellationToken, Task>? delayProvider = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<SecurityTaskRunResult>>? processRunner = null,
        Func<bool>? isAdminProvider = null,
        Action<string>? openUrlAction = null)
    {
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _delayProvider = delayProvider ?? Task.Delay;
        _processRunner = processRunner ?? RunProcessDefaultAsync;
        _isAdminProvider = isAdminProvider ?? CheckIsRunningAsAdministrator;
        _openUrlAction = openUrlAction ?? OpenUrlDefault;
    }

    public DateTimeOffset UtcNow => _utcNowProvider();

    public bool IsRunningAsAdministrator() => _isAdminProvider();

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) =>
        _delayProvider(delay, cancellationToken);

    public static bool IsValidTaskName(string? taskName)
    {
        if (string.IsNullOrWhiteSpace(taskName))
        {
            return false;
        }

        return TaskNameRegex().IsMatch(taskName);
    }

    public static bool IsValidStatusFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.Length < 4
            || !char.IsAsciiLetter(path[0])
            || path[1] != ':'
            || path[2] != '\\')
        {
            return false;
        }

        if (path.Contains('/'))
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        string remainder = path[3..];
        if (string.IsNullOrWhiteSpace(remainder))
        {
            return false;
        }

        char[] forbiddenChars = ['*', '?', '"', '<', '>', '|'];
        if (remainder.IndexOfAny(forbiddenChars) >= 0)
        {
            return false;
        }

        var segments = remainder.Split('\\');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidPortalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo)
            && !string.IsNullOrWhiteSpace(uri.Host);
    }

    public static string? TruncateText(string? value, int maxLength = MaxDisplayTextLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length <= maxLength)
        {
            return trimmed;
        }

        return maxLength <= 1
            ? trimmed[..maxLength]
            : string.Concat(trimmed.AsSpan(0, maxLength - 1), "…");
    }

    public async Task<SecurityConfigLoadResult> LoadConfigAsync(
        string configFilePath,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidStatusFilePath(configFilePath))
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Neplatná cesta ke konfiguračnímu souboru.");
        }

        var read = await ReadUtf8FileWithRetryAsync(configFilePath, cancellationToken);
        if (read.Status != SecurityLoadStatus.Ok || read.Content is null)
        {
            string? message = read.Status == SecurityLoadStatus.Missing
                ? "Konfigurační soubor nenalezen"
                : "Konfigurační soubor nelze přečíst.";
            return new SecurityConfigLoadResult(read.Status, null, message);
        }

        SecurityAgentConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<SecurityAgentConfig>(read.Content, SerializerOptions);
        }
        catch (JsonException)
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurační soubor obsahuje neplatný JSON.");
        }

        if (config is null)
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurační soubor nelze přečíst.");
        }

        if (config.Schema > SupportedSchemaVersion)
        {
            return new SecurityConfigLoadResult(SecurityLoadStatus.UnsupportedSchema, null, "Aktualizuj aplikaci");
        }

        if (config.Schema is not null and < 1)
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurační soubor má neplatnou verzi schématu.");
        }

        if (!IsValidTaskName(config.TaskName))
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurace obsahuje neplatný název úlohy.");
        }

        if (!IsValidStatusFilePath(config.StatusFile))
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurace obsahuje neplatnou cestu k souboru stavu.");
        }

        if (!string.IsNullOrWhiteSpace(config.PortalUrl) && !IsValidPortalUrl(config.PortalUrl))
        {
            return new SecurityConfigLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Konfigurace obsahuje neplatnou adresu portálu.");
        }

        return new SecurityConfigLoadResult(SecurityLoadStatus.Ok, config);
    }

    public async Task<SecurityStatusLoadResult> LoadStatusAsync(
        string statusFilePath,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidStatusFilePath(statusFilePath))
        {
            return new SecurityStatusLoadResult(
                SecurityLoadStatus.Invalid,
                null,
                "Neplatná cesta k souboru stavu.");
        }

        var read = await ReadUtf8FileWithRetryAsync(statusFilePath, cancellationToken);
        if (read.Status != SecurityLoadStatus.Ok || read.Content is null)
        {
            return new SecurityStatusLoadResult(read.Status, null, read.ErrorMessage);
        }

        SecurityStatus? status;
        try
        {
            status = JsonSerializer.Deserialize<SecurityStatus>(read.Content, SerializerOptions);
        }
        catch (JsonException)
        {
            return new SecurityStatusLoadResult(SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
        }

        if (status is null)
        {
            return new SecurityStatusLoadResult(SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
        }

        if (status.Schema > SupportedSchemaVersion)
        {
            return new SecurityStatusLoadResult(SecurityLoadStatus.UnsupportedSchema, null, "Aktualizuj aplikaci");
        }

        if (status.Schema is not null and < 1)
        {
            return new SecurityStatusLoadResult(SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
        }

        return new SecurityStatusLoadResult(SecurityLoadStatus.Ok, status);
    }

    public async Task<SecurityTaskRunResult> RunAuditTaskAsync(
        string taskName,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidTaskName(taskName))
        {
            return new SecurityTaskRunResult(false, -1, "Neplatný název úlohy.");
        }

        string schtasksPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        string[] arguments = ["/run", "/tn", taskName];
        return await _processRunner(schtasksPath, arguments, cancellationToken);
    }

    public void OpenPortalUrl(string portalUrl)
    {
        if (!IsValidPortalUrl(portalUrl))
        {
            return;
        }

        _openUrlAction(portalUrl);
    }

    private async Task<(SecurityLoadStatus Status, string? Content, string? ErrorMessage)> ReadUtf8FileWithRetryAsync(
        string path,
        CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= MaxReadAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);

                if (stream.Length == 0)
                {
                    return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
                }

                if (stream.Length > MaxFileSizeBytes)
                {
                    return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
                }

                using var memory = new MemoryStream((int)Math.Min(stream.Length, MaxFileSizeBytes));
                byte[] buffer = new byte[8192];
                int totalRead = 0;
                int bytesRead;

                while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    totalRead += bytesRead;
                    if (totalRead > MaxFileSizeBytes)
                    {
                        return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
                    }

                    memory.Write(buffer, 0, bytesRead);
                }

                if (totalRead == 0)
                {
                    return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
                }

                string text = Encoding.UTF8.GetString(memory.ToArray());
                if (string.IsNullOrWhiteSpace(text))
                {
                    return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
                }

                return (SecurityLoadStatus.Ok, text, null);
            }
            catch (FileNotFoundException)
            {
                return (SecurityLoadStatus.Missing, null, "Čeká na první audit");
            }
            catch (DirectoryNotFoundException)
            {
                return (SecurityLoadStatus.Missing, null, "Čeká na první audit");
            }
            catch (IOException) when (attempt < MaxReadAttempts)
            {
                await _delayProvider(ReadRetryDelay, cancellationToken);
            }
            catch (IOException)
            {
                return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
            }
            catch (UnauthorizedAccessException)
            {
                return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
            }
        }

        return (SecurityLoadStatus.Invalid, null, "Stav nelze přečíst");
    }

    private static async Task<SecurityTaskRunResult> RunProcessDefaultAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (string arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return new SecurityTaskRunResult(false, -1, "Nepodařilo se spustit schtasks.exe.");
            }

            var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);
            string stdErr = await stdErrTask;
            string stdOut = await stdOutTask;

            if (process.ExitCode == 0)
            {
                return new SecurityTaskRunResult(true, 0);
            }

            string? detail = TruncateText(string.IsNullOrWhiteSpace(stdErr) ? stdOut : stdErr);
            return new SecurityTaskRunResult(
                true,
                process.ExitCode,
                detail ?? $"schtasks.exe skončil s kódem {process.ExitCode}.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SecurityTaskRunResult(false, -1, TruncateText(ex.Message));
        }
    }

    private static bool CheckIsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static void OpenUrlDefault(string portalUrl)
    {
        Process.Start(new ProcessStartInfo(portalUrl)
        {
            UseShellExecute = true
        });
    }
}
