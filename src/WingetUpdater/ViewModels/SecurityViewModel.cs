using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed record SecurityCardRow(string Label, string Value);

public sealed record SecurityCardViewModel(string Title, IReadOnlyList<SecurityCardRow> Rows);

public sealed partial class SecurityViewModel : ObservableObject
{
    public const int StaleThresholdDays = 10;
    public static readonly TimeSpan DefaultAuditTimeout = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DefaultAuditPollInterval = TimeSpan.FromSeconds(2);

    private readonly ISecurityStatusService _service;
    private readonly Action<string?> _onConfigPathChanged;
    private readonly TimeSpan _auditTimeout;
    private readonly TimeSpan _auditPollInterval;

    private SecurityAgentConfig? _loadedConfig;
    private SecurityStatus? _lastStatus;
    private CancellationTokenSource? _auditCts;

    public SecurityViewModel(
        ISecurityStatusService service,
        string? initialConfigPath = null,
        Action<string?>? onConfigPathChanged = null,
        TimeSpan? auditTimeout = null,
        TimeSpan? auditPollInterval = null)
    {
        _service = service;
        _onConfigPathChanged = onConfigPathChanged ?? (_ => { });
        _auditTimeout = auditTimeout ?? DefaultAuditTimeout;
        _auditPollInterval = auditPollInterval ?? DefaultAuditPollInterval;
        _configFilePath = string.IsNullOrWhiteSpace(initialConfigPath) ? null : initialConfigPath.Trim();
        IsRunningAsAdministrator = _service.IsRunningAsAdministrator();
    }

    public ObservableCollection<SecurityCardViewModel> Cards { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    [NotifyPropertyChangedFor(nameof(ConfigFileDisplay))]
    private string? _configFilePath;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConfigFilePath);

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

    public async Task SetConfigPathAsync(string? path)
    {
        CancelAudit();
        string? normalized = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        ConfigFilePath = normalized;
        _onConfigPathChanged(normalized);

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
    public async Task RefreshAsync()
    {
        if (!IsConfigured)
        {
            ClearState();
            return;
        }

        IsLoading = true;
        AuditErrorMessage = null;
        RunAuditCommand.NotifyCanExecuteChanged();

        try
        {
            var configResult = await _service.LoadConfigAsync(ConfigFilePath!);
            if (configResult.Status != SecurityLoadStatus.Ok || configResult.Config is null)
            {
                _loadedConfig = null;
                _lastStatus = null;
                PortalUrl = null;
                PortalDomain = null;
                ClearFactsOnly();
                PrimaryStateMessage = MapConfigLoadStatusMessage(configResult.Status, configResult.ErrorMessage);
                return;
            }

            _loadedConfig = configResult.Config;
            ApplyPortalUrl(_loadedConfig.PortalUrl);

            var statusResult = await _service.LoadStatusAsync(_loadedConfig.StatusFile!);
            ApplyStatusLoadResult(statusResult);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(CanRunAudit));
            RunAuditCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAudit))]
    public async Task RunAuditAsync()
    {
        if (!CanRunAudit || _loadedConfig?.TaskName is null || _loadedConfig.StatusFile is null)
        {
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

        try
        {
            var preRunStatus = await _service.LoadStatusAsync(_loadedConfig.StatusFile, ct);
            if (preRunStatus.Status == SecurityLoadStatus.Ok && preRunStatus.Data is not null)
            {
                baselineAttemptAt = preRunStatus.Data.LastAttempt?.At;
            }

            var runResult = await _service.RunAuditTaskAsync(_loadedConfig.TaskName, ct);
            if (!runResult.Started || runResult.ExitCode != 0)
            {
                string detail = SecurityStatusService.TruncateText(runResult.ErrorMessage)
                    ?? $"Kód ukončení {runResult.ExitCode}";
                AuditErrorMessage = $"Spuštění auditu selhalo: {detail}";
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
                    return;
                }

                await _service.DelayAsync(_auditPollInterval, ct);

                var statusResult = await _service.LoadStatusAsync(_loadedConfig.StatusFile, ct);
                if (statusResult.Status == SecurityLoadStatus.Ok
                    && statusResult.Data?.LastAttempt?.At is DateTimeOffset newAttemptAt
                    && (baselineAttemptAt is null || newAttemptAt > baselineAttemptAt.Value))
                {
                    ApplyStatusLoadResult(statusResult);
                    return;
                }

                if (statusResult.Status == SecurityLoadStatus.UnsupportedSchema)
                {
                    ApplyStatusLoadResult(statusResult);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by user or config change.
        }
        catch (Exception ex)
        {
            AuditErrorMessage = $"Spuštění auditu selhalo: {SecurityStatusService.TruncateText(ex.Message) ?? "neznámá chyba"}";
        }
        finally
        {
            IsAuditRunning = false;
            AuditProgressText = string.Empty;
            OnPropertyChanged(nameof(CanRunAudit));
            RunAuditCommand.NotifyCanExecuteChanged();
        }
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
            ClearFactsOnly();
            PrimaryStateMessage = MapLoadStatusMessage(result.Status, result.ErrorMessage);
            return;
        }

        var data = result.Data;
        _lastStatus = data;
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

        RebuildCards(data);
    }

    private void RebuildCards(SecurityStatus data)
    {
        Cards.Clear();

        // 1. Antivir
        var avRows = new List<SecurityCardRow>();
        if (data.Antivirus is { Count: > 0 })
        {
            foreach (var av in data.Antivirus)
            {
                string name = SecurityStatusService.TruncateText(av.Name) ?? "Neznámý antivir";
                string state = FormatBoolState(av.Enabled);
                if (av.Outdated is bool outdated)
                {
                    state += outdated ? " (zastaralý)" : " (aktuální)";
                }

                avRows.Add(new SecurityCardRow(name, state));
            }
        }

        if (data.Defender is not null)
        {
            avRows.Add(new SecurityCardRow(
                "Defender – ochrana v reálném čase",
                FormatBoolState(data.Defender.Realtime)));
            avRows.Add(new SecurityCardRow(
                "Defender – signatury",
                FormatLocalDateTime(data.Defender.Signatures)));
        }

        if (avRows.Count == 0)
        {
            avRows.Add(new SecurityCardRow("Stav", "nezjištěno"));
        }

        Cards.Add(new SecurityCardViewModel("Antivir", avRows));

        // 2. Firewall
        Cards.Add(new SecurityCardViewModel("Firewall",
        [
            new SecurityCardRow("Doménový profil", FormatBoolState(data.Firewall?.Domain)),
            new SecurityCardRow("Privátní profil", FormatBoolState(data.Firewall?.Private)),
            new SecurityCardRow("Veřejný profil", FormatBoolState(data.Firewall?.Public))
        ]));

        // 3. Šifrování disku
        var blRows = new List<SecurityCardRow>();
        if (data.Bitlocker is { Count: > 0 })
        {
            foreach (var vol in data.Bitlocker)
            {
                string mount = SecurityStatusService.TruncateText(vol.Mount) ?? "Svazek";
                blRows.Add(new SecurityCardRow(mount, FormatBitLockerProtection(vol.Protection)));
            }
        }
        else
        {
            blRows.Add(new SecurityCardRow("Stav", "nezjištěno"));
        }

        Cards.Add(new SecurityCardViewModel("Šifrování disku", blRows));

        // 4. Windows Update a restart
        Cards.Add(new SecurityCardViewModel("Windows Update a restart",
        [
            new SecurityCardRow("Poslední instalace", FormatLocalDateTime(data.Updates?.LastInstall)),
            new SecurityCardRow("Čeká na restart", FormatYesNoState(data.Updates?.RebootPending))
        ]));

        // 5. Vzdálená plocha
        Cards.Add(new SecurityCardViewModel("Vzdálená plocha",
        [
            new SecurityCardRow("RDP", FormatBoolState(data.Rdp?.Enabled)),
            new SecurityCardRow("NLA", FormatBoolState(data.Rdp?.Nla))
        ]));

        // 6. SMBv1
        Cards.Add(new SecurityCardViewModel("SMBv1",
        [
            new SecurityCardRow("Protokol SMBv1", FormatBoolState(data.Smb1))
        ]));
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
        _loadedConfig = null;
        _lastStatus = null;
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
        Cards.Clear();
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

    public static string FormatAge(DateTimeOffset? collectedAt, DateTimeOffset nowUtc)
    {
        if (collectedAt is null)
        {
            return "nezjištěno";
        }

        TimeSpan age = nowUtc - collectedAt.Value;
        if (age < TimeSpan.Zero)
        {
            return "právě teď";
        }

        if (age.TotalMinutes < 1)
        {
            return "méně než minutu";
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
