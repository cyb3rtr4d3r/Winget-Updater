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
    private FindingsState _state;

    public FindingsViewModel(
        MainViewModel main,
        SecurityViewModel security,
        HomeViewModel home,
        Func<DateTimeOffset>? utcNowProvider = null,
        IFindingsStateStore? stateStore = null)
    {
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
        };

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
            acknowledgements: _state.Acknowledgements);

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
    }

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

    private void SaveAcknowledgements(IReadOnlyList<FindingAcknowledgement> acknowledgements)
    {
        _state = _state with { Acknowledgements = acknowledgements };
        _stateStore?.Save(_state);
    }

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
