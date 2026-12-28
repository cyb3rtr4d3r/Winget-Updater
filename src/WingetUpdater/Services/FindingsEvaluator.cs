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

    public static FindingsEvaluationResult Evaluate(
        SecurityStatus? status,
        bool isSecurityConfigured,
        string? securityUnavailableReason,
        BackupStatusSnapshot? backup,
        string backupMode,
        int backupMaxAgeDays,
        DateTimeOffset nowUtc,
        bool? deviceHasBatteryOverride = null,
        WingetCheck? wingetCheck = null)
    {
        string normalizedBackupMode = AppSettings.NormalizeBackupMode(backupMode);
        int normalizedMaxAgeDays = AppSettings.NormalizeBackupMaxAgeDays(backupMaxAgeDays);

        var findings = new List<SecurityFinding>();
        var unknowns = new List<string>();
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
            EvaluateSecurityStatus(status, nowUtc, deviceHasBatteryOverride, findings, unknowns, caveats);
        }

        var outdated = OutdatedPrograms.Select(status, wingetCheck, nowUtc);
        EvaluateOutdatedPrograms(outdated, status is not null, findings, unknowns);

        if (string.Equals(normalizedBackupMode, "auto", StringComparison.Ordinal))
        {
            EvaluateBackup(backup, normalizedMaxAgeDays, nowUtc, findings, unknowns);
        }

        // Order: Important first, then Warning (stable within each severity).
        var orderedFindings = findings
            .OrderBy(f => f.Severity == FindingSeverity.Important ? 0 : 1)
            .ToList();

        bool isFullyClean = orderedFindings.Count == 0
            && unknowns.Count == 0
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
            headline = "Žádné nálezy ve zjištěných údajích";
            var reasons = new List<string>(caveats);
            if (unknowns.Count > 0)
            {
                reasons.Add("Některé údaje se nepodařilo zjistit.");
            }
            reason = string.Join(" ", reasons);
        }

        return new FindingsEvaluationResult(
            orderedFindings,
            unknowns,
            headline,
            reason,
            isFullyClean)
        {
            UnknownVersionsText = outdated is { Unknown.Count: > 0 } ? OutdatedPrograms.FormatUnknown(outdated.Unknown) : null
        };
    }

    private static void EvaluateSecurityStatus(
        SecurityStatus status,
        DateTimeOffset nowUtc,
        bool? deviceHasBatteryOverride,
        List<SecurityFinding> findings,
        List<string> unknowns,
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
                    FindingSeverity.Important,
                    "Antivirová ochrana je vypnutá",
                    "Zapnout ochranu v reálném čase"));
            }
            else if (!status.Antivirus.Any(a => a.Enabled == true))
            {
                unknowns.Add("Antivir");
            }
        }
        else if (status.Defender is not null)
        {
            if (status.Defender.Realtime == false)
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Important,
                    "Ochrana v reálném čase (Defender) je vypnutá",
                    "Zapnout ochranu v reálném čase"));
            }
            else if (status.Defender.Realtime is null)
            {
                unknowns.Add("Defender – ochrana v reálném čase");
            }
        }
        else
        {
            unknowns.Add("Antivir");
        }

        // 2. Firewall (each profile separately)
        if (status.Firewall is null)
        {
            unknowns.Add("Firewall");
        }
        else
        {
            EvaluateFirewallProfile(status.Firewall.Domain, "doména", findings, unknowns);
            EvaluateFirewallProfile(status.Firewall.Private, "privátní síť", findings, unknowns);
            EvaluateFirewallProfile(status.Firewall.Public, "veřejná síť", findings, unknowns);
        }

        // 3. Disks health & wear
        if (status.Disks is null)
        {
            unknowns.Add("Zdraví disků");
        }
        else if (status.Disks.Count > 0)
        {
            foreach (var disk in status.Disks)
            {
                string diskName = SecurityStatusService.TruncateText(disk.Name, 80) ?? "Disk";

                if (string.IsNullOrWhiteSpace(disk.Health))
                {
                    unknowns.Add($"Zdraví disku ({diskName})");
                }
                else if (string.Equals(disk.Health.Trim(), "Unhealthy", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Important,
                        $"Porucha disku ({diskName})",
                        "Hned zálohovat, ověřit zálohu, plánovat výměnu"));
                }
                else if (string.Equals(disk.Health.Trim(), "Warning", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Warning,
                        $"Varování stavu disku ({diskName})",
                        "Hned zálohovat, ověřit zálohu, plánovat výměnu"));
                }
                else if (!string.Equals(disk.Health.Trim(), "Healthy", StringComparison.OrdinalIgnoreCase))
                {
                    unknowns.Add($"Zdraví disku ({diskName})");
                }

                if (disk.Wear is int wear)
                {
                    if (wear >= DiskWearWarningThresholdPct)
                    {
                        findings.Add(new SecurityFinding(
                            FindingSeverity.Warning,
                            $"Vysoké opotřebení disku {diskName} ({wear} %)",
                            "Naplánovat výměnu disku"));
                    }
                }
                else
                {
                    unknowns.Add($"Opotřebení disku ({diskName})");
                }
            }
        }

        // 4. BitLocker on C:
        var cVolume = status.Bitlocker?.FirstOrDefault(v =>
            string.Equals(v.Mount?.Trim(), "C:", StringComparison.OrdinalIgnoreCase));

        if (cVolume is null || string.IsNullOrWhiteSpace(cVolume.Protection))
        {
            unknowns.Add("Šifrování C:");
        }
        else if (!string.Equals(cVolume.Protection.Trim(), "On", StringComparison.OrdinalIgnoreCase))
        {
            bool hasBattery = deviceHasBatteryOverride ?? (status.Battery is not null);
            findings.Add(new SecurityFinding(
                hasBattery ? FindingSeverity.Important : FindingSeverity.Warning,
                "Disk C: není šifrovaný (BitLocker)",
                "Zapnout šifrování, klíč uložit mimo počítač"));
        }

        // 5. Outdated antivirus definitions / Defender signatures
        if (status.Antivirus is { Count: > 0 })
        {
            var enabledAvs = status.Antivirus.Where(a => a.Enabled == true).ToList();
            if (enabledAvs.Any(a => a.Outdated == true))
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    "Definice antiviru jsou zastaralé",
                    "Aktualizovat definice"));
            }
            else if (enabledAvs.Count > 0 && enabledAvs.All(a => a.Outdated is null))
            {
                unknowns.Add("Aktuálnost definic antiviru");
            }
        }
        else
        {
            if (status.Defender?.Signatures is DateTimeOffset sigAt)
            {
                if ((nowUtc - sigAt) > TimeSpan.FromDays(DefenderSignaturesMaxAgeDays))
                {
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Warning,
                        $"Signatury Defenderu jsou starší než {DefenderSignaturesMaxAgeDays} dní",
                        "Aktualizovat definice"));
                }
            }
            else
            {
                unknowns.Add("Signatury Defenderu");
            }
        }

        // 6. Windows Update lastInstall > 35 days
        if (status.Updates?.LastInstall is DateTimeOffset lastInstall)
        {
            if ((nowUtc - lastInstall) > TimeSpan.FromDays(WindowsUpdatesMaxAgeDays))
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    $"Aktualizace Windows nebyly instalovány déle než {WindowsUpdatesMaxAgeDays} dní",
                    "Vyhledat aktualizace ve Windows Update"));
            }
        }
        else
        {
            unknowns.Add("Poslední aktualizace Windows");
        }

        // 7. Reboot pending
        if (status.Updates?.RebootPending == true)
        {
            findings.Add(new SecurityFinding(
                FindingSeverity.Warning,
                "Systém čeká na restart",
                "Restartovat"));
        }
        else if (status.Updates?.RebootPending is null)
        {
            unknowns.Add("Čeká na restart");
        }

        // 8. OS lastBoot > 30 days
        if (status.Os?.LastBoot is DateTimeOffset lastBoot)
        {
            if ((nowUtc - lastBoot) > TimeSpan.FromDays(OsLastBootMaxAgeDays))
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    $"Počítač nebyl restartován déle než {OsLastBootMaxAgeDays} dní",
                    "Restartovat"));
            }
        }
        else
        {
            unknowns.Add("Poslední spuštění systému");
        }

        // 9. RDP enabled without NLA
        if (status.Rdp?.Enabled is null)
        {
            unknowns.Add("Vzdálená plocha");
        }
        else if (status.Rdp.Enabled == true)
        {
            if (status.Rdp.Nla == false)
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    "Vzdálená plocha nemá zapnuté ověření NLA",
                    "Zapnout ověření na úrovni sítě (NLA)"));
            }
            else if (status.Rdp.Nla is null)
            {
                unknowns.Add("Ověření NLA");
            }
        }

        // 10. SMBv1
        if (status.Smb1 == true)
        {
            findings.Add(new SecurityFinding(
                FindingSeverity.Warning,
                "Protokol SMBv1 je zapnutý",
                "Vypnout SMBv1"));
        }
        else if (status.Smb1 is null)
        {
            unknowns.Add("SMBv1");
        }

        // 11. Crashes (bluescreen >= 1, unexpected >= 2)
        if (status.Crashes is null)
        {
            unknowns.Add("Restarty a modré obrazovky");
        }
        else
        {
            string periodText = status.Crashes.Days is int d && d > 0
                ? string.Create(CultureInfo.InvariantCulture, $"za posledních {d} dní")
                : "za sledované období";

            if (status.Crashes.Bluescreen is null)
            {
                unknowns.Add("Modré obrazovky");
            }
            else if (status.Crashes.Bluescreen.Value >= BluescreenWarningThreshold)
            {
                int bs = status.Crashes.Bluescreen.Value;
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Modré obrazovky: {bs} ({periodText})"),
                    "Prohlížeč událostí"));
            }

            if (status.Crashes.Unexpected is null)
            {
                unknowns.Add("Restarty bez řádného vypnutí");
            }
            else if (status.Crashes.Unexpected.Value >= UnexpectedRestartWarningThreshold)
            {
                int unexp = status.Crashes.Unexpected.Value;
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Restarty bez řádného vypnutí: {unexp} ({periodText})"),
                    "Prohlížeč událostí"));
            }
        }

        // 12. Secure Boot
        if (status.SecureBoot == false)
        {
            findings.Add(new SecurityFinding(
                FindingSeverity.Warning,
                "Secure Boot je vypnutý",
                "Zapnout v UEFI, předem mít klíč BitLockeru"));
        }
        else if (status.SecureBoot is null)
        {
            unknowns.Add("Secure Boot");
        }

        // 13. Battery health < 60 % (only when battery object is present)
        if (status.Battery is not null)
        {
            if (status.Battery.HealthPct is null)
            {
                unknowns.Add("Zdraví baterie");
            }
            else if (status.Battery.HealthPct.Value < BatteryHealthWarningThresholdPct)
            {
                findings.Add(new SecurityFinding(
                    FindingSeverity.Warning,
                    string.Create(CultureInfo.InvariantCulture, $"Nízká kondice baterie ({status.Battery.HealthPct.Value} %)"),
                    "Zvážit výměnu baterie"));
            }
        }
    }

    private static void EvaluateOutdatedPrograms(
        OutdatedPrograms? outdated,
        bool hasAudit,
        List<SecurityFinding> findings,
        List<string> unknowns)
    {
        if (outdated is null)
        {
            if (hasAudit)
            {
                unknowns.Add("Zastaralé programy");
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
            SourceText: outdated.SourceText));
    }

    private static void EvaluateFirewallProfile(
        bool? enabled,
        string profileLabel,
        List<SecurityFinding> findings,
        List<string> unknowns)
    {
        if (enabled == false)
        {
            findings.Add(new SecurityFinding(
                FindingSeverity.Important,
                $"Firewall je vypnutý ({profileLabel})",
                "Zapnout firewall v daném profilu"));
        }
        else if (enabled is null)
        {
            unknowns.Add($"Firewall: {profileLabel}");
        }
    }

    private static void EvaluateBackup(
        BackupStatusSnapshot? backup,
        int maxAgeDays,
        DateTimeOffset nowUtc,
        List<SecurityFinding> findings,
        List<string> unknowns)
    {
        if (backup is null || backup.Availability != BackupSourceAvailability.Available || backup.Jobs.Count == 0)
        {
            string reason = !string.IsNullOrWhiteSpace(backup?.AvailabilityReason)
                ? $" ({backup.AvailabilityReason})"
                : string.Empty;
            unknowns.Add($"Zálohování{reason}");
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
                        FindingSeverity.Important,
                        $"Poslední běh zálohy „{jobLabel}“ skončil chybou",
                        "Otevřít Veeam a přečíst důvod, zálohu spustit znovu"));
                    break;

                case BackupJobResultKind.Warning:
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Warning,
                        $"Poslední běh zálohy „{jobLabel}“ skončil s upozorněním",
                        "Zkontrolovat důvod z protokolu; při nedostatku místa uvolnit cíl zálohy",
                        Detail: job.WarningDetail,
                        DetailTooltip: job.WarningDetailFull));
                    break;

                case BackupJobResultKind.Unknown:
                    unknowns.Add($"Zálohování ({jobLabel})");
                    break;
            }

            if (job.LastCompletedAt is DateTimeOffset lastCompleted)
            {
                TimeSpan age = nowUtc - lastCompleted;
                if (age > doubleLimit)
                {
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Important,
                        string.Create(CultureInfo.InvariantCulture, $"Poslední dokončená záloha „{jobLabel}“ je starší než {maxAgeDays * 2} dní"),
                        "Zkontrolovat dostupnost cíle a spustit zálohu"));
                }
                else if (age > limit)
                {
                    findings.Add(new SecurityFinding(
                        FindingSeverity.Warning,
                        string.Create(CultureInfo.InvariantCulture, $"Poslední dokončená záloha „{jobLabel}“ je starší než {maxAgeDays} dní"),
                        "Zkontrolovat dostupnost cíle a spustit zálohu"));
                }
            }
            else if (job.LastRunResult != BackupJobResultKind.Error)
            {
                unknowns.Add($"Poslední dokončená záloha ({jobLabel})");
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
