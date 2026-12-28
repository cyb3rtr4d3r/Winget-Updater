using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed record SecurityCardRow(
    string Label,
    string Value,
    SecurityStateKind State = SecurityStateKind.None);

public sealed record SecurityCardViewModel(string Title, IReadOnlyList<SecurityCardRow> Rows);

public sealed partial class SecurityViewModel : ObservableObject
{
    public const int StaleThresholdDays = 10;
    public static readonly TimeSpan DefaultAuditTimeout = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DefaultAuditPollInterval = TimeSpan.FromSeconds(2);

    private readonly ISecurityStatusService _service;
    private readonly Action<string?> _onConfigPathChanged;
    private readonly IAuditLogService? _auditLogService;
    private readonly Action? _onAuditRecorded;
    private readonly Func<string?> _automaticConfigPathProvider;
    private readonly Action _onAutomaticSelected;
    private readonly TimeSpan _auditTimeout;
    private readonly TimeSpan _auditPollInterval;

    private SecurityAgentConfig? _loadedConfig;
    private SecurityStatus? _lastStatus;
    private CancellationTokenSource? _auditCts;
    private CancellationTokenSource? _refreshCts;
    private Task? _inFlightRefreshTask;
    private int _configGeneration;

    public SecurityViewModel(
        ISecurityStatusService service,
        string? initialConfigPath = null,
        Action<string?>? onConfigPathChanged = null,
        TimeSpan? auditTimeout = null,
        TimeSpan? auditPollInterval = null,
        IAuditLogService? auditLogService = null,
        Action? onAuditRecorded = null,
        string? mode = null,
        Func<string?>? automaticConfigPathProvider = null,
        Action? onAutomaticSelected = null)
    {
        _automaticConfigPathProvider = automaticConfigPathProvider ?? (() => null);
        _onAutomaticSelected = onAutomaticSelected ?? (() => { });
        _configMode = AppSettings.NormalizeSecurityAgentMode(mode, initialConfigPath);
        _service = service;
        _onConfigPathChanged = onConfigPathChanged ?? (_ => { });
        _auditLogService = auditLogService;
        _onAuditRecorded = onAuditRecorded;
        _auditTimeout = auditTimeout ?? DefaultAuditTimeout;
        _auditPollInterval = auditPollInterval ?? DefaultAuditPollInterval;
        _configFilePath = _configMode switch
        {
            "auto" => _automaticConfigPathProvider(),
            "file" => initialConfigPath?.Trim(),
            _ => null
        };
        IsRunningAsAdministrator = _service.IsRunningAsAdministrator();
    }

    public SecurityStatus? LastLoadedStatus => _lastStatus;

    public DateTimeOffset UtcNow => _service.UtcNow;

    public ObservableCollection<SecurityCardViewModel> Cards { get; } = [];

    public ObservableCollection<SecurityCardViewModel> LeftColumnCards { get; } = [];

    public ObservableCollection<SecurityCardViewModel> RightColumnCards { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    [NotifyPropertyChangedFor(nameof(ShowUnconfiguredState))]
    [NotifyPropertyChangedFor(nameof(ConfigFileDisplay))]
    [NotifyPropertyChangedFor(nameof(ConfigModeText))]
    private string? _configFilePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutomaticMode))]
    [NotifyPropertyChangedFor(nameof(CanUseAutomaticMode))]
    [NotifyPropertyChangedFor(nameof(CanDisconnect))]
    [NotifyPropertyChangedFor(nameof(ConfigModeText))]
    private string _configMode;

    public bool IsAutomaticMode => ConfigMode == "auto";

    public bool CanUseAutomaticMode => !IsAutomaticMode;

    public bool CanDisconnect => ConfigMode != "off";

    public string ConfigModeText => ConfigMode switch
    {
        "auto" => IsConfigured ? "Automaticky" : "Automaticky – audit na tomto počítači nenalezen",
        "file" => "Ručně vybraný soubor",
        _ => "Odpojeno"
    };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConfigFilePath);

    public bool ShowUnconfiguredState => !IsConfigured;

    public string ConfigFileDisplay => SecurityStatusService.TruncateText(ConfigFilePath) ?? "Nenastaveno";

    public bool IsRunningAsAdministrator { get; }

    public string? AdminWarningMessage => IsRunningAsAdministrator
        ? "Aplikace běží jako správce. Spouštění auditu je z bezpečnostních důvodů vypnuté."
        : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunAudit))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunAudit))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    private bool _isAuditRunning;

    [ObservableProperty]
    private string _auditProgressText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAuditError))]
    private string? _auditErrorMessage;

    public bool HasAuditError => !string.IsNullOrWhiteSpace(AuditErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrimaryStateMessage))]
    private string? _primaryStateMessage;

    public bool HasPrimaryStateMessage => !string.IsNullOrWhiteSpace(PrimaryStateMessage);

    [ObservableProperty]
    private bool _hasLoadedFacts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastAttemptFailed))]
    private string? _lastAttemptFailedMessage;

    public bool HasLastAttemptFailed => !string.IsNullOrWhiteSpace(LastAttemptFailedMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStaleDataWarning))]
    private string? _staleDataMessage;

    public bool HasStaleDataWarning => !string.IsNullOrWhiteSpace(StaleDataMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeliveryPendingWarning))]
    private string? _deliveryPendingMessage;

    public bool HasDeliveryPendingWarning => !string.IsNullOrWhiteSpace(DeliveryPendingMessage);

    [ObservableProperty]
    private string _deviceName = "nezjištěno";

    [ObservableProperty]
    private string _collectedAtText = "nezjištěno";

    [ObservableProperty]
    private string _collectedAgeText = "nezjištěno";

    [ObservableProperty]
    private string _osSummaryText = "nezjištěno";

    [ObservableProperty]
    private string _collectionHeaderSummary = string.Empty;

    [ObservableProperty]
    private string _auditHeadlineText = "Čeká na první audit";

    [ObservableProperty]
    private string _auditSubtext = string.Empty;

    [ObservableProperty]
    private string _compactAntivirusState = "nezjištěno";

    [ObservableProperty]
    private SecurityStateKind _compactAntivirusStateKind = SecurityStateKind.Unknown;

    [ObservableProperty]
    private string _compactFirewallState = "nezjištěno";

    [ObservableProperty]
    private SecurityStateKind _compactFirewallStateKind = SecurityStateKind.Unknown;

    [ObservableProperty]
    private string _compactBitLockerLabel = "Šifrování disku";

    [ObservableProperty]
    private string _compactBitLockerState = "nezjištěno";

    [ObservableProperty]
    private SecurityStateKind _compactBitLockerStateKind = SecurityStateKind.Unknown;

    [ObservableProperty]
    private string _compactRdpState = "nezjištěno";

    [ObservableProperty]
    private SecurityStateKind _compactRdpStateKind = SecurityStateKind.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortalUrl))]
    [NotifyPropertyChangedFor(nameof(PortalButtonText))]
    private string? _portalUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortalUrl))]
    [NotifyPropertyChangedFor(nameof(PortalButtonText))]
    private string? _portalDomain;

    public bool HasPortalUrl => !string.IsNullOrWhiteSpace(PortalUrl) && !string.IsNullOrWhiteSpace(PortalDomain);

    public string PortalButtonText => HasPortalUrl ? $"Portál ({PortalDomain})" : "Portál";

    public bool CanRefresh => !IsAuditRunning && !IsLoading;

    public bool CanRunAudit =>
        !IsRunningAsAdministrator
        && !IsAuditRunning
        && !IsLoading
        && _loadedConfig is not null
        && SecurityStatusService.IsValidTaskName(_loadedConfig.TaskName);

    partial void OnPrimaryStateMessageChanged(string? value)
    {
        if (!HasLoadedFacts && !string.IsNullOrWhiteSpace(value))
        {
            AuditHeadlineText = value;
        }
    }

    partial void OnIsAuditRunningChanged(bool value)
    {
        if (value)
        {
            AuditHeadlineText = "Audit právě běží…";
        }
        else if (_lastStatus is not null)
        {
            UpdateSummaries(_lastStatus);
        }
        else if (!string.IsNullOrWhiteSpace(PrimaryStateMessage))
        {
            AuditHeadlineText = PrimaryStateMessage;
        }
    }

    /// <summary>Uses a manually chosen file; <c>null</c> disconnects the audit.</summary>
    public Task SetConfigPathAsync(string? path)
    {
        string? normalized = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        return SwitchConfigAsync(normalized is null ? "off" : "file", normalized, () => _onConfigPathChanged(normalized));
    }

    /// <summary>Uses the configuration registered by the audit installer, also when it appears later.</summary>
    [RelayCommand]
    public Task UseAutomaticConfigAsync() =>
        SwitchConfigAsync("auto", _automaticConfigPathProvider(), _onAutomaticSelected);

    private async Task SwitchConfigAsync(string mode, string? path, Action save)
    {
        CancelAudit();
        _configGeneration++;
        _refreshCts?.Cancel();
        _inFlightRefreshTask = null;

        ConfigMode = mode;
        ConfigFilePath = path;
        save();

        if (IsConfigured)
        {
            await RefreshAsync();
        }
        else
        {
            ClearState();
        }
    }

    [RelayCommand]
    public Task RefreshAsync()
    {
        if (_inFlightRefreshTask is { IsCompleted: false } existing)
        {
            return existing;
        }

        if (IsAutomaticMode && !IsAuditRunning)
        {
            ConfigFilePath = _automaticConfigPathProvider();
        }

        int generation = _configGeneration;
        string? targetPath = ConfigFilePath;
        _refreshCts?.Dispose();
        _refreshCts = new CancellationTokenSource();
        var task = RefreshCoreAsync(generation, targetPath, _refreshCts.Token);
        _inFlightRefreshTask = task;
        return task;
    }

    private async Task RefreshCoreAsync(int generation, string? targetPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            if (generation == _configGeneration)
            {
                ClearState();
            }
            return;
        }

        IsLoading = true;
        AuditErrorMessage = null;
        RunAuditCommand.NotifyCanExecuteChanged();

        try
        {
            var configResult = await _service.LoadConfigAsync(targetPath, cancellationToken);
            if (generation != _configGeneration)
            {
                return;
            }

            if (configResult.Status != SecurityLoadStatus.Ok || configResult.Config is null)
            {
                _loadedConfig = null;
                _lastStatus = null;
                OnPropertyChanged(nameof(LastLoadedStatus));
                PortalUrl = null;
                PortalDomain = null;
                ClearFactsOnly();
                PrimaryStateMessage = MapConfigLoadStatusMessage(configResult.Status, configResult.ErrorMessage);
                return;
            }

            _loadedConfig = configResult.Config;
            ApplyPortalUrl(_loadedConfig.PortalUrl);

            var statusResult = await _service.LoadStatusAsync(_loadedConfig.StatusFile!, cancellationToken);
            if (generation != _configGeneration)
            {
                return;
            }

            ApplyStatusLoadResult(statusResult);
        }
        catch (OperationCanceledException)
        {
            // Cancelled because config path changed or was disconnected.
        }
        finally
        {
            if (generation == _configGeneration)
            {
                IsLoading = false;
                _inFlightRefreshTask = null;
                OnPropertyChanged(nameof(CanRunAudit));
                RunAuditCommand.NotifyCanExecuteChanged();
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAudit))]
    public async Task RunAuditAsync()
    {
        if (IsAuditRunning)
        {
            return;
        }

        if (_inFlightRefreshTask is { IsCompleted: false } pendingRefresh)
        {
            await pendingRefresh;
        }
        else if (_loadedConfig is null && IsConfigured)
        {
            await RefreshAsync();
        }

        if (IsRunningAsAdministrator)
        {
            AuditErrorMessage = "Audit nelze spustit, protože aplikace běží jako správce.";
            return;
        }

        if (!IsConfigured)
        {
            AuditErrorMessage = "Konfigurace auditu (gui.json) není nastavena.";
            return;
        }

        if (_loadedConfig?.TaskName is null
            || _loadedConfig.StatusFile is null
            || !SecurityStatusService.IsValidTaskName(_loadedConfig.TaskName))
        {
            AuditErrorMessage = PrimaryStateMessage ?? "Audit nelze spustit: konfigurace není platná.";
            return;
        }

        IsAuditRunning = true;
        AuditErrorMessage = null;
        AuditProgressText = "Spouštím naplánovanou úlohu auditu…";
        RunAuditCommand.NotifyCanExecuteChanged();

        DateTimeOffset? baselineAttemptAt = _lastStatus?.LastAttempt?.At;
        DateTimeOffset startedUtc = _service.UtcNow;

        _auditCts?.Dispose();
        _auditCts = new CancellationTokenSource();
        var ct = _auditCts.Token;

        var stopwatch = Stopwatch.StartNew();
        string auditStatus = "failed";
        int auditExitCode = -1;
        string? auditError = null;

        try
        {
            var preRunStatus = await _service.LoadStatusAsync(_loadedConfig.StatusFile, ct);
            if (preRunStatus.Status == SecurityLoadStatus.Ok && preRunStatus.Data is not null)
            {
                baselineAttemptAt = preRunStatus.Data.LastAttempt?.At;
            }

            var runResult = await _service.RunAuditTaskAsync(_loadedConfig.TaskName, ct);
            auditExitCode = runResult.ExitCode;
            if (!runResult.Started || runResult.ExitCode != 0)
            {
                string detail = SecurityStatusService.TruncateText(runResult.ErrorMessage)
                    ?? $"Kód ukončení {runResult.ExitCode}";
                AuditErrorMessage = $"Spuštění auditu selhalo: {detail}";
                auditStatus = "failed";
                auditError = detail;
                return;
            }

            AuditProgressText = "Audit běží, čekám na aktualizaci výsledku…";

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                TimeSpan elapsed = _service.UtcNow - startedUtc;
                if (elapsed >= _auditTimeout)
                {
                    AuditErrorMessage = "Časový limit auditu vypršel (10 min).";
                    auditStatus = "failed";
                    auditError = AuditErrorMessage;
                    return;
                }

                await _service.DelayAsync(_auditPollInterval, ct);

                var statusResult = await _service.LoadStatusAsync(_loadedConfig.StatusFile, ct);
                if (statusResult.Status == SecurityLoadStatus.Ok
                    && statusResult.Data?.LastAttempt?.At is DateTimeOffset newAttemptAt
                    && (baselineAttemptAt is null || newAttemptAt > baselineAttemptAt.Value))
                {
                    ApplyStatusLoadResult(statusResult);
                    if (statusResult.Data.LastAttempt?.Ok == false)
                    {
                        auditStatus = "failed";
                        auditError = SecurityStatusService.TruncateText(statusResult.Data.LastAttempt.Error) ?? "Audit selhal";
                    }
                    else
                    {
                        auditStatus = "succeeded";
                        auditExitCode = 0;
                    }
                    return;
                }

                if (statusResult.Status == SecurityLoadStatus.UnsupportedSchema)
                {
                    ApplyStatusLoadResult(statusResult);
                    auditStatus = "failed";
                    auditError = "Nepodporovaná verze schématu";
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            auditStatus = "cancelled";
            auditError = "Zrušeno uživatelem";
        }
        catch (Exception ex)
        {
            string msg = SecurityStatusService.TruncateText(ex.Message) ?? "neznámá chyba";
            AuditErrorMessage = $"Spuštění auditu selhalo: {msg}";
            auditStatus = "failed";
            auditError = msg;
        }
        finally
        {
            stopwatch.Stop();
            RecordAuditLog(auditStatus, auditExitCode, stopwatch.ElapsedMilliseconds, auditError);
            IsAuditRunning = false;
            AuditProgressText = string.Empty;
            OnPropertyChanged(nameof(CanRunAudit));
            RunAuditCommand.NotifyCanExecuteChanged();
        }
    }

    private void RecordAuditLog(string status, int exitCode, long durationMs, string? errorMessage)
    {
        if (_auditLogService is null)
        {
            return;
        }

        _auditLogService.Append(new AuditLogEntry
        {
            Timestamp = _service.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Variant = "wpf",
            Action = "audit",
            PackageId = string.Empty,
            PackageName = string.Empty,
            FromVersion = null,
            ToVersion = null,
            Source = string.Empty,
            Status = status,
            ExitCode = exitCode,
            DurationMs = durationMs,
            ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? null : errorMessage
        });

        _onAuditRecorded?.Invoke();
    }

    [RelayCommand]
    public void CancelAudit()
    {
        if (_auditCts is { IsCancellationRequested: false })
        {
            _auditCts.Cancel();
        }
    }

    [RelayCommand]
    public void OpenPortal()
    {
        if (HasPortalUrl && PortalUrl is not null)
        {
            _service.OpenPortalUrl(PortalUrl);
        }
    }

    private void ApplyStatusLoadResult(SecurityStatusLoadResult result)
    {
        if (result.Status != SecurityLoadStatus.Ok || result.Data is null)
        {
            _lastStatus = null;
            OnPropertyChanged(nameof(LastLoadedStatus));
            ClearFactsOnly();
            PrimaryStateMessage = MapLoadStatusMessage(result.Status, result.ErrorMessage);
            return;
        }

        var data = result.Data;
        _lastStatus = data;
        OnPropertyChanged(nameof(LastLoadedStatus));
        PrimaryStateMessage = null;
        HasLoadedFacts = true;

        if (data.LastAttempt?.Ok == false)
        {
            string err = SecurityStatusService.TruncateText(data.LastAttempt.Error) ?? "neznámá chyba";
            LastAttemptFailedMessage = $"Poslední pokus selhal: {err}";
        }
        else
        {
            LastAttemptFailedMessage = null;
        }

        DeliveryPendingMessage = data.LastAttempt?.Delivered == false
            ? "Výsledek zatím neodešel"
            : null;

        DeviceName = SecurityStatusService.TruncateText(data.Device) ?? "nezjištěno";
        CollectedAtText = FormatLocalDateTime(data.CollectedAt);
        CollectedAgeText = FormatAge(data.CollectedAt, _service.UtcNow);
        StaleDataMessage = FormatStaleWarning(data.CollectedAt, _service.UtcNow);
        OsSummaryText = FormatOsSummary(data.Os);

        UpdateSummaries(data);
        RebuildCards(data);
    }

    private void UpdateSummaries(SecurityStatus data)
    {
        string deliveryText = data.LastAttempt?.Ok == false
            ? "Poslední pokus selhal."
            : data.LastAttempt?.Delivered switch
            {
                true => "Výsledek odeslán.",
                false => "Výsledek zatím neodešel.",
                null => string.Empty
            };

        string rebootText = data.Updates?.RebootPending switch
        {
            true => "Čeká na restart.",
            false => "Restart není potřeba.",
            null => "Restart: nezjištěno."
        };

        if (!IsAuditRunning)
        {
            AuditHeadlineText = data.CollectedAt is not null
                ? $"Audit {CollectedAgeText}"
                : "Audit bez času sběru";
        }

        AuditSubtext = string.IsNullOrWhiteSpace(deliveryText)
            ? rebootText
            : $"{deliveryText} {rebootText}";

        CollectionHeaderSummary = data.CollectedAt is not null
            ? string.IsNullOrWhiteSpace(deliveryText)
                ? $"Sběr {CollectedAtText}, {CollectedAgeText}."
                : $"Sběr {CollectedAtText}, {CollectedAgeText}. {deliveryText}"
            : deliveryText;

        // Compact summaries for Home page (with explicit SecurityStateKind)
        if (data.Antivirus is { Count: > 0 })
        {
            if (data.Antivirus.Any(a => a.Enabled == true))
            {
                CompactAntivirusState = "zapnuto";
                CompactAntivirusStateKind = SecurityStateKind.Enabled;
            }
            else if (data.Antivirus.All(a => a.Enabled == false))
            {
                CompactAntivirusState = "vypnuto";
                CompactAntivirusStateKind = SecurityStateKind.Disabled;
            }
            else
            {
                CompactAntivirusState = "nezjištěno";
                CompactAntivirusStateKind = SecurityStateKind.Unknown;
            }
        }
        else if (data.Defender is not null)
        {
            CompactAntivirusState = FormatBoolState(data.Defender.Realtime);
            CompactAntivirusStateKind = ToStateKind(data.Defender.Realtime);
        }
        else
        {
            CompactAntivirusState = "nezjištěno";
            CompactAntivirusStateKind = SecurityStateKind.Unknown;
        }

        if (data.Firewall is { } fw)
        {
            bool?[] profiles = [fw.Domain, fw.Private, fw.Public];
            if (profiles.All(p => p == true))
            {
                CompactFirewallState = "zapnuto";
                CompactFirewallStateKind = SecurityStateKind.Enabled;
            }
            else if (profiles.All(p => p == false))
            {
                CompactFirewallState = "vypnuto";
                CompactFirewallStateKind = SecurityStateKind.Disabled;
            }
            else if (profiles.Any(p => p is not null))
            {
                CompactFirewallState = "částečně";
                CompactFirewallStateKind = SecurityStateKind.Partial;
            }
            else
            {
                CompactFirewallState = "nezjištěno";
                CompactFirewallStateKind = SecurityStateKind.Unknown;
            }
        }
        else
        {
            CompactFirewallState = "nezjištěno";
            CompactFirewallStateKind = SecurityStateKind.Unknown;
        }

        if (data.Bitlocker is { Count: > 0 })
        {
            var primary = data.Bitlocker.FirstOrDefault(v =>
                string.Equals(v.Mount, "C:", StringComparison.OrdinalIgnoreCase)) ?? data.Bitlocker[0];
            string mount = SecurityStatusService.TruncateText(primary.Mount) ?? "disku";
            CompactBitLockerLabel = $"Šifrování {mount}";
            CompactBitLockerState = FormatBitLockerProtection(primary.Protection);
            CompactBitLockerStateKind = BitLockerToStateKind(primary.Protection);
        }
        else
        {
            CompactBitLockerLabel = "Šifrování disku";
            CompactBitLockerState = "nezjištěno";
            CompactBitLockerStateKind = SecurityStateKind.Unknown;
        }

        if (data.Rdp?.Enabled == true)
        {
            CompactRdpState = data.Rdp.Nla switch
            {
                true => "zapnuto, s NLA",
                false => "zapnuto, bez NLA",
                null => "zapnuto"
            };
            CompactRdpStateKind = SecurityStateKind.Enabled;
        }
        else
        {
            CompactRdpState = FormatBoolState(data.Rdp?.Enabled);
            CompactRdpStateKind = ToStateKind(data.Rdp?.Enabled);
        }
    }

    private void RebuildCards(SecurityStatus data)
    {
        Cards.Clear();
        LeftColumnCards.Clear();
        RightColumnCards.Clear();

        // 1. Ochrana (Antivir deduplicated, Defender, Firewall)
        var protectionRows = new List<SecurityCardRow>();
        if (data.Antivirus is { Count: > 0 })
        {
            var seenAntivirus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var av in data.Antivirus)
            {
                string name = SecurityStatusService.TruncateText(av.Name) ?? "Neznámý antivir";
                string state = FormatBoolState(av.Enabled);
                if (av.Outdated is bool outdated)
                {
                    state += outdated ? ", zastaralý" : ", aktuální";
                }

                string dedupKey = $"{name}\u001F{state}";
                if (seenAntivirus.Add(dedupKey))
                {
                    protectionRows.Add(new SecurityCardRow(name, state, ToStateKind(av.Enabled)));
                }
            }
        }

        if (data.Defender is not null)
        {
            protectionRows.Add(new SecurityCardRow(
                "Defender – ochrana v reálném čase",
                FormatBoolState(data.Defender.Realtime),
                ToStateKind(data.Defender.Realtime)));
            protectionRows.Add(new SecurityCardRow(
                "Defender – signatury",
                FormatLocalDateTime(data.Defender.Signatures),
                SecurityStateKind.None));
        }

        if (protectionRows.Count == 0)
        {
            protectionRows.Add(new SecurityCardRow("Antivir", "nezjištěno", SecurityStateKind.Unknown));
        }

        protectionRows.Add(new SecurityCardRow("Firewall: doména", FormatBoolState(data.Firewall?.Domain), ToStateKind(data.Firewall?.Domain)));
        protectionRows.Add(new SecurityCardRow("Firewall: privátní síť", FormatBoolState(data.Firewall?.Private), ToStateKind(data.Firewall?.Private)));
        protectionRows.Add(new SecurityCardRow("Firewall: veřejná síť", FormatBoolState(data.Firewall?.Public), ToStateKind(data.Firewall?.Public)));

        var protectionCard = new SecurityCardViewModel("Ochrana", protectionRows);
        Cards.Add(protectionCard);

        // 2. Systém a data (Šifrování disku, Windows Update, restart, zastaralé programy)
        var systemRows = new List<SecurityCardRow>();
        if (data.Bitlocker is { Count: > 0 })
        {
            foreach (var vol in data.Bitlocker)
            {
                string mount = SecurityStatusService.TruncateText(vol.Mount) ?? "Svazek";
                systemRows.Add(new SecurityCardRow(
                    $"Šifrování {mount}",
                    FormatBitLockerProtection(vol.Protection),
                    BitLockerToStateKind(vol.Protection)));
            }
        }
        else
        {
            systemRows.Add(new SecurityCardRow("Šifrování disku", "nezjištěno", SecurityStateKind.Unknown));
        }

        systemRows.Add(new SecurityCardRow("Poslední aktualizace Windows", FormatLocalDateTime(data.Updates?.LastInstall), SecurityStateKind.None));
        systemRows.Add(new SecurityCardRow("Čeká na restart", FormatYesNoState(data.Updates?.RebootPending), SecurityStateKind.None));
        systemRows.Add(new SecurityCardRow(
            "Zastaralé programy",
            data.OutdatedCount.HasValue
                ? data.OutdatedCount.Value.ToString(CultureInfo.InvariantCulture)
                    + (data.UnknownCount > 0 ? $", neznámá verze: {data.UnknownCount}" : string.Empty)
                : "nezjištěno",
            SecurityStateKind.None));

        var systemCard = new SecurityCardViewModel("Systém a data", systemRows);
        Cards.Add(systemCard);

        // 3. Vzdálený přístup (RDP, NLA, SMBv1)
        var remoteCard = new SecurityCardViewModel("Vzdálený přístup",
        [
            new SecurityCardRow("Vzdálená plocha", FormatBoolState(data.Rdp?.Enabled), ToStateKind(data.Rdp?.Enabled)),
            new SecurityCardRow("Ověření NLA", FormatBoolState(data.Rdp?.Nla), ToStateKind(data.Rdp?.Nla)),
            new SecurityCardRow("SMBv1", FormatBoolState(data.Smb1), ToStateKind(data.Smb1))
        ]);
        Cards.Add(remoteCard);

        // 4. Optional: Zdraví počítače (F5.14) — hidden when all 5 keys are missing/null
        var healthCard = BuildComputerHealthCard(data);
        if (healthCard is not null)
        {
            Cards.Add(healthCard);
        }

        // Balance into 2 independent columns so shorter cards never stretch with empty space (A6)
        LeftColumnCards.Add(protectionCard);
        RightColumnCards.Add(systemCard);
        LeftColumnCards.Add(remoteCard);
        if (healthCard is not null)
        {
            RightColumnCards.Add(healthCard);
        }
    }

    private static SecurityCardViewModel? BuildComputerHealthCard(SecurityStatus data)
    {
        bool hasAnyKey = data.Disks is not null
            || data.Crashes is not null
            || data.SecureBoot is not null
            || data.Tpm is not null
            || data.Battery is not null;

        if (!hasAnyKey)
        {
            return null;
        }

        var rows = new List<SecurityCardRow>();

        if (data.Disks is { Count: > 0 })
        {
            foreach (var disk in data.Disks)
            {
                string name = SecurityStatusService.TruncateText(disk.Name) ?? "Disk";
                if (disk.SizeGb is double sizeGb && sizeGb > 0)
                {
                    name = string.Create(CultureInfo.InvariantCulture, $"{name} ({Math.Round(sizeGb):0} GB)");
                }

                string healthText = FormatDiskHealth(disk.Health);
                if (disk.Wear is int wear)
                {
                    healthText += $", opotřebení {wear} %";
                }

                rows.Add(new SecurityCardRow(name, healthText, SecurityStateKind.None));
            }
        }
        else
        {
            rows.Add(new SecurityCardRow("Disky", "nezjištěno", SecurityStateKind.None));
        }

        string restartsLabel = data.Crashes?.Days is int restartDays
            ? $"Restarty bez řádného vypnutí (za {restartDays} dní)"
            : "Restarty bez řádného vypnutí";
        string restartsValue = data.Crashes?.Unexpected is int unexpected
            ? unexpected.ToString(CultureInfo.InvariantCulture)
            : "nezjištěno";
        rows.Add(new SecurityCardRow(restartsLabel, restartsValue, SecurityStateKind.None));

        string bsodLabel = data.Crashes?.Days is int bsodDays
            ? $"Modré obrazovky (za {bsodDays} dní)"
            : "Modré obrazovky";
        string bsodValue = data.Crashes?.Bluescreen is int bluescreen
            ? bluescreen.ToString(CultureInfo.InvariantCulture)
            : "nezjištěno";
        rows.Add(new SecurityCardRow(bsodLabel, bsodValue, SecurityStateKind.None));

        rows.Add(new SecurityCardRow("Secure Boot", FormatBoolState(data.SecureBoot), ToStateKind(data.SecureBoot)));

        var (tpmText, tpmKind) = FormatTpm(data.Tpm);
        rows.Add(new SecurityCardRow("TPM", tpmText, tpmKind));

        if (data.Battery?.HealthPct is int healthPct)
        {
            rows.Add(new SecurityCardRow("Zdraví baterie", $"{healthPct} %", SecurityStateKind.None));
        }

        return new SecurityCardViewModel("Zdraví počítače", rows);
    }

    public static SecurityStateKind ToStateKind(bool? value) => value switch
    {
        true => SecurityStateKind.Enabled,
        false => SecurityStateKind.Disabled,
        null => SecurityStateKind.Unknown
    };

    public static SecurityStateKind BitLockerToStateKind(string? protection)
    {
        if (string.Equals(protection, "On", StringComparison.OrdinalIgnoreCase))
        {
            return SecurityStateKind.Enabled;
        }

        if (string.Equals(protection, "Off", StringComparison.OrdinalIgnoreCase))
        {
            return SecurityStateKind.Disabled;
        }

        return SecurityStateKind.Unknown;
    }

    public static string FormatDiskHealth(string? health)
    {
        if (string.Equals(health, "Healthy", StringComparison.OrdinalIgnoreCase))
        {
            return "v pořádku";
        }

        if (string.Equals(health, "Warning", StringComparison.OrdinalIgnoreCase))
        {
            return "varování";
        }

        if (string.Equals(health, "Unhealthy", StringComparison.OrdinalIgnoreCase))
        {
            return "porucha";
        }

        return "nezjištěno";
    }

    public static (string Text, SecurityStateKind Kind) FormatTpm(SecurityTpmInfo? tpm)
    {
        if (tpm is null)
        {
            return ("nezjištěno", SecurityStateKind.Unknown);
        }

        return (tpm.Present, tpm.Ready) switch
        {
            (true, true) => ("zapnuto", SecurityStateKind.Enabled),
            (true, false) => ("nepřipraven", SecurityStateKind.Partial),
            (true, null) => ("nezjištěno", SecurityStateKind.Unknown),
            (false, _) => ("nenalezen", SecurityStateKind.Disabled),
            _ => ("nezjištěno", SecurityStateKind.Unknown)
        };
    }

    private void ApplyPortalUrl(string? url)
    {
        if (SecurityStatusService.IsValidPortalUrl(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            PortalUrl = url;
            PortalDomain = SecurityStatusService.TruncateText(uri.Host);
        }
        else
        {
            PortalUrl = null;
            PortalDomain = null;
        }
    }

    private void ClearState()
    {
        IsLoading = false;
        _loadedConfig = null;
        _lastStatus = null;
        OnPropertyChanged(nameof(LastLoadedStatus));
        PortalUrl = null;
        PortalDomain = null;
        PrimaryStateMessage = null;
        AuditErrorMessage = null;
        ClearFactsOnly();
        OnPropertyChanged(nameof(CanRunAudit));
        RunAuditCommand.NotifyCanExecuteChanged();
    }

    private void ClearFactsOnly()
    {
        HasLoadedFacts = false;
        LastAttemptFailedMessage = null;
        StaleDataMessage = null;
        DeliveryPendingMessage = null;
        DeviceName = "nezjištěno";
        CollectedAtText = "nezjištěno";
        CollectedAgeText = "nezjištěno";
        OsSummaryText = "nezjištěno";
        CollectionHeaderSummary = string.Empty;
        AuditHeadlineText = PrimaryStateMessage ?? "Čeká na první audit";
        AuditSubtext = string.Empty;
        CompactAntivirusState = "nezjištěno";
        CompactAntivirusStateKind = SecurityStateKind.Unknown;
        CompactFirewallState = "nezjištěno";
        CompactFirewallStateKind = SecurityStateKind.Unknown;
        CompactBitLockerLabel = "Šifrování disku";
        CompactBitLockerState = "nezjištěno";
        CompactBitLockerStateKind = SecurityStateKind.Unknown;
        CompactRdpState = "nezjištěno";
        CompactRdpStateKind = SecurityStateKind.Unknown;
        Cards.Clear();
        LeftColumnCards.Clear();
        RightColumnCards.Clear();
    }

    private static string MapConfigLoadStatusMessage(SecurityLoadStatus status, string? errorMessage) => status switch
    {
        SecurityLoadStatus.Missing => "Konfigurační soubor nenalezen",
        SecurityLoadStatus.UnsupportedSchema => "Aktualizuj aplikaci",
        _ => SecurityStatusService.TruncateText(errorMessage) ?? "Konfigurační soubor nelze přečíst."
    };

    private static string MapLoadStatusMessage(SecurityLoadStatus status, string? fallback) => status switch
    {
        SecurityLoadStatus.Missing => "Čeká na první audit",
        SecurityLoadStatus.UnsupportedSchema => "Aktualizuj aplikaci",
        SecurityLoadStatus.Invalid => "Stav nelze přečíst",
        _ => SecurityStatusService.TruncateText(fallback) ?? "Stav nelze přečíst"
    };

    public static string FormatBoolState(bool? value) => value switch
    {
        true => "zapnuto",
        false => "vypnuto",
        null => "nezjištěno"
    };

    public static string FormatYesNoState(bool? value) => value switch
    {
        true => "ano",
        false => "ne",
        null => "nezjištěno"
    };

    public static string FormatBitLockerProtection(string? protection)
    {
        if (string.Equals(protection, "On", StringComparison.OrdinalIgnoreCase))
        {
            return "zapnuto";
        }

        if (string.Equals(protection, "Off", StringComparison.OrdinalIgnoreCase))
        {
            return "vypnuto";
        }

        return "nezjištěno";
    }

    public static string FormatLocalDateTime(DateTimeOffset? utcTimestamp)
    {
        if (utcTimestamp is null)
        {
            return "nezjištěno";
        }

        return utcTimestamp.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static string? FormatStaleWarning(DateTimeOffset? collectedAt, DateTimeOffset nowUtc)
    {
        if (collectedAt is null)
        {
            return null;
        }

        double totalDays = (nowUtc - collectedAt.Value).TotalDays;
        if (totalDays > StaleThresholdDays)
        {
            int days = (int)Math.Floor(totalDays);
            return $"Údaje jsou staré {days} dní";
        }

        return null;
    }

    public void RefreshRelativeTimes()
    {
        if (_lastStatus is null)
        {
            return;
        }

        CollectedAgeText = FormatAge(_lastStatus.CollectedAt, _service.UtcNow);
        StaleDataMessage = FormatStaleWarning(_lastStatus.CollectedAt, _service.UtcNow);
        UpdateSummaries(_lastStatus);
    }

    public static string FormatAge(DateTimeOffset? collectedAt, DateTimeOffset nowUtc)
    {
        if (collectedAt is null)
        {
            return "nezjištěno";
        }

        TimeSpan age = nowUtc - collectedAt.Value;
        if (age.TotalMinutes < 1)
        {
            return "právě teď";
        }

        if (age.TotalHours < 1)
        {
            return $"před {(int)age.TotalMinutes} min";
        }

        if (age.TotalDays < 1)
        {
            return $"před {(int)age.TotalHours} h";
        }

        int days = (int)Math.Floor(age.TotalDays);
        return days == 1 ? "před 1 dnem" : $"před {days} dny";
    }

    private static string FormatOsSummary(SecurityOsInfo? os)
    {
        if (os is null)
        {
            return "nezjištěno";
        }

        string? caption = SecurityStatusService.TruncateText(os.Caption);
        string? build = SecurityStatusService.TruncateText(os.Build);

        if (caption is null && build is null)
        {
            return "nezjištěno";
        }

        if (caption is not null && build is not null)
        {
            return $"{caption} (build {build})";
        }

        return caption ?? $"build {build}";
    }
}
