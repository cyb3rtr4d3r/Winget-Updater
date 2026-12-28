using System.Globalization;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

/// <summary>
/// Pure, WPF-free evaluator turning <see cref="SecurityStatus"/> and <see cref="BackupStatusSnapshot"/>
/// into prioritized findings and explicit unknown items (F7.3, F7.4).
/// </summary>
public static class FindingsEvaluator
{
    public const int StaleAuditMaxAgeDays = 10;
    public const int DiskWearWarningThresholdPct = 80;
    public const int DefenderSignaturesMaxAgeDays = 7;
    public const int WindowsUpdatesMaxAgeDays = 35;
    public const int OsLastBootMaxAgeDays = 30;
    public const int BluescreenWarningThreshold = 1;
    public const int UnexpectedRestartWarningThreshold = 2;
    public const int BatteryHealthWarningThresholdPct = 60;
    private const int BatteryLevelStepPct = 5;

    public static FindingsEvaluationResult Evaluate(
        SecurityStatus? status,
        bool isSecurityConfigured,
        string? securityUnavailableReason,
        BackupStatusSnapshot? backup,
        string backupMode,
        int backupMaxAgeDays,
        DateTimeOffset nowUtc,
        bool? deviceHasBatteryOverride = null,
        WingetCheck? wingetCheck = null,
        IReadOnlyList<FindingAcknowledgement>? acknowledgements = null,
        DateTimeOffset? lastBootUtc = null)
    {
        string normalizedBackupMode = AppSettings.NormalizeBackupMode(backupMode);
        int normalizedMaxAgeDays = AppSettings.NormalizeBackupMaxAgeDays(backupMaxAgeDays);

        var findings = new List<SecurityFinding>();
        var unknowns = new UnknownItems();
        var caveats = new List<string>();

        if (!isSecurityConfigured)
        {
            caveats.Add("Audit zabezpečení není připojen (gui.json).");
        }
        else if (status is null)
        {
            caveats.Add(string.IsNullOrWhiteSpace(securityUnavailableReason)
                ? "Výsledky auditu nejsou k dispozici."
                : securityUnavailableReason);
        }
        else
        {
            EvaluateSecurityStatus(status, nowUtc, lastBootUtc, deviceHasBatteryOverride, findings, unknowns, caveats);
        }

        var outdated = OutdatedPrograms.Select(status, wingetCheck, nowUtc);
        EvaluateOutdatedPrograms(outdated, status is not null, findings, unknowns);

        if (string.Equals(normalizedBackupMode, "auto", StringComparison.Ordinal))
        {
            EvaluateBackup(backup, normalizedMaxAgeDays, nowUtc, findings, unknowns);
        }

        // Order: Important first, then Warning (stable within each severity).
        var allFindings = findings
            .OrderBy(f => f.Severity == FindingSeverity.Important ? 0 : 1)
            .ToList();

        bool IsDetermined(string code) =>
            !unknowns.Covers(code)
            && (FindingCodes.IsBackup(code)
                ? backup is not null && string.Equals(normalizedBackupMode, "auto", StringComparison.Ordinal)
                : code == FindingCodes.OutdatedPrograms ? outdated is not null : isSecurityConfigured && status is not null);

        var kept = KeepAcknowledgements(acknowledgements ?? [], allFindings, IsDetermined, nowUtc);
        var expiry = kept.ToDictionary(a => a.State.Code, a => a.ExpiresAt, StringComparer.Ordinal);
        var orderedFindings = allFindings.Where(f => !expiry.ContainsKey(f.Code)).ToList();
        var accepted = allFindings
            .Where(f => expiry.ContainsKey(f.Code))
            .Select(f => new AcceptedFinding(f, expiry[f.Code]))
            .ToList();

        bool isFullyClean = allFindings.Count == 0
            && unknowns.Labels.Count == 0
            && caveats.Count == 0
            && isSecurityConfigured
            && status is not null;

        string headline;
        string? reason = null;

        if (orderedFindings.Count > 0)
        {
            int importantCount = orderedFindings.Count(f => f.Severity == FindingSeverity.Important);
            int warningCount = orderedFindings.Count - importantCount;
            headline = FormatFindingsHeadline(orderedFindings.Count, importantCount, warningCount);
            if (caveats.Count > 0)
            {
                reason = string.Join(" ", caveats);
            }
        }
        else if (isFullyClean)
        {
            headline = "Žádné nálezy";
        }
        else
        {
            headline = accepted.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Žádné nové nálezy, přijaté: {accepted.Count}")
                : "Žádné nálezy ve zjištěných údajích";
            var reasons = new List<string>(caveats);
            if (unknowns.Labels.Count > 0)
            {
                reasons.Add("Některé údaje se nepodařilo zjistit.");
            }
            reason = string.Join(" ", reasons);
        }

        return new FindingsEvaluationResult(
            orderedFindings,
            unknowns.Labels,
            headline,
            reason,
            isFullyClean)
        {
            UnknownVersionsText = outdated is { Unknown.Count: > 0 } ? OutdatedPrograms.FormatUnknown(outdated.Unknown) : null,
            Accepted = accepted,
            Acknowledgements = kept
        };
    }

    /// <summary>
    /// Drops acknowledgements that expired, got worse, or whose finding is gone although its source did report.
    /// </summary>
    private static List<FindingAcknowledgement> KeepAcknowledgements(
        IReadOnlyList<FindingAcknowledgement> acknowledgements,
        IReadOnlyList<SecurityFinding> findings,
        Func<string, bool> isDetermined,
        DateTimeOffset nowUtc)
    {
        var current = findings
            .GroupBy(f => f.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, FindingState.Merge, StringComparer.Ordinal);

        return acknowledgements
            .Where(a => a.IsValid(nowUtc)
                && (current.TryGetValue(a.State.Code, out var state)
                    ? !state.IsWorseThan(a.State)
                    : !isDetermined(a.State.Code)))
            .DistinctBy(a => a.State.Code)
            .ToList();
    }

    /// <summary>Values that could not be determined: labels to show, codes that must not count as resolved.</summary>
    private sealed class UnknownItems
    {
        public List<string> Labels { get; } = [];

        public HashSet<string> Codes { get; } = new(StringComparer.Ordinal);

        public void Add(string label, params string[] codes)
        {
            Labels.Add(label);
            Codes.UnionWith(codes);
        }

        public bool Covers(string code) =>
            Codes.Contains(code) || (code.Contains(':') && Codes.Contains(FindingCodes.All(code)));
    }

    private static void EvaluateSecurityStatus(
        SecurityStatus status,
        DateTimeOffset nowUtc,
        DateTimeOffset? lastBootUtc,
        bool? deviceHasBatteryOverride,
        List<SecurityFinding> findings,
        UnknownItems unknowns,
        List<string> caveats)
    {
        if (status.CollectedAt is null)
        {
            caveats.Add("Chybí čas sběru auditu.");
        }
        else if ((nowUtc - status.CollectedAt.Value) > TimeSpan.FromDays(StaleAuditMaxAgeDays))
        {
            caveats.Add($"Audit je starší než {StaleAuditMaxAgeDays} dní.");
        }

        if (status.LastAttempt?.Ok == false)
        {
            caveats.Add("Poslední pokus auditu selhal.");
        }
        else if (status.LastAttempt?.Ok is null)
        {
            caveats.Add("Výsledek posledního pokusu auditu nebyl zjištěn.");
        }

        // 1. Antivirus / Defender realtime
        if (status.Antivirus is { Count: > 0 })
        {
            if (status.Antivirus.All(a => a.Enabled == false))
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.AntivirusOff,
                    FindingSeverity.Important,
                    "Antivirová ochrana je vypnutá",
                    "Zapnout ochranu v reálném čase"));
            }
            else if (!status.Antivirus.Any(a => a.Enabled == true))
            {
                unknowns.Add("Antivir", FindingCodes.AntivirusOff);
            }
        }
        else if (status.Defender is not null)
        {
            if (status.Defender.Realtime == false)
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.AntivirusOff,
                    FindingSeverity.Important,
                    "Ochrana v reálném čase (Defender) je vypnutá",
                    "Zapnout ochranu v reálném čase"));
            }
            else if (status.Defender.Realtime is null)
            {
                unknowns.Add("Defender – ochrana v reálném čase", FindingCodes.AntivirusOff);
            }
        }
        else
        {
            unknowns.Add("Antivir", FindingCodes.AntivirusOff);
        }

        // 2. Firewall (each profile separately)
        if (status.Firewall is null)
        {
            unknowns.Add("Firewall", FindingCodes.All(FindingCodes.Firewall("")));
        }
        else
        {
            EvaluateFirewallProfile(status.Firewall.Domain, "domain", "doména", findings, unknowns);
            EvaluateFirewallProfile(status.Firewall.Private, "private", "privátní síť", findings, unknowns);
            EvaluateFirewallProfile(status.Firewall.Public, "public", "veřejná síť", findings, unknowns);
        }

        // 3. Disks health & wear
        if (status.Disks is null)
        {
            unknowns.Add("Zdraví disků", FindingCodes.All(FindingCodes.DiskHealth("")), FindingCodes.All(FindingCodes.DiskWear("")));
        }
        else if (status.Disks.Count > 0)
        {
            foreach (var disk in status.Disks)
            {
                string diskName = SecurityStatusService.TruncateText(disk.Name, 80) ?? "Disk";

                if (string.IsNullOrWhiteSpace(disk.Health))
                {
                    unknowns.Add($"Zdraví disku ({diskName})", FindingCodes.DiskHealth(diskName));
                }
                else if (string.Equals(disk.Health.Trim(), "Unhealthy", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(new SecurityFinding(
                        FindingCodes.DiskHealth(diskName),
                        FindingSeverity.Important,
                        $"Porucha disku ({diskName})",
                        "Hned zálohovat, ověřit zálohu, plánovat výměnu"));
                }
                else if (string.Equals(disk.Health.Trim(), "Warning", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(new SecurityFinding(
                        FindingCodes.DiskHealth(diskName),
                        FindingSeverity.Warning,
                        $"Varování stavu disku ({diskName})",
                        "Hned zálohovat, ověřit zálohu, plánovat výměnu"));
                }
                else if (!string.Equals(disk.Health.Trim(), "Healthy", StringComparison.OrdinalIgnoreCase))
                {
                    unknowns.Add($"Zdraví disku ({diskName})", FindingCodes.DiskHealth(diskName));
                }

                if (disk.Wear is int wear)
                {
                    if (wear >= DiskWearWarningThresholdPct)
                    {
                        findings.Add(new SecurityFinding(
                            FindingCodes.DiskWear(diskName),
                            FindingSeverity.Warning,
                            $"Vysoké opotřebení disku {diskName} ({wear} %)",
                            "Naplánovat výměnu disku")
                        {
                            Level = wear
                        });
                    }
                }
                else
                {
                    unknowns.Add($"Opotřebení disku ({diskName})", FindingCodes.DiskWear(diskName));
                }
            }
        }

        // 4. BitLocker on C:
        var cVolume = status.Bitlocker?.FirstOrDefault(v =>
            string.Equals(v.Mount?.Trim(), "C:", StringComparison.OrdinalIgnoreCase));

        if (cVolume is null || string.IsNullOrWhiteSpace(cVolume.Protection))
        {
            unknowns.Add("Šifrování C:", FindingCodes.BitLockerC);
        }
        else if (!string.Equals(cVolume.Protection.Trim(), "On", StringComparison.OrdinalIgnoreCase))
        {
            bool hasBattery = deviceHasBatteryOverride ?? (status.Battery is not null);
            findings.Add(new SecurityFinding(
                FindingCodes.BitLockerC,
                hasBattery ? FindingSeverity.Important : FindingSeverity.Warning,
                "Disk C: není šifrovaný (BitLocker)",
                "Zapnout šifrování, klíč uložit mimo počítač"));
        }

        // 5. Outdated antivirus definitions / Defender signatures
        if (status.Antivirus is { Count: > 0 })
        {
            var enabledAvs = status.Antivirus.Where(a => a.Enabled == true).ToList();
            if (enabledAvs.Count == 0)
            {
                unknowns.Codes.Add(FindingCodes.AntivirusDefinitions);
            }

            if (enabledAvs.Any(a => a.Outdated == true))
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.AntivirusDefinitions,
                    FindingSeverity.Warning,
                    "Definice antiviru jsou zastaralé",
                    "Aktualizovat definice"));
            }
            else if (enabledAvs.Count > 0 && enabledAvs.All(a => a.Outdated is null))
            {
                unknowns.Add("Aktuálnost definic antiviru", FindingCodes.AntivirusDefinitions);
            }
        }
        else
        {
            if (status.Defender?.Signatures is DateTimeOffset sigAt)
            {
                if ((nowUtc - sigAt) > TimeSpan.FromDays(DefenderSignaturesMaxAgeDays))
                {
                    findings.Add(new SecurityFinding(
                        FindingCodes.AntivirusDefinitions,
                        FindingSeverity.Warning,
                        $"Signatury Defenderu jsou starší než {DefenderSignaturesMaxAgeDays} dní",
                        "Aktualizovat definice"));
                }
            }
            else
            {
                unknowns.Add("Signatury Defenderu", FindingCodes.AntivirusDefinitions);
            }
        }

        // 6. Windows Update lastInstall > 35 days
        if (status.Updates?.LastInstall is DateTimeOffset lastInstall)
        {
            if ((nowUtc - lastInstall) > TimeSpan.FromDays(WindowsUpdatesMaxAgeDays))
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.WindowsUpdate,
                    FindingSeverity.Warning,
                    $"Aktualizace Windows nebyly instalovány déle než {WindowsUpdatesMaxAgeDays} dní",
                    "Vyhledat aktualizace ve Windows Update"));
            }
        }
        else
        {
            unknowns.Add("Poslední aktualizace Windows", FindingCodes.WindowsUpdate);
        }

        // 7. Reboot pending; a restart after the audit makes its answer outdated
        bool restartedSinceAudit = lastBootUtc is not null && status.CollectedAt is not null && lastBootUtc > status.CollectedAt;
        bool? rebootPending = restartedSinceAudit ? null : status.Updates?.RebootPending;
        if (rebootPending == true)
        {
            findings.Add(new SecurityFinding(
                FindingCodes.RebootPending,
                FindingSeverity.Warning,
                "Systém čeká na restart",
                "Restartovat"));
        }
        else if (rebootPending is null)
        {
            unknowns.Add("Čeká na restart", FindingCodes.RebootPending);
        }

        // 8. OS lastBoot > 30 days
        if ((restartedSinceAudit ? lastBootUtc : status.Os?.LastBoot) is DateTimeOffset lastBoot)
        {
            if ((nowUtc - lastBoot) > TimeSpan.FromDays(OsLastBootMaxAgeDays))
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.Uptime,
                    FindingSeverity.Warning,
                    $"Počítač nebyl restartován déle než {OsLastBootMaxAgeDays} dní",
                    "Restartovat"));
            }
        }
        else
        {
            unknowns.Add("Poslední spuštění systému", FindingCodes.Uptime);
        }

        // 9. RDP enabled without NLA
        if (status.Rdp?.Enabled is null)
        {
            unknowns.Add("Vzdálená plocha", FindingCodes.RdpNla);
        }
        else if (status.Rdp.Enabled == true)
        {
            if (status.Rdp.Nla == false)
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.RdpNla,
                    FindingSeverity.Warning,
                    "Vzdálená plocha nemá zapnuté ověření NLA",
                    "Zapnout ověření na úrovni sítě (NLA)"));
            }
            else if (status.Rdp.Nla is null)
            {
                unknowns.Add("Ověření NLA", FindingCodes.RdpNla);
            }
        }

        // 10. SMBv1
        if (status.Smb1 == true)
        {
            findings.Add(new SecurityFinding(
                FindingCodes.Smb1,
                FindingSeverity.Warning,
                "Protokol SMBv1 je zapnutý",
                "Vypnout SMBv1"));
        }
        else if (status.Smb1 is null)
        {
            unknowns.Add("SMBv1", FindingCodes.Smb1);
        }

        // 11. Crashes (bluescreen >= 1, unexpected >= 2)
        if (status.Crashes is null)
        {
            unknowns.Add("Restarty a modré obrazovky", FindingCodes.Bluescreens, FindingCodes.UnexpectedRestarts);
        }
        else
        {
            string periodText = status.Crashes.Days is int d && d > 0
                ? string.Create(CultureInfo.InvariantCulture, $"za posledních {d} dní")
                : "za sledované období";

            if (status.Crashes.Bluescreen is null)
            {
                unknowns.Add("Modré obrazovky", FindingCodes.Bluescreens);
            }
            else if (status.Crashes.Bluescreen.Value >= BluescreenWarningThreshold)
            {
                int bs = status.Crashes.Bluescreen.Value;
                findings.Add(new SecurityFinding(
                    FindingCodes.Bluescreens,
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Modré obrazovky: {bs} ({periodText})"),
                    "Prohlížeč událostí")
                {
                    Level = bs
                });
            }

            if (status.Crashes.Unexpected is null)
            {
                unknowns.Add("Restarty bez řádného vypnutí", FindingCodes.UnexpectedRestarts);
            }
            else if (status.Crashes.Unexpected.Value >= UnexpectedRestartWarningThreshold)
            {
                int unexp = status.Crashes.Unexpected.Value;
                findings.Add(new SecurityFinding(
                    FindingCodes.UnexpectedRestarts,
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Restarty bez řádného vypnutí: {unexp} ({periodText})"),
                    "Prohlížeč událostí")
                {
                    Level = unexp
                });
            }
        }

        // 12. Secure Boot
        if (status.SecureBoot == false)
        {
            findings.Add(new SecurityFinding(
                FindingCodes.SecureBoot,
                FindingSeverity.Warning,
                "Secure Boot je vypnutý",
                "Zapnout v UEFI, předem mít klíč BitLockeru"));
        }
        else if (status.SecureBoot is null)
        {
            unknowns.Add("Secure Boot", FindingCodes.SecureBoot);
        }

        // 13. Battery health < 60 % (only when battery object is present)
        if (status.Battery is null)
        {
            unknowns.Codes.Add(FindingCodes.Battery);
        }
        else
        {
            if (status.Battery.HealthPct is null)
            {
                unknowns.Add("Zdraví baterie", FindingCodes.Battery);
            }
            else if (status.Battery.HealthPct.Value < BatteryHealthWarningThresholdPct)
            {
                findings.Add(new SecurityFinding(
                    FindingCodes.Battery,
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Nízká kondice baterie ({status.Battery.HealthPct.Value} %)"),
                    "Zvážit výměnu baterie")
                {
                    // Reported health fluctuates by a percent or so; only a whole step counts as worse.
                    Level = (100 - status.Battery.HealthPct.Value) / BatteryLevelStepPct
                });
            }
        }
    }

    private static void EvaluateOutdatedPrograms(
        OutdatedPrograms? outdated,
        bool hasAudit,
        List<SecurityFinding> findings,
        UnknownItems unknowns)
    {
        if (outdated is null)
        {
            if (hasAudit)
            {
                unknowns.Add("Zastaralé programy", FindingCodes.OutdatedPrograms);
            }

            return;
        }

        int count = outdated.CountOnly ?? outdated.Known.Count;
        if (count <= 0)
        {
            return;
        }

        string title = count switch
        {
            1 => "1 zastaralý program",
            <= 4 => string.Create(CultureInfo.InvariantCulture, $"{count} zastaralé programy"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{count} zastaralých programů")
        };
        bool countOnly = outdated.CountOnly is not null;

        findings.Add(new SecurityFinding(
            FindingCodes.OutdatedPrograms,
            FindingSeverity.Warning,
            countOnly ? $"{title} podle auditu" : title,
            "Aktualizovat na stránce Aktualizace",
            Detail: countOnly
                ? "Názvy programů starší skript auditu nepředává."
                : OutdatedPrograms.Preview(outdated.Known),
            DetailTooltip: countOnly
                ? null
                : string.Join(Environment.NewLine, outdated.Known.Select(OutdatedPrograms.Describe)),
            HasUpdatesAction: true,
            SourceText: outdated.SourceText)
        {
            Level = count,
            Items = countOnly ? null : outdated.Known.Select(p => p.Id ?? p.Name ?? string.Empty).ToList()
        });
    }

    private static void EvaluateFirewallProfile(
        bool? enabled,
        string profile,
        string profileLabel,
        List<SecurityFinding> findings,
        UnknownItems unknowns)
    {
        if (enabled == false)
        {
            findings.Add(new SecurityFinding(
                FindingCodes.Firewall(profile),
                FindingSeverity.Important,
                $"Firewall je vypnutý ({profileLabel})",
                "Zapnout firewall v daném profilu"));
        }
        else if (enabled is null)
        {
            unknowns.Add($"Firewall: {profileLabel}", FindingCodes.Firewall(profile));
        }
    }

    private static void EvaluateBackup(
        BackupStatusSnapshot? backup,
        int maxAgeDays,
        DateTimeOffset nowUtc,
        List<SecurityFinding> findings,
        UnknownItems unknowns)
    {
        if (backup is null || backup.Availability != BackupSourceAvailability.Available || backup.Jobs.Count == 0)
        {
            string reason = !string.IsNullOrWhiteSpace(backup?.AvailabilityReason)
                ? $" ({backup.AvailabilityReason})"
                : string.Empty;
            unknowns.Add($"Zálohování{reason}", FindingCodes.All(FindingCodes.BackupResult("")), FindingCodes.All(FindingCodes.BackupAge("")));
            return;
        }

        TimeSpan limit = TimeSpan.FromDays(maxAgeDays);
        TimeSpan doubleLimit = TimeSpan.FromDays(maxAgeDays * 2);

        foreach (var job in backup.Jobs)
        {
            string jobLabel = SecurityStatusService.TruncateText(job.JobName, 80) ?? "Záloha";

            switch (job.LastRunResult)
            {
                case BackupJobResultKind.Error:
                    findings.Add(new SecurityFinding(
                        FindingCodes.BackupResult(jobLabel),
                        FindingSeverity.Important,
                        $"Poslední běh zálohy „{jobLabel}“ skončil chybou",
                        "Otevřít Veeam a přečíst důvod, zálohu spustit znovu"));
                    break;

                case BackupJobResultKind.Warning:
                    findings.Add(new SecurityFinding(
                        FindingCodes.BackupResult(jobLabel),
                        FindingSeverity.Warning,
                        $"Poslední běh zálohy „{jobLabel}“ skončil s upozorněním",
                        "Zkontrolovat důvod z protokolu; při nedostatku místa uvolnit cíl zálohy",
                        Detail: job.WarningDetail,
                        DetailTooltip: job.WarningDetailFull));
                    break;

                case BackupJobResultKind.Running:
                    unknowns.Codes.Add(FindingCodes.BackupResult(jobLabel));
                    break;

                case BackupJobResultKind.Unknown:
                    unknowns.Add($"Zálohování ({jobLabel})", FindingCodes.BackupResult(jobLabel));
                    break;
            }

            if (job.LastCompletedAt is DateTimeOffset lastCompleted)
            {
                TimeSpan age = nowUtc - lastCompleted;
                if (age > doubleLimit)
                {
                    findings.Add(new SecurityFinding(
                        FindingCodes.BackupAge(jobLabel),
                        FindingSeverity.Important,
                        string.Create(CultureInfo.InvariantCulture, $"Poslední dokončená záloha „{jobLabel}“ je starší než {maxAgeDays * 2} dní"),
                        "Zkontrolovat dostupnost cíle a spustit zálohu"));
                }
                else if (age > limit)
                {
                    findings.Add(new SecurityFinding(
                        FindingCodes.BackupAge(jobLabel),
                        FindingSeverity.Warning,
                        string.Create(CultureInfo.InvariantCulture, $"Poslední dokončená záloha „{jobLabel}“ je starší než {maxAgeDays} dní"),
                        "Zkontrolovat dostupnost cíle a spustit zálohu"));
                }
            }
            else if (job.LastRunResult == BackupJobResultKind.Error)
            {
                unknowns.Codes.Add(FindingCodes.BackupAge(jobLabel));
            }
            else
            {
                unknowns.Add($"Poslední dokončená záloha ({jobLabel})", FindingCodes.BackupAge(jobLabel));
            }
        }
    }

    private static string FormatFindingsHeadline(int total, int important, int warning)
    {
        var parts = new List<string>();
        if (important > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{important} důležité"));
        }
        if (warning > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{warning} upozornění"));
        }

        string countText = total switch
        {
            1 => "1 nález",
            <= 4 => string.Create(CultureInfo.InvariantCulture, $"{total} nálezy"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{total} nálezů")
        };

        return $"{countText} ({string.Join(", ", parts)})";
    }
}
