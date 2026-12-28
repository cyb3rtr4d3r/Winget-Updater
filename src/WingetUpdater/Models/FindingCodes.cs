namespace WingetUpdater.Models;

/// <summary>
/// Stable finding codes. They are stored on disk: never derive them from displayed text and never rename them.
/// </summary>
public static class FindingCodes
{
    public const string AntivirusOff = "antivirus-off";
    public const string AntivirusDefinitions = "antivirus-definitions";
    public const string BitLockerC = "bitlocker:C";
    public const string WindowsUpdate = "windows-update";
    public const string RebootPending = "reboot-pending";
    public const string Uptime = "uptime";
    public const string RdpNla = "rdp-nla";
    public const string Smb1 = "smb1";
    public const string Bluescreens = "bluescreens";
    public const string UnexpectedRestarts = "unexpected-restarts";
    public const string SecureBoot = "secure-boot";
    public const string Battery = "battery";
    public const string OutdatedPrograms = "outdated-programs";

    private const string BackupPrefix = "backup-";

    public static string Firewall(string profile) => $"firewall:{profile}";
    public static string DiskHealth(string? disk) => $"disk-health:{disk}";
    public static string DiskWear(string? disk) => $"disk-wear:{disk}";
    public static string BackupResult(string? job) => $"{BackupPrefix}result:{job}";
    public static string BackupAge(string? job) => $"{BackupPrefix}age:{job}";

    /// <summary>Covers every code of a family, e.g. all disks.</summary>
    public static string All(string code) => code[..(code.IndexOf(':') + 1)] + "*";

    public static bool IsBackup(string code) => code.StartsWith(BackupPrefix, StringComparison.Ordinal);
}
