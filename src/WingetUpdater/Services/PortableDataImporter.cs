using System.IO;

namespace WingetUpdater.Services;

public enum PortableImportStatus
{
    Succeeded,
    NothingFoundInSource,
    TargetAlreadyExistsRequiresConfirmation,
    SameDirectory,
    Failed
}

public sealed record PortableImportResult(
    PortableImportStatus Status,
    string Message,
    bool SettingsCopied = false,
    bool AuditLogCopied = false);

/// <summary>
/// Copies portable <c>settings-wpf.json</c> and <c>audit-log.jsonl</c> into the target
/// data directory without modifying the source folder and without overwriting existing
/// target files unless explicitly confirmed (F6.9).
/// </summary>
public static class PortableDataImporter
{
    public static bool HasExistingData(string targetDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            return false;
        }

        return File.Exists(Path.Combine(targetDirectory, SettingsService.SettingsFileName))
            || File.Exists(Path.Combine(targetDirectory, AuditLogService.LogFileName));
    }

    public static PortableImportResult Import(
        string sourceDirectory,
        string targetDirectory,
        bool overwriteExisting)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
        {
            return new PortableImportResult(PortableImportStatus.Failed, "Vybraná zdrojová složka neexistuje.");
        }

        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            return new PortableImportResult(PortableImportStatus.Failed, "Cílová složka pro data není platná.");
        }

        string fullSource = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullTarget = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(fullSource, fullTarget, StringComparison.OrdinalIgnoreCase))
        {
            return new PortableImportResult(PortableImportStatus.SameDirectory, "Vybraná složka je stejná jako cílová složka dat.");
        }

        string srcSettings = Path.Combine(fullSource, SettingsService.SettingsFileName);
        string srcLog = Path.Combine(fullSource, AuditLogService.LogFileName);
        bool hasSrcSettings = File.Exists(srcSettings);
        bool hasSrcLog = File.Exists(srcLog);

        if (!hasSrcSettings && !hasSrcLog)
        {
            return new PortableImportResult(
                PortableImportStatus.NothingFoundInSource,
                "Ve vybrané složce nebyl nalezen soubor settings-wpf.json ani audit-log.jsonl.");
        }

        string dstSettings = Path.Combine(fullTarget, SettingsService.SettingsFileName);
        string dstLog = Path.Combine(fullTarget, AuditLogService.LogFileName);

        bool wouldOverwrite = (hasSrcSettings && File.Exists(dstSettings))
            || (hasSrcLog && File.Exists(dstLog));

        if (wouldOverwrite && !overwriteExisting)
        {
            return new PortableImportResult(
                PortableImportStatus.TargetAlreadyExistsRequiresConfirmation,
                "V cílové složce už existují data. Přepsání vyžaduje potvrzení.");
        }

        try
        {
            Directory.CreateDirectory(fullTarget);

            bool copiedSettings = false;
            bool copiedLog = false;

            if (hasSrcSettings)
            {
                File.Copy(srcSettings, dstSettings, overwrite: overwriteExisting);
                copiedSettings = true;
            }

            if (hasSrcLog)
            {
                File.Copy(srcLog, dstLog, overwrite: overwriteExisting);
                copiedLog = true;
            }

            string summary = (copiedSettings, copiedLog) switch
            {
                (true, true) => "Převzato nastavení i historie aktualizací.",
                (true, false) => "Převzato nastavení aplikace.",
                _ => "Převzata historie aktualizací."
            };

            return new PortableImportResult(
                PortableImportStatus.Succeeded,
                summary,
                copiedSettings,
                copiedLog);
        }
        catch (Exception ex)
        {
            return new PortableImportResult(
                PortableImportStatus.Failed,
                $"Převzetí dat selhalo: {ex.Message}");
        }
    }
}
