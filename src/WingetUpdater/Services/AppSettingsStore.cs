using WingetUpdater.Models;

namespace WingetUpdater.Services;

/// <summary>
/// Single owner of <see cref="AppSettings"/> so multiple ViewModels can update
/// individual properties without overwriting each other's changes.
/// </summary>
public sealed class AppSettingsStore
{
    private readonly ISettingsService _settingsService;
    private readonly object _sync = new();
    private AppSettings _current;

    public AppSettingsStore(ISettingsService settingsService)
    {
        _settingsService = settingsService;
        var loaded = _settingsService.Load();
        _current = Normalize(loaded);
    }

    public AppSettings Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public AppSettings Update(Func<AppSettings, AppSettings> updater)
    {
        AppSettings updated;
        lock (_sync)
        {
            var next = updater(_current);
            updated = Normalize(next);
            _current = updated;
            _settingsService.Save(updated);
        }

        return updated;
    }

    private static AppSettings Normalize(AppSettings s) => s with
    {
        AccentSource = AppSettings.NormalizeAccentSource(s.AccentSource),
        BackupMode = AppSettings.NormalizeBackupMode(s.BackupMode),
        BackupMaxAgeDays = AppSettings.NormalizeBackupMaxAgeDays(s.BackupMaxAgeDays)
    };
}
