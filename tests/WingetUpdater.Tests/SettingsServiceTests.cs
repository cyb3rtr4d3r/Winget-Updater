using System.IO;
using WingetUpdater.Models;
using WingetUpdater.Services;
using Xunit;

namespace WingetUpdater.Tests;

public class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WingetUpdaterTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ReturnsDefaults()
    {
        var service = new SettingsService(Path.Combine(_tempDir, "missing.json"));

        var loaded = service.Load();

        Assert.True(loaded.UseSilent);
        Assert.True(loaded.AcceptPackageAgreements);
        Assert.False(loaded.IncludeUnknown);
        Assert.Equal("System", loaded.ThemePreference);
        Assert.Equal("Name", loaded.SortColumn);
        Assert.False(loaded.SortDescending);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllProperties()
    {
        string path = Path.Combine(_tempDir, "nested", "settings.json");
        var service = new SettingsService(path);

        var expected = new AppSettings
        {
            UseSilent = false,
            AcceptPackageAgreements = false,
            IncludeUnknown = true,
            ThemePreference = "Light",
            WindowWidth = 1280,
            WindowHeight = 820,
            WindowLeft = 100,
            WindowTop = 50,
            IsWindowMaximized = true,
            SortColumn = "Status",
            SortDescending = true
        };

        service.Save(expected);
        var actual = service.Load();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        string path = Path.Combine(_tempDir, "corrupted.json");
        File.WriteAllText(path, "{ not valid json !!!");

        var service = new SettingsService(path);
        var loaded = service.Load();

        Assert.True(loaded.UseSilent);
        Assert.Equal("System", loaded.ThemePreference);
    }

    [Fact]
    public void DefaultPath_UsesPortableSettingsWpfJsonNextToExecutable()
    {
        var service = new SettingsService();

        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "settings-wpf.json"),
            service.SettingsFilePath);
    }

    [Fact]
    public void Save_WritesCamelCaseJsonKeys()
    {
        string path = Path.Combine(_tempDir, "settings-wpf.json");
        var service = new SettingsService(path, Path.Combine(_tempDir, "fallback.json"));

        service.Save(new AppSettings { UseSilent = false, ThemePreference = "Dark" });
        string raw = File.ReadAllText(path);

        Assert.Contains("\"useSilent\": false", raw);
        Assert.Contains("\"themePreference\": \"Dark\"", raw);
    }
}
