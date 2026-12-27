using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WingetUpdater.ViewModels;

public sealed record LibraryLicenseInfo(string Name, string License);

public sealed partial class AboutViewModel : ObservableObject
{
    public const string RepositoryUrl = "https://github.com/cyb3rtr4d3r/Winget-Updater";

    private readonly Func<string> _dataFolderProvider;
    private readonly Action<string> _openExternalAction;

    public AboutViewModel(
        string appVersionText,
        Func<string> dataFolderProvider,
        bool isInstalledMode = false,
        string? initialSelfUpdateStatus = null,
        Action<string>? openExternalAction = null)
    {
        AppVersionText = appVersionText;
        _dataFolderProvider = dataFolderProvider;
        _openExternalAction = openExternalAction ?? OpenExternalDefault;

        BuildCommitShort = ResolveShortCommitSha();
        InstallModeText = isInstalledMode ? "Nainstalovaná" : "Přenosná";
        DotNetVersionText = RuntimeInformation.FrameworkDescription;
        WindowsVersionText = ResolveWindowsVersion();
        _selfUpdateStatusText = string.IsNullOrWhiteSpace(initialSelfUpdateStatus)
            ? (isInstalledMode ? "Samoaktualizace připravena" : "Přenosná verze se neaktualizuje sama")
            : initialSelfUpdateStatus;
        ChangelogText = LoadEmbeddedChangelog();
    }

    public string AppName => "Winget-Updater";

    public string AppVersionText { get; }

    public string BuildCommitShort { get; }

    public string InstallModeText { get; }

    public string DotNetVersionText { get; }

    public string WindowsVersionText { get; }

    [ObservableProperty]
    private string _selfUpdateStatusText;

    public string ChangelogText { get; }

    public string RepoUrl => RepositoryUrl;

    public IReadOnlyList<LibraryLicenseInfo> Libraries { get; } =
    [
        new LibraryLicenseInfo("WPF-UI", "MIT"),
        new LibraryLicenseInfo("CommunityToolkit.Mvvm", "MIT"),
        new LibraryLicenseInfo("Velopack", "MIT")
    ];

    [RelayCommand]
    public void OpenRepository()
    {
        _openExternalAction(RepositoryUrl);
    }

    [RelayCommand]
    public void OpenDataFolder()
    {
        string folder = _dataFolderProvider();
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch
        {
            // Ignore directory creation errors and let shell open if possible.
        }

        _openExternalAction(folder);
    }

    public static string ResolveShortCommitSha(Assembly? assembly = null)
    {
        var asm = assembly ?? Assembly.GetExecutingAssembly();
        string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plus = info.IndexOf('+');
            if (plus >= 0 && plus + 1 < info.Length)
            {
                string sha = info[(plus + 1)..].Trim();
                if (sha.Length > 0)
                {
                    return sha.Length > 8 ? sha[..8] : sha;
                }
            }
        }

        return "neznámé";
    }

    public static string LoadEmbeddedChangelog(Assembly? assembly = null)
    {
        var asm = assembly ?? Assembly.GetExecutingAssembly();
        string? resourceName = asm
            .GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("CHANGELOG.md", StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            return "Seznam změn není v tomto sestavení k dispozici.";
        }

        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return "Seznam změn není v tomto sestavení k dispozici.";
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    private static string ResolveWindowsVersion()
    {
        var ver = Environment.OSVersion.Version;
        string edition = ver.Build >= 22000 ? "Windows 11" : "Windows 10";
        return $"{edition} (verze {ver.Major}.{ver.Minor}, sestavení {ver.Build})";
    }

    private static void OpenExternalDefault(string target)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        });
    }
}
