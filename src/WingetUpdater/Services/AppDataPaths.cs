using System.IO;
using Velopack;

namespace WingetUpdater.Services;

/// <summary>
/// Resolves data file paths depending on whether the app is running as a Velopack-installed
/// application (<c>%LOCALAPPDATA%\Winget-Updater</c> only) or portable (next to <c>.exe</c>
/// with fallback to <c>%LOCALAPPDATA%\Winget-Updater</c>) (F6.8).
/// </summary>
public static class AppDataPaths
{
    public const string DataFolderName = "Winget-Updater";

    public static string LocalAppDataFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            DataFolderName);

    public static bool DetectIsInstalled()
    {
        try
        {
            // Velopack marks an installed app when Update.exe exists in the parent directory.
            var manager = new UpdateManager(new Velopack.Sources.SimpleFileSource(new DirectoryInfo(AppContext.BaseDirectory)));
            return manager.IsInstalled;
        }
        catch
        {
            return false;
        }
    }

    public static (string PrimaryPath, string FallbackPath) ResolveSettingsPaths(
        bool isInstalled,
        string? baseDirectory = null,
        string? localAppDataFolder = null)
    {
        string localDir = string.IsNullOrWhiteSpace(localAppDataFolder) ? LocalAppDataFolder : localAppDataFolder;
        string localFile = Path.Combine(localDir, SettingsService.SettingsFileName);

        if (isInstalled)
        {
            return (localFile, localFile);
        }

        string portableDir = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return (Path.Combine(portableDir, SettingsService.SettingsFileName), localFile);
    }

    public static (string PrimaryPath, string FallbackPath) ResolveAuditLogPaths(
        bool isInstalled,
        string? baseDirectory = null,
        string? localAppDataFolder = null)
    {
        string localDir = string.IsNullOrWhiteSpace(localAppDataFolder) ? LocalAppDataFolder : localAppDataFolder;
        string localFile = Path.Combine(localDir, AuditLogService.LogFileName);

        if (isInstalled)
        {
            return (localFile, localFile);
        }

        string portableDir = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return (Path.Combine(portableDir, AuditLogService.LogFileName), localFile);
    }
}
