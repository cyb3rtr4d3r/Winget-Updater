using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface ISettingsService
{
    string SettingsFilePath { get; }
    AppSettings Load();
    void Save(AppSettings settings);
}
