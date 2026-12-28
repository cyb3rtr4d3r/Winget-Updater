using System.IO;
using System.Text.Json;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed class SettingsService : ISettingsService
{
    public const string SettingsFileName = "settings-wpf.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _fallbackSettingsFilePath;

    public SettingsService(
        string? settingsFilePath = null,
        string? fallbackSettingsFilePath = null,
        bool? isInstalledOverride = null)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath) && string.IsNullOrWhiteSpace(fallbackSettingsFilePath))
        {
            bool isInstalled = isInstalledOverride ?? AppDataPaths.DetectIsInstalled();
            (SettingsFilePath, _fallbackSettingsFilePath) = AppDataPaths.ResolveSettingsPaths(isInstalled);
        }
        else
        {
            SettingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
                ? Path.Combine(AppContext.BaseDirectory, SettingsFileName)
                : settingsFilePath;

            // An explicit path without a fallback never touches the user's own data.
            _fallbackSettingsFilePath = string.IsNullOrWhiteSpace(fallbackSettingsFilePath)
                ? SettingsFilePath
                : fallbackSettingsFilePath;
        }
    }

    public string SettingsFilePath { get; }

    public AppSettings Load()
    {
        if (TryLoadFrom(SettingsFilePath, out var primary))
        {
            return primary;
        }

        if (!string.Equals(SettingsFilePath, _fallbackSettingsFilePath, StringComparison.OrdinalIgnoreCase)
            && TryLoadFrom(_fallbackSettingsFilePath, out var fallback))
        {
            return fallback;
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        if (TrySaveTo(SettingsFilePath, settings))
        {
            return;
        }

        if (!string.Equals(SettingsFilePath, _fallbackSettingsFilePath, StringComparison.OrdinalIgnoreCase))
        {
            TrySaveTo(_fallbackSettingsFilePath, settings);
        }
    }

    private static bool TryLoadFrom(string path, out AppSettings settings)
    {
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var deserialized = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
                if (deserialized is not null)
                {
                    settings = deserialized;
                    return true;
                }
            }
        }
        catch
        {
            // Ignore unreadable/corrupted file and fall back cleanly.
        }

        settings = new AppSettings();
        return false;
    }

    private static bool TrySaveTo(string path, AppSettings settings)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(settings, SerializerOptions);
            File.WriteAllText(path, json);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
