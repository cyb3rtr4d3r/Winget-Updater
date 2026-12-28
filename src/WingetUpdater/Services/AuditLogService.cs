using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed class AuditLogService : IAuditLogService
{
    public const string LogFileName = "audit-log.jsonl";
    public const long DefaultMaxFileSizeBytes = 5 * 1024 * 1024;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();
    private readonly string _fallbackLogFilePath;
    private readonly long _maxFileSizeBytes;
    private string _activeLogFilePath;

    public AuditLogService(
        string? logFilePath = null,
        string? fallbackLogFilePath = null,
        long maxFileSizeBytes = DefaultMaxFileSizeBytes,
        bool? isInstalledOverride = null)
    {
        if (string.IsNullOrWhiteSpace(logFilePath) && string.IsNullOrWhiteSpace(fallbackLogFilePath))
        {
            bool isInstalled = isInstalledOverride ?? AppDataPaths.DetectIsInstalled();
            (LogFilePath, _fallbackLogFilePath) = AppDataPaths.ResolveAuditLogPaths(isInstalled);
        }
        else
        {
            LogFilePath = string.IsNullOrWhiteSpace(logFilePath)
                ? Path.Combine(AppContext.BaseDirectory, LogFileName)
                : logFilePath;

            // An explicit path without a fallback never touches the user's own data.
            _fallbackLogFilePath = string.IsNullOrWhiteSpace(fallbackLogFilePath)
                ? LogFilePath
                : fallbackLogFilePath;
        }

        _maxFileSizeBytes = maxFileSizeBytes > 0 ? maxFileSizeBytes : DefaultMaxFileSizeBytes;
        _activeLogFilePath = LogFilePath;
    }

    public string LogFilePath { get; }

    public string ActiveLogFilePath
    {
        get
        {
            lock (_sync)
            {
                return _activeLogFilePath;
            }
        }
    }

    public void Append(AuditLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        string jsonLine = JsonSerializer.Serialize(entry, SerializerOptions);

        lock (_sync)
        {
            if (TryAppendTo(LogFilePath, jsonLine))
            {
                _activeLogFilePath = LogFilePath;
                return;
            }

            if (!string.Equals(LogFilePath, _fallbackLogFilePath, StringComparison.OrdinalIgnoreCase)
                && TryAppendTo(_fallbackLogFilePath, jsonLine))
            {
                _activeLogFilePath = _fallbackLogFilePath;
            }
        }
    }

    public IReadOnlyList<AuditLogEntry> ReadEntries()
    {
        lock (_sync)
        {
            string? pathToRead = ResolveReadablePath();
            if (pathToRead is null)
            {
                return [];
            }

            var entries = new List<AuditLogEntry>();
            try
            {
                foreach (string rawLine in File.ReadLines(pathToRead, Utf8NoBom))
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                    {
                        continue;
                    }

                    try
                    {
                        var entry = JsonSerializer.Deserialize<AuditLogEntry>(rawLine, SerializerOptions);
                        if (entry is not null)
                        {
                            entries.Add(entry);
                        }
                    }
                    catch
                    {
                        // Gracefully skip corrupted/malformed JSON lines.
                    }
                }
            }
            catch
            {
                return [];
            }

            entries.Reverse();
            return entries;
        }
    }

    public void OpenLogFile()
    {
        string target;
        lock (_sync)
        {
            string? existing = ResolveReadablePath();
            if (existing is not null)
            {
                target = existing;
            }
            else
            {
                string? directory = Path.GetDirectoryName(_activeLogFilePath);
                if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                {
                    target = directory;
                }
                else
                {
                    string? fallbackDir = Path.GetDirectoryName(_fallbackLogFilePath);
                    if (!string.IsNullOrWhiteSpace(fallbackDir))
                    {
                        Directory.CreateDirectory(fallbackDir);
                        target = fallbackDir;
                    }
                    else
                    {
                        return;
                    }
                }
            }
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        });
    }

    public static string GetRotatedLogFilePath(string logFilePath)
    {
        string? directory = Path.GetDirectoryName(logFilePath);
        string fileNameWithoutExt = Path.GetFileNameWithoutExtension(logFilePath);
        string extension = Path.GetExtension(logFilePath);
        string rotatedName = $"{fileNameWithoutExt}.1{extension}";

        return string.IsNullOrWhiteSpace(directory)
            ? rotatedName
            : Path.Combine(directory, rotatedName);
    }

    private string? ResolveReadablePath()
    {
        if (File.Exists(_activeLogFilePath))
        {
            return _activeLogFilePath;
        }

        if (File.Exists(LogFilePath))
        {
            _activeLogFilePath = LogFilePath;
            return LogFilePath;
        }

        if (!string.Equals(LogFilePath, _fallbackLogFilePath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(_fallbackLogFilePath))
        {
            _activeLogFilePath = _fallbackLogFilePath;
            return _fallbackLogFilePath;
        }

        return null;
    }

    private bool TryAppendTo(string path, string jsonLine)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            RotateIfNeeded(path);
            File.AppendAllText(path, jsonLine + "\n", Utf8NoBom);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void RotateIfNeeded(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var fileInfo = new FileInfo(path);
        if (fileInfo.Length >= _maxFileSizeBytes)
        {
            string rotatedPath = GetRotatedLogFilePath(path);
            File.Move(path, rotatedPath, overwrite: true);
        }
    }
}
