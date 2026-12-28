using System.IO;
using Microsoft.Win32;

namespace WingetUpdater.Services;

/// <summary>
/// Finds the audit configuration registered by the audit installer. Only administrators can write the key,
/// so an ordinary process cannot redirect the app. Always reads the 64-bit view.
/// </summary>
public static class AutomaticConfigLocator
{
    public const string RegistryKeyPath = @"SOFTWARE\Winget-Updater";
    public const string RegistryValueName = "SecurityAgentConfig";

    public static string? Find()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(RegistryKeyPath);
            return Validate(key?.GetValue(RegistryValueName) as string, root => new DriveInfo(root).DriveType);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Accepts only a full path on a local drive; UNC and mapped network drives are refused.</summary>
    public static string? Validate(string? path, Func<string, DriveType> driveType)
    {
        string? trimmed = path?.Trim();
        return SecurityStatusService.IsValidStatusFilePath(trimmed) && driveType(trimmed![..3]) != DriveType.Network
            ? trimmed
            : null;
    }
}
