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

    public FindingsViewModel(
        MainViewModel main,
        SecurityViewModel security,
        HomeViewModel home,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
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
            wingetCheck: _main.LastWingetCheck);

        Findings.Clear();
        foreach (var f in result.Findings)
        {
            Findings.Add(f);
        }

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
