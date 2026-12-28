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
    private bool _savingSuspended;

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
            if (!_savingSuspended)
            {
                _settingsService.Save(updated);
            }
        }

        return updated;
    }

    /// <summary>
    /// Keeps an externally replaced settings file intact until restart: the values held in memory
    /// are stale and any later save (window placement on close included) would overwrite it.
    /// </summary>
    public void SuspendSaving()
    {
        lock (_sync)
        {
            _savingSuspended = true;
        }
    }

    private static AppSettings Normalize(AppSettings s) => s with
    {
        SecurityAgentMode = AppSettings.NormalizeSecurityAgentMode(s.SecurityAgentMode, s.SecurityAgentConfig),
        AccentSource = AppSettings.NormalizeAccentSource(s.AccentSource),
        BackupMode = AppSettings.NormalizeBackupMode(s.BackupMode),
        BackupMaxAgeDays = AppSettings.NormalizeBackupMaxAgeDays(s.BackupMaxAgeDays)
    };
}
