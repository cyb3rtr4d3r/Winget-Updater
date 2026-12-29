using System.IO;
using System.Security;
using Microsoft.Win32;

namespace WingetUpdater.Services;

public interface IAutoStartService
{
    bool IsRegistered { get; }

    /// <summary>Also repairs an entry that points elsewhere.</summary>
    bool TryRegister();

    bool TryUnregister();
}

/// <summary>Starts the app hidden after sign-in through the user's own Run key; no administrator rights needed.</summary>
public sealed class AutoStartService(string? executablePath = null, string keyPath = AutoStartService.RunKeyPath) : IAutoStartService
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Winget-Updater";

    private readonly string? _executablePath = executablePath ?? Environment.ProcessPath;

    public string Command => $"\"{_executablePath}\" {Program.BackgroundArgument}";

    public bool IsRegistered
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(keyPath);
                return key?.GetValue(ValueName) is string;
            }
            catch (Exception ex) when (IsAccessProblem(ex))
            {
                return false;
            }
        }
    }

    public bool TryRegister()
    {
        if (string.IsNullOrWhiteSpace(_executablePath))
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (key.GetValue(ValueName) as string != Command)
            {
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            }

            return true;
        }
        catch (Exception ex) when (IsAccessProblem(ex))
        {
            return false;
        }
    }

    public bool TryUnregister()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (IsAccessProblem(ex))
        {
            return false;
        }
    }

    private static bool IsAccessProblem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException;
}
