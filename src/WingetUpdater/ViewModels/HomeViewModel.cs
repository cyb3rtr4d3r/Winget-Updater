using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed record BackupJobDisplayItem(
    string JobName,
    string LastCompletedText,
    string LastRunResultText,
    string? WarningDetail,
    string? WarningDetailTooltip,
    bool IsWarning,
    bool IsError,
    bool IsRunning)
{
    public bool HasWarningDetail => !string.IsNullOrWhiteSpace(WarningDetail);
}

public sealed partial class HomeViewModel : ObservableObject
{
    public const int MaxTelemetrySamples = 60;
    public const double SparklineWidth = 200.0;
    public const double SparklineHeight = 42.0;
    public const string BackupVerificationNote = "Podle hlášení zálohovacího programu; obnovu ověřuje jen zkušební obnova.";

    private readonly MainViewModel _main;
    private readonly SecurityViewModel _security;
    private readonly HistoryViewModel _history;
    private readonly ISystemMetricsService _metricsService;
    private readonly IBackupStatusSource _backupStatusSource;
    private readonly Func<string> _machineNameProvider;
    private readonly Func<string> _osCaptionProvider;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    private readonly Queue<double> _cpuSamples = new();
    private readonly Queue<double> _memorySamples = new();
    private CpuTimesSample? _previousCpuSample;
    private int _telemetryTickCount;
    private bool _isSamplingTelemetry;
    private bool _isRefreshingBackup;

    public event Action? BackupSnapshotChanged;

    public HomeViewModel(
        MainViewModel main,
        SecurityViewModel security,
        HistoryViewModel history,
        Func<string>? machineNameProvider = null,
        Func<string>? osCaptionProvider = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        ISystemMetricsService? metricsService = null,
        IBackupStatusSource? backupStatusSource = null)
    {
        _main = main;
        _security = security;
        _history = history;
        _metricsService = metricsService ?? new SystemMetricsService();
        _backupStatusSource = backupStatusSource ?? new VeeamEventLogBackupSource();
        _machineNameProvider = machineNameProvider ?? (() => Environment.MachineName);
        _osCaptionProvider = osCaptionProvider ?? ResolveLocalOsSummary;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        _main.PropertyChanged += OnMainPropertyChanged;
        _security.PropertyChanged += OnSecurityPropertyChanged;
        _history.PropertyChanged += OnHistoryPropertyChanged;
        _main.Settings.BackupSettingsChanged += OnBackupSettingsChanged;
    }

    public string ComputerName =>
        _security.HasLoadedFacts && !string.Equals(_security.DeviceName, "nezjištěno", StringComparison.Ordinal)
            ? _security.DeviceName
            : _machineNameProvider();

    public string SystemSummary
    {
        get
        {
            string baseOs = _security.HasLoadedFacts && !string.Equals(_security.OsSummaryText, "nezjištěno", StringComparison.Ordinal)
                ? _security.OsSummaryText
                : _osCaptionProvider();

            return !string.IsNullOrWhiteSpace(UptimeText) && !string.Equals(UptimeText, "nezjištěno", StringComparison.Ordinal)
                ? $"{baseOs}. Běží {UptimeText}."
                : baseOs;
        }
    }

    public bool ShowSecurityCards => _security.IsConfigured;

    public string UpdatesHeadline
    {
        get
        {
            if (_main.IsLoading)
            {
                return "Kontroluji aktualizace…";
            }

            if (_main.IsUpdating)
            {
                return _main.ProgressLabel;
            }

            if (!string.IsNullOrWhiteSpace(_main.RefreshErrorMessage))
            {
                return "Kontrola aktualizací selhala";
            }

            if (_main.WasLastRefreshCancelled)
            {
                return "Kontrola aktualizací byla zrušena";
            }

            int count = _main.RemainingCount;
            if (_main.LastCheckedUtc is null && count == 0)
            {
                return "Aktualizace ještě nebyly zkontrolovány";
            }

            return count switch
            {
                0 when _main.SelectableCount > 0 => "Žádné aktualizace k instalaci",
                0 => "Všechny aplikace jsou aktuální",
                1 => "1 aktualizace k instalaci",
                <= 4 => $"{count} aktualizace k instalaci",
                _ => $"{count} aktualizací k instalaci"
            };
        }
    }

    public string UpdatesSubtext
    {
        get
        {
            if (_main.IsLoading)
            {
                return "Načítám dostupné aktualizace přes winget…";
            }

            if (!string.IsNullOrWhiteSpace(_main.RefreshErrorMessage))
            {
                return _main.RefreshErrorMessage;
            }

            if (_main.WasLastRefreshCancelled)
            {
                return "Spusťte kontrolu znovu na stránce Aktualizace.";
            }

            string checkedPart = _main.LastCheckedUtc is DateTimeOffset checkedAt
                ? $"Zkontrolováno {SecurityViewModel.FormatAge(checkedAt, _utcNowProvider())}."
                : "Ještě nezkontrolováno.";

            if (_main.UnknownVersionCount > 0)
            {
                checkedPart = $"Neznámá nainstalovaná verze: {_main.UnknownVersionCount}. {checkedPart}";
            }

            var remaining = _main.Packages.Where(p => p.IsVersionKnown && !p.IsPinned && p.Status != PackageUpgradeStatus.Succeeded).ToList();
            if (remaining.Count == 0)
            {
                return checkedPart;
            }

            var preview = remaining.Take(4).Select(p => p.Name).ToList();
            string names = string.Join(", ", preview);
            if (remaining.Count > 4)
            {
                names += $" a dalších {remaining.Count - 4}";
            }

            return $"{names}. {checkedPart}";
        }
    }

    public bool CanUpgradeAllFromHome =>
        !_main.IsLoading
        && !_main.IsUpdating
        && _main.Packages.Any(p => p.IsVersionKnown && !p.IsPinned && p.Status != PackageUpgradeStatus.Succeeded);

    public string AuditHeadline => _security.AuditHeadlineText;

    public string AuditSubtext => _security.AuditSubtext;

    public bool CanRunAuditFromHome => _security.CanRunAudit;

    public string CompactAntivirusState => _security.CompactAntivirusState;
    public SecurityStateKind CompactAntivirusStateKind => _security.CompactAntivirusStateKind;
    public string CompactFirewallState => _security.CompactFirewallState;
    public SecurityStateKind CompactFirewallStateKind => _security.CompactFirewallStateKind;
    public string CompactBitLockerLabel => _security.CompactBitLockerLabel;
    public string CompactBitLockerState => _security.CompactBitLockerState;
    public SecurityStateKind CompactBitLockerStateKind => _security.CompactBitLockerStateKind;
    public string CompactRdpState => _security.CompactRdpState;
    public SecurityStateKind CompactRdpStateKind => _security.CompactRdpStateKind;

    public IReadOnlyList<AuditLogItemViewModel> RecentHistory => _history.RecentEntries;

    public bool HasRecentHistory => RecentHistory.Count > 0;

    // --- Stage 2 Telemetry (F5.8, F5.11, F5.12, F5.13) ---
    [ObservableProperty]
    private bool _isTelemetryActive;

    [ObservableProperty]
    private string _cpuPercentText = "nezjištěno";

    [ObservableProperty]
    private PointCollection _cpuSparklinePoints = new();

    [ObservableProperty]
    private string _memoryUsedText = "nezjištěno";

    [ObservableProperty]
    private string _memoryTotalText = string.Empty;

    [ObservableProperty]
    private PointCollection _memorySparklinePoints = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SystemSummary))]
    private string _uptimeText = string.Empty;

    [ObservableProperty]
    private bool _showBatteryRow;

    [ObservableProperty]
    private string _batteryText = "nezjištěno";

    public ObservableCollection<DiskSpaceInfo> Disks { get; } = [];

    [ObservableProperty]
    private bool _hasDisks;

    public ObservableCollection<TopProcessMemoryItem> TopProcesses { get; } = [];

    [ObservableProperty]
    private bool _hasTopProcesses;

    public IReadOnlyList<double> CpuSampleHistory => _cpuSamples.ToList();

    public IReadOnlyList<double> MemorySampleHistory => _memorySamples.ToList();

    // --- Backup Status (F7.6, F7.7) ---
    public string BackupMode => _main.Settings.BackupMode;

    public bool ShowBackupCard => !string.Equals(BackupMode, "off", StringComparison.Ordinal);

    public bool IsBackupExternal => string.Equals(BackupMode, "external", StringComparison.Ordinal);

    public bool IsBackupAuto => string.Equals(BackupMode, "auto", StringComparison.Ordinal);

    public string BackupToolName => BackupSnapshot?.ToolName ?? _backupStatusSource.ToolName;

    public string BackupNoteText => BackupVerificationNote;

    [ObservableProperty]
    private BackupStatusSnapshot? _backupSnapshot;

    public ObservableCollection<BackupJobDisplayItem> BackupJobs { get; } = [];

    [ObservableProperty]
    private bool _hasBackupJobs;

    [ObservableProperty]
    private string _backupUnavailableText = "nezjištěno";

    public async Task RefreshBackupStatusAsync()
    {
        if (!IsBackupAuto || _isRefreshingBackup)
        {
            return;
        }

        _isRefreshingBackup = true;
        try
        {
            var snapshot = await Task.Run(() => _backupStatusSource.ReadStatus());
            ApplyBackupSnapshot(snapshot);
        }
        finally
        {
            _isRefreshingBackup = false;
        }
    }

    public void ApplyBackupSnapshot(BackupStatusSnapshot? snapshot)
    {
        BackupSnapshot = snapshot;
        RebuildBackupDisplayItems();
        OnPropertyChanged(nameof(BackupToolName));
        BackupSnapshotChanged?.Invoke();
    }

    private void RebuildBackupDisplayItems()
    {
        BackupJobs.Clear();
        var snapshot = BackupSnapshot;
        if (snapshot is null || snapshot.Availability != BackupSourceAvailability.Available || snapshot.Jobs.Count == 0)
        {
            HasBackupJobs = false;
            BackupUnavailableText = !string.IsNullOrWhiteSpace(snapshot?.AvailabilityReason)
                ? $"nezjištěno – {snapshot.AvailabilityReason}"
                : "nezjištěno";
            return;
        }

        DateTimeOffset nowUtc = _utcNowProvider();
        foreach (var job in snapshot.Jobs)
        {
            string completedText = job.LastCompletedAt is DateTimeOffset completedAt
                ? $"{SecurityViewModel.FormatLocalDateTime(completedAt)} ({SecurityViewModel.FormatAge(completedAt, nowUtc)})"
                : "nezjištěno";

            string resultText = job.LastRunResult switch
            {
                BackupJobResultKind.Success => "úspěch",
                BackupJobResultKind.Warning => "dokončeno s upozorněním",
                BackupJobResultKind.Error => "chyba",
                BackupJobResultKind.Running => "Záloha běží",
                _ => "nezjištěno"
            };

            BackupJobs.Add(new BackupJobDisplayItem(
                JobName: job.JobName,
                LastCompletedText: completedText,
                LastRunResultText: resultText,
                WarningDetail: job.WarningDetail,
                WarningDetailTooltip: job.WarningDetailFull ?? job.WarningDetail,
                IsWarning: job.LastRunResult == BackupJobResultKind.Warning,
                IsError: job.LastRunResult == BackupJobResultKind.Error,
                IsRunning: job.LastRunResult == BackupJobResultKind.Running));
        }

        HasBackupJobs = BackupJobs.Count > 0;
        BackupUnavailableText = string.Empty;
    }

    private void OnBackupSettingsChanged()
    {
        OnPropertyChanged(nameof(BackupMode));
        OnPropertyChanged(nameof(ShowBackupCard));
        OnPropertyChanged(nameof(IsBackupExternal));
        OnPropertyChanged(nameof(IsBackupAuto));

        if (IsBackupAuto)
        {
            _ = RefreshBackupStatusAsync();
        }
        else
        {
            BackupSnapshotChanged?.Invoke();
        }
    }

    public void StartTelemetry()
    {
        if (IsTelemetryActive)
        {
            return;
        }

        IsTelemetryActive = true;
        _telemetryTickCount = 0;
    }

    public void StopTelemetry()
    {
        IsTelemetryActive = false;
        _previousCpuSample = null;
    }

    public async Task SampleTelemetryTickAsync(bool forceDisks = false, bool forceProcesses = false)
    {
        if (!IsTelemetryActive || _isSamplingTelemetry)
        {
            return;
        }

        _isSamplingTelemetry = true;
        try
        {
            bool readDisks = forceDisks || _telemetryTickCount == 0 || _telemetryTickCount % 30 == 0;
            bool readProcesses = forceProcesses || _telemetryTickCount == 0 || _telemetryTickCount % 5 == 0;
            _telemetryTickCount++;

            var previousCpu = _previousCpuSample;

            var snapshot = await Task.Run(() =>
            {
                var cpuSample = _metricsService.ReadCpuTimes();
                double? cpuPercent = previousCpu.HasValue && cpuSample.HasValue
                    ? SystemMetricsService.ComputeCpuPercent(previousCpu.Value, cpuSample.Value)
                    : null;

                var memory = _metricsService.ReadMemory();
                var uptime = _metricsService.ReadUptime();
                var battery = _metricsService.ReadBattery();
                IReadOnlyList<DiskSpaceInfo>? disks = readDisks ? _metricsService.ReadFixedDisks() : null;
                IReadOnlyList<TopProcessMemoryItem>? topProcs = readProcesses ? _metricsService.ReadTopMemoryProcesses(3) : null;

                return (cpuSample, cpuPercent, memory, uptime, battery, disks, topProcs);
            });

            if (!IsTelemetryActive)
            {
                return;
            }

            _previousCpuSample = snapshot.cpuSample;

            if (snapshot.cpuPercent is double cpuPct)
            {
                CpuPercentText = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(cpuPct):0} %");
                EnqueueCapped(_cpuSamples, cpuPct);
                CpuSparklinePoints = BuildSparklinePoints(_cpuSamples.ToList(), SparklineWidth, SparklineHeight);
                OnPropertyChanged(nameof(CpuSampleHistory));
            }
            else
            {
                CpuPercentText = "nezjištěno";
            }

            if (snapshot.memory is { } mem)
            {
                var (usedGb, totalGb) = SystemMetricsService.FormatMemoryGb(mem);
                MemoryUsedText = usedGb;
                MemoryTotalText = totalGb;
                EnqueueCapped(_memorySamples, mem.UsedPercent);
                MemorySparklinePoints = BuildSparklinePoints(_memorySamples.ToList(), SparklineWidth, SparklineHeight);
                OnPropertyChanged(nameof(MemorySampleHistory));
            }
            else
            {
                MemoryUsedText = "nezjištěno";
                MemoryTotalText = string.Empty;
            }

            UptimeText = SystemMetricsService.FormatUptime(snapshot.uptime);

            switch (snapshot.battery.Kind)
            {
                case BatteryStatusKind.NoBattery:
                    ShowBatteryRow = false;
                    BatteryText = string.Empty;
                    break;
                case BatteryStatusKind.Unknown:
                    ShowBatteryRow = true;
                    BatteryText = "nezjištěno";
                    break;
                case BatteryStatusKind.Present:
                    ShowBatteryRow = true;
                    BatteryText = snapshot.battery.IsCharging
                        ? $"{snapshot.battery.Percent} %, nabíjí se"
                        : snapshot.battery.IsPluggedIn
                            ? $"{snapshot.battery.Percent} %, v zásuvce"
                            : $"{snapshot.battery.Percent} %";
                    break;
            }

            if (snapshot.disks is not null)
            {
                Disks.Clear();
                foreach (var d in snapshot.disks)
                {
                    Disks.Add(d);
                }
                HasDisks = Disks.Count > 0;
            }

            if (snapshot.topProcs is not null)
            {
                TopProcesses.Clear();
                foreach (var p in snapshot.topProcs)
                {
                    TopProcesses.Add(p);
                }
                HasTopProcesses = TopProcesses.Count > 0;
            }
        }
        finally
        {
            _isSamplingTelemetry = false;
        }
    }

    public static PointCollection BuildSparklinePoints(IReadOnlyList<double> samples, double width, double height)
    {
        var points = new PointCollection();
        if (samples.Count == 0 || width <= 0 || height <= 0)
        {
            return points;
        }

        const double padY = 3.0;
        double usableH = Math.Max(1.0, height - 2 * padY);

        if (samples.Count == 1)
        {
            double y = padY + usableH * (1.0 - Math.Clamp(samples[0], 0.0, 100.0) / 100.0);
            points.Add(new Point(0, y));
            points.Add(new Point(width, y));
            return points;
        }

        double stepX = width / (samples.Count - 1);
        for (int i = 0; i < samples.Count; i++)
        {
            double x = i * stepX;
            double pct = Math.Clamp(samples[i], 0.0, 100.0);
            double y = padY + usableH * (1.0 - pct / 100.0);
            points.Add(new Point(x, y));
        }

        return points;
    }

    private static void EnqueueCapped(Queue<double> queue, double value)
    {
        queue.Enqueue(value);
        while (queue.Count > MaxTelemetrySamples)
        {
            queue.Dequeue();
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpgradeAllFromHome))]
    private async Task UpgradeAllFromHomeAsync()
    {
        await _main.UpgradeAllFromHomeAsync();
    }

    [RelayCommand]
    private void GoToUpdates() => _main.NavigateTo(AppPage.Updates);

    [RelayCommand]
    private void GoToSecurity() => _main.NavigateTo(AppPage.Security);

    [RelayCommand]
    private void GoToHistory() => _main.NavigateTo(AppPage.History);

    [RelayCommand(CanExecute = nameof(CanRunAuditFromHome))]
    private async Task RunAuditFromHomeAsync()
    {
        _main.NavigateTo(AppPage.Security);
        await _security.RunAuditAsync();
    }

    public void RefreshRelativeTimes()
    {
        _security.RefreshRelativeTimes();
        RebuildBackupDisplayItems();
        OnPropertyChanged(nameof(UpdatesSubtext));
        OnPropertyChanged(nameof(AuditHeadline));
        OnPropertyChanged(nameof(AuditSubtext));
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.TotalCount)
            or nameof(MainViewModel.RemainingCount)
            or nameof(MainViewModel.SelectableCount)
            or nameof(MainViewModel.UnknownVersionCount)
            or nameof(MainViewModel.SelectedCount)
            or nameof(MainViewModel.PinnedCount)
            or nameof(MainViewModel.IsLoading)
            or nameof(MainViewModel.IsUpdating)
            or nameof(MainViewModel.ProgressLabel)
            or nameof(MainViewModel.LastCheckedUtc)
            or nameof(MainViewModel.RefreshErrorMessage)
            or nameof(MainViewModel.WasLastRefreshCancelled))
        {
            OnPropertyChanged(nameof(UpdatesHeadline));
            OnPropertyChanged(nameof(UpdatesSubtext));
            OnPropertyChanged(nameof(CanUpgradeAllFromHome));
            UpgradeAllFromHomeCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnSecurityPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowSecurityCards));
        OnPropertyChanged(nameof(ComputerName));
        OnPropertyChanged(nameof(SystemSummary));
        OnPropertyChanged(nameof(AuditHeadline));
        OnPropertyChanged(nameof(AuditSubtext));
        OnPropertyChanged(nameof(CanRunAuditFromHome));
        OnPropertyChanged(nameof(CompactAntivirusState));
        OnPropertyChanged(nameof(CompactAntivirusStateKind));
        OnPropertyChanged(nameof(CompactFirewallState));
        OnPropertyChanged(nameof(CompactFirewallStateKind));
        OnPropertyChanged(nameof(CompactBitLockerLabel));
        OnPropertyChanged(nameof(CompactBitLockerState));
        OnPropertyChanged(nameof(CompactBitLockerStateKind));
        OnPropertyChanged(nameof(CompactRdpState));
        OnPropertyChanged(nameof(CompactRdpStateKind));
        RunAuditFromHomeCommand.NotifyCanExecuteChanged();
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.RecentEntries) or nameof(HistoryViewModel.TotalCount))
        {
            OnPropertyChanged(nameof(RecentHistory));
            OnPropertyChanged(nameof(HasRecentHistory));
        }
    }

    private static string ResolveLocalOsSummary()
    {
        var ver = Environment.OSVersion.Version;
        string edition = ver.Build >= 22000 ? "Windows 11" : "Windows 10";
        return $"{edition}, sestavení {ver.Build}";
    }
}
