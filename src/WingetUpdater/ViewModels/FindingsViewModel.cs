using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetUpdater.Models;
using WingetUpdater.Services;

namespace WingetUpdater.ViewModels;

public sealed partial class FindingsViewModel : ObservableObject
{
    public const string FooterDisclaimerText = "Zobrazuje kontroly z tohoto počítače. Úplné vyhodnocení je v portálu.";

    private readonly MainViewModel _main;
    private readonly SecurityViewModel _security;
    private readonly HomeViewModel _home;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly IFindingsStateStore? _stateStore;
    private readonly IRestartService? _restartService;
    private readonly Func<string, bool> _confirm;
    private readonly Func<DateTimeOffset?> _lastBootProvider;
    private readonly TimeZoneInfo _timeZone;
    private FindingsState _state;

    public FindingsViewModel(
        MainViewModel main,
        SecurityViewModel security,
        HomeViewModel home,
        Func<DateTimeOffset>? utcNowProvider = null,
        IFindingsStateStore? stateStore = null,
        IRestartService? restartService = null,
        Func<string, bool>? confirm = null,
        Func<DateTimeOffset?>? lastBootProvider = null,
        TimeZoneInfo? timeZone = null)
    {
        _restartService = restartService;
        _confirm = confirm ?? (_ => false);
        _lastBootProvider = lastBootProvider ?? (() => null);
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        _stateStore = stateStore;
        _state = stateStore?.Load() ?? new FindingsState();
        _main = main;
        _security = security;
        _home = home;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        _security.PropertyChanged += OnSecurityPropertyChanged;
        _home.BackupSnapshotChanged += Reevaluate;
        _main.Settings.BackupSettingsChanged += Reevaluate;
        _main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.LastWingetCheck))
            {
                Reevaluate();
            }

            if (e.PropertyName is nameof(MainViewModel.IsBusy) or nameof(MainViewModel.IsAnyWorkRunning))
            {
                RestartNowCommand.NotifyCanExecuteChanged();
            }
        };
        _main.Background.EnabledChanged += NotifyReminderProperties;

        Reevaluate();
    }

    public SecurityViewModel Security => _security;

    public string FooterDisclaimer => FooterDisclaimerText;

    public ObservableCollection<SecurityFinding> Findings { get; } = [];

    public ObservableCollection<AcceptedFinding> Accepted { get; } = [];

    public bool HasAccepted => Accepted.Count > 0;

    public string AcceptedHeaderText => $"Přijaté ({Accepted.Count})";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindings))]
    [NotifyPropertyChangedFor(nameof(HasFindingsBadge))]
    private int _findingsCount;

    public bool HasFindings => FindingsCount > 0;

    public bool HasFindingsBadge => FindingsCount > 0;

    [ObservableProperty]
    private string _summaryHeadline = "Žádné nálezy ve zjištěných údajích";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummaryReason))]
    private string? _summaryReason;

    public bool HasSummaryReason => !string.IsNullOrWhiteSpace(SummaryReason);

    [ObservableProperty]
    private bool _isFullyClean;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnknownItems))]
    private string _unknownSummaryText = string.Empty;

    public bool HasUnknownItems => !string.IsNullOrWhiteSpace(UnknownSummaryText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnknownVersions))]
    private string? _unknownVersionsText;

    public bool HasUnknownVersions => !string.IsNullOrWhiteSpace(UnknownVersionsText);

    public bool ShowSecurityUnconfiguredNote => !_security.IsConfigured;

    public string AuditHeaderText => _security.IsConfigured
        ? (!string.IsNullOrWhiteSpace(_security.CollectionHeaderSummary)
            ? _security.CollectionHeaderSummary
            : (_security.PrimaryStateMessage ?? "Čeká na první audit"))
        : "Audit zabezpečení není připojen (gui.json).";

    public void Reevaluate()
    {
        var result = FindingsEvaluator.Evaluate(
            status: _security.LastLoadedStatus,
            isSecurityConfigured: _security.IsConfigured,
            securityUnavailableReason: _security.PrimaryStateMessage,
            backup: _home.BackupSnapshot,
            backupMode: _main.Settings.BackupMode,
            backupMaxAgeDays: _main.Settings.BackupMaxAgeDays,
            nowUtc: _utcNowProvider(),
            wingetCheck: _main.LastWingetCheck,
            acknowledgements: _state.Acknowledgements,
            lastBootUtc: _lastBootProvider());

        if (!result.Acknowledgements.SequenceEqual(_state.Acknowledgements))
        {
            SaveAcknowledgements(result.Acknowledgements);
        }

        Findings.Clear();
        foreach (var f in result.Findings)
        {
            Findings.Add(f);
        }

        Accepted.Clear();
        foreach (var a in result.Accepted)
        {
            Accepted.Add(a);
        }

        OnPropertyChanged(nameof(HasAccepted));
        OnPropertyChanged(nameof(AcceptedHeaderText));

        FindingsCount = result.FindingsCount;
        SummaryHeadline = result.SummaryHeadline;
        SummaryReason = result.SummaryReason;
        IsFullyClean = result.IsFullyClean;
        UnknownSummaryText = result.UnknownSummaryText;
        UnknownVersionsText = result.UnknownVersionsText;

        OnPropertyChanged(nameof(ShowSecurityUnconfiguredNote));
        OnPropertyChanged(nameof(AuditHeaderText));
        NotifyReminderProperties();
    }

    // --- State shared with the background work ---

    public FindingsState State => _state;

    public void UpdateState(Func<FindingsState, FindingsState> change)
    {
        _state = change(_state);
        _stateStore?.Save(_state);
    }

    // --- Restart ---

    public bool CanRestartNow => !_main.IsBusy && !_main.IsAnyWorkRunning;

    /// <summary>Without the background run nobody would deliver the reminder.</summary>
    public bool CanRemind => _main.Background.IsEnabled && !HasRestartReminder;

    public bool CanRemindTonight => CanRemind && RestartReminders.CanRemindToday(_utcNowProvider(), _timeZone);

    public bool ShowReminderNeedsBackground => !_main.Background.IsEnabled;

    public bool HasRestartReminder => _state.RestartReminder is not null;

    public string RestartReminderText => _state.RestartReminder is { } reminder
        ? $"Připomenu {TimeZoneInfo.ConvertTime(reminder.RemindAt, _timeZone):d. M. yyyy H:mm}"
        : string.Empty;

    [RelayCommand(CanExecute = nameof(CanRestartNow))]
    private void RestartNow()
    {
        const string question = "Restartovat počítač hned?\n\n"
            + "Nejdřív uložte rozdělanou práci. Pokud právě běží naplánovaný audit zabezpečení, restart ho přeruší.";
        if (_restartService is null || !_confirm(question) || !CanRestartNow)
        {
            return;
        }

        try
        {
            _restartService.Restart();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            RestartErrorText = "Restart se nepodařilo spustit, použijte nabídku Start.";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestartError))]
    private string? _restartErrorText;

    public bool HasRestartError => RestartErrorText is not null;

    [RelayCommand]
    private void RemindTonight() => SetReminder(RestartReminders.CanRemindToday(_utcNowProvider(), _timeZone) ? 0 : 1);

    [RelayCommand]
    private void RemindTomorrow() => SetReminder(1);

    [RelayCommand]
    private void CancelReminder() => StoreReminder(null);

    /// <summary>Clears a reminder that is due or no longer makes sense.</summary>
    /// <returns><c>true</c> when the user should be reminded now.</returns>
    public bool TakeDueReminder()
    {
        if (_state.RestartReminder is not { } reminder)
        {
            return false;
        }

        bool? pending = _security.LastLoadedStatus?.Updates?.RebootPending;
        var decision = RestartReminders.Decide(reminder, _utcNowProvider(), _lastBootProvider(), pending);
        if (decision != ReminderDecision.Wait)
        {
            StoreReminder(null);
        }

        return decision == ReminderDecision.Remind;
    }

    private void SetReminder(int daysAhead)
    {
        var now = _utcNowProvider();
        StoreReminder(new RestartReminder(now, RestartReminders.GetTime(now, _timeZone, daysAhead)));
    }

    private void StoreReminder(RestartReminder? reminder)
    {
        UpdateState(s => s with { RestartReminder = reminder });
        NotifyReminderProperties();
    }

    private void NotifyReminderProperties()
    {
        OnPropertyChanged(nameof(CanRemind));
        OnPropertyChanged(nameof(CanRemindTonight));
        OnPropertyChanged(nameof(ShowReminderNeedsBackground));
        OnPropertyChanged(nameof(HasRestartReminder));
        OnPropertyChanged(nameof(RestartReminderText));
    }

    // --- Acknowledging ---

    [RelayCommand]
    private void AcknowledgeShort(SecurityFinding? finding) => Acknowledge(finding, FindingAcknowledgement.ShortDays);

    [RelayCommand]
    private void AcknowledgeMonth(SecurityFinding? finding) => Acknowledge(finding, FindingAcknowledgement.MonthDays);

    [RelayCommand]
    private void AcknowledgeQuarter(SecurityFinding? finding) => Acknowledge(finding, FindingAcknowledgement.QuarterDays);

    [RelayCommand]
    private void RevokeAcknowledgement(AcceptedFinding? accepted)
    {
        if (accepted is not null)
        {
            SaveAcknowledgements(WithoutCode(accepted.Finding.Code));
            Reevaluate();
        }
    }

    private void Acknowledge(SecurityFinding? finding, int days)
    {
        var sameCode = Findings.Where(f => f.Code == finding?.Code).ToList();
        if (sameCode.Count == 0)
        {
            return;
        }

        var acknowledgement = FindingAcknowledgement.Create(FindingState.Merge(sameCode), days, _utcNowProvider());
        SaveAcknowledgements([.. WithoutCode(acknowledgement.State.Code), acknowledgement]);
        Reevaluate();
    }

    private List<FindingAcknowledgement> WithoutCode(string code) =>
        _state.Acknowledgements.Where(a => a.State.Code != code).ToList();

    private void SaveAcknowledgements(IReadOnlyList<FindingAcknowledgement> acknowledgements) =>
        UpdateState(s => s with { Acknowledgements = acknowledgements });

    [RelayCommand]
    private void GoToUpdates() => _main.NavigateTo(AppPage.Updates);

    [RelayCommand]
    private void GoToSettings() => _main.NavigateTo(AppPage.Settings);

    private void OnSecurityPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SecurityViewModel.LastLoadedStatus)
            or nameof(SecurityViewModel.IsConfigured)
            or nameof(SecurityViewModel.PrimaryStateMessage)
            or nameof(SecurityViewModel.CollectionHeaderSummary)
            or nameof(SecurityViewModel.CollectedAtText)
            or nameof(SecurityViewModel.CollectedAgeText))
        {
            Reevaluate();
        }
    }
}
