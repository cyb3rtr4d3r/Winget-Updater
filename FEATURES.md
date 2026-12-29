# FEATURES.md — Matice parity funkcí (WPF-UI vs. Tauri v2)

Tento soubor je **jediným zdrojem pravdy** pro funkční paritu mezi oběma variantami aplikace **Winget-Updater**:
- **WPF-UI (.NET 10 / C#):** `src/WingetUpdater/` + `tests/WingetUpdater.Tests/`
- **Tauri v2 (Rust + React/TS):** `tauri-app/`

> **Pro vývojové konverzace:**
> - Pokud dostaneš pokyn *„Synchronizuj podle `FEATURES.md`“*, implementuj položky označené `⬜` pro svou variantu a aktualizuj jejich stav na `✅`.
> - Architektonické novinky a další fáze přidává primárně konverzace **Globální architekt**.

Legenda: `✅` Hotovo • `🚧` Rozpracováno • `⬜` Čeká na implementaci

---

## Fáze 1 — MVP (v0.1.x)

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F1.1 | Načtení a parsování `winget upgrade` | EN i CZ hlavičky (`K dispozici`), verze s mezerami (`5.9.3 (3169)`, `< 3.14.7`), čištění ANSI a spinnerů | ✅ | ✅ |
| F1.2 | Výběr balíčků + vyhledávání | Checkboxy (výchozí: vše vybráno), *Vybrat vše / Zrušit výběr*, živé filtrování podle názvu/ID/zdroje | ✅ | ✅ |
| F1.3 | Dávková aktualizace + zrušení | Sekvenční aktualizace vybraných balíčků, celkový progress bar, stav u každého řádku, tlačítko **Zastavit** | ✅ | ✅ |
| F1.4 | Přepínače chování `winget` | `--silent`, `--accept-package-agreements`, `--include-unknown` (automaticky obnoví seznam) | ✅ | ✅ |
| F1.5 | Živý výstup (log) | Rozbalitelný monospace log s auto-scrollem, tlačítka *Kopírovat* a *Vymazat* | ✅ | ✅ |
| F1.6 | Souhrn a opakování neúspěšných | Banner s počty (úspěšné / neúspěšné / zrušené) + tlačítko **Zopakovat neúspěšné** | ✅ | ✅ |
| F1.7 | Světlý / tmavý motiv | Sledování systémového motivu + přepínač v horní liště | ✅ | ✅ |
| F1.8 | Build cache mimo Google Disk | Veškeré `bin/`, `obj/`, `node_modules/`, `target/`, `dist/` přesměrovány do `%LOCALAPPDATA%\Winget-Updater-Build` | ✅ | ✅ |
| F1.9 | Unit testy parseru | Automatizované testy pro EN/CZ výstup a čištění šumu | ✅ | ✅ |

---

## Fáze 2 — UX a kvalita života (v0.2.0)

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F2.1 | Vlastní ikona aplikace | Vlastní Windows 11 ikona pro `.exe`, hlavní panel a titulkovou lištu | ✅ | ✅ |
| F2.2 | Perzistence nastavení (portable vedle `.exe`) | Ukládání přepínačů (`--silent`, `--accept-package-agreements`, `--include-unknown`), motivu, řazení a velikosti/pozice/stavu okna (s hlídáním hranic obrazovky) přímo do složky běžícího `.exe` jako `settings-wpf.json` / `settings-tauri.json` (fallback `%LOCALAPPDATA%\Winget-Updater\`) | ✅ | ✅ |
| F2.3 | Aktualizace jednotlivého balíčku | Tlačítko přímo na řádku balíčku pro okamžitou aktualizaci jen jedné aplikace | ✅ | ✅ |
| F2.4 | Klikací řazení sloupců | Řazení podle sloupců (*Balíček*, *Zdroj*, *Stav*) s indikátorem směru řazení | ✅ | ✅ |
| F2.5 | Kontextové menu na řádku | Pravé tlačítko na balíčku: *Aktualizovat tento balíček*, *Kopírovat ID balíčku*, *Kopírovat název balíčku* | ✅ | ✅ |
| F2.6 | Zobrazení verze aplikace | Zobrazení aktuální verze (např. `v0.2.0`) v hlavičce / titulkové liště | ✅ | ✅ |
| F2.7 | Rozšířené testy | Unit testy pro logiku filtrování, řazení, dávkovou/jednotlivou aktualizaci, opakování neúspěšných a ukládání nastavení | ✅ | ✅ |

### Konfigurační kontrakt (`F2.2`)
- **Primární cesta (portable):** přímo ve složce běžícího `.exe` (např. `%USERPROFILE%\Software\PortableSW\Winget-Updater\`):
  - WPF-UI: `Path.Combine(AppContext.BaseDirectory, "settings-wpf.json")`
  - Tauri v2: `current_exe().parent().join("settings-tauri.json")`
- **Fallback (jen pokud složka `.exe` není zapisovatelná):** `%LOCALAPPDATA%\Winget-Updater\settings-wpf.json` resp. `settings-tauri.json`.
- **Jednotné camelCase JSON klíče:** `useSilent`, `acceptPackageAgreements`, `includeUnknown` *(jen Tauri; WPF od v0.9.0 ignoruje)*, `showPinned`, `themePreference`, `windowWidth`, `windowHeight`, `windowLeft`, `windowTop`, `isWindowMaximized`, `sortColumn`, `sortDescending`, `securityAgentConfig` *(jen WPF)*, `securityAgentMode` *(jen WPF: `"auto"` | `"file"` | `"off"`)*, `runInBackground`, `trayHintShown`, `notifyFindings`, `notifyBackups`, `notifyUpdates` *(jen WPF)*, `accentSource` *(jen WPF: `"app"` | `"windows"`)*, `backupMode` *(jen WPF: `"auto"` | `"external"` | `"off"`)*, `backupMaxAgeDays` *(jen WPF: `1..30`)*, `autoUpdateApp` *(jen WPF: `bool`)*.

---

## Fáze 3 — Plánovaná rozšíření (v0.3.0+)

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F3.1 | Ignorované / připnuté balíčky | Podpora `winget pin` (připnutí/odepnutí balíčku, vizuální odlišení a filtrování) | ✅ | ✅ |
| F3.2 | System tray + plánovaná kontrola | Minimalizace do oznamovací oblasti, periodická kontrola aktualizací na pozadí a Windows notifikace | ⬜ | ⬜ |
| F3.3 | Distribuční balíček | Single-file `.exe` (`PublishSingleFile`) pro WPF-UI / samostatné Release `.exe` pro Tauri v2 přes `scripts/publish-local.ps1` | ✅ | ✅ |
| F3.4 | Audit log a historie aktualizací | Sdílený portable append-only `audit-log.jsonl` vedle `.exe` (rotace při 5 MB, fallback `%LOCALAPPDATA%\Winget-Updater\`) + panel/okno **Historie** v UI (filtrování podle textu/stavu, tlačítko *Otevřít soubor logu*) | ✅ | ✅ |

### Kontrakt audit logu (`F3.4`)
- **Primární cesta (portable, sdílený soubor pro obě varianty):** `<složka-.exe>\audit-log.jsonl` (např. `%USERPROFILE%\Software\PortableSW\Winget-Updater\audit-log.jsonl`).
- **Fallback (jen pokud složka `.exe` není zapisovatelná):** `%LOCALAPPDATA%\Winget-Updater\audit-log.jsonl`.
- **Rotace:** Před zápisem zkontrolovat velikost; při dosažení `>= 5 MB` (`5 * 1024 * 1024` bajtů) přesunout stávající soubor na `audit-log.1.jsonl` (přepsat případný předchozí `.1`) a začít nový `audit-log.jsonl`.
- **Formát záznamu (1 řádek = 1 camelCase JSON objekt, UTF-8 bez BOM):**
  - `timestamp` (`string`, ISO 8601 UTC, např. `"2026-12-13T18:10:00Z"`)
  - `variant` (`"wpf" | "tauri"`)
  - `action` (`"upgrade" | "pin" | "unpin"`)
  - `packageId` (`string`)
  - `packageName` (`string`)
  - `fromVersion` (`string | null`)
  - `toVersion` (`string | null`)
  - `source` (`string`)
  - `status` (`"succeeded" | "failed" | "cancelled"`)
  - `exitCode` (`number`)
  - `durationMs` (`number`)
  - `errorMessage` (`string | null`)
- **UI Historie:** Přístupné z horní lišty (tlačítko *Historie*), zobrazuje záznamy od nejnovějších (včetně filtru podle textu/stavu a rozlišení varianty `wpf` / `tauri`) + tlačítko *Otevřít soubor logu* a *Obnovit*.
- **Testy:** Unit testy pro zápis/čtení JSONL, toleranci poškozených řádků a automatickou rotaci při překročení limitu.

---

## Fáze 4 — Zabezpečení (v0.5.0) *(jen WPF)*

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F4.1 | Zdroj dat | `AppSettings.SecurityAgentConfig` (`securityAgentConfig`, `string?`) = cesta k `gui.json`; zadává se v aplikaci výběrem souboru. Bez cesty je přepínač Zabezpečení skrytý a aplikace se chová jako dříve | ✅ | — *(jen WPF)* |
| F4.2 | Panel Zabezpečení | Přepínač Aktualizace / Zabezpečení (vzor: panel Historie). Karty Antivir, Firewall, Šifrování disku, Windows Update a restart, Vzdálená plocha, SMBv1; nahoře zařízení, čas a stáří sběru; neutrální zobrazení stavů (`zapnuto` / `vypnuto` / `nezjištěno`) | ✅ | — *(jen WPF)* |
| F4.3 | Audit nyní | Spuštění naplánované úlohy z `gui.json` přes `schtasks.exe /run /tn`, zobrazení průběhu, ukončení po novějším `lastAttempt.at`, limit 10 min, okamžitá chyba při nenulovém návratovém kódu; vypnuto při běhu jako správce | ✅ | — *(jen WPF)* |
| F4.4 | Nabídka po aktualizaci | Souhrn dávky (`ShowSummaryBanner`) nabídne tlačítko *Spustit audit*, pokud je panel nastavený a alespoň jeden balíček uspěl | ✅ | — *(jen WPF)* |
| F4.5 | Odkaz na portál | Tlačítko s viditelnou `https` doménou z `portalUrl`; bez platné `portalUrl` skryté | ✅ | — *(jen WPF)* |
| F4.6 | Testy panelu Zabezpečení | Unit testy pro čtení/validaci `gui.json` a `status.json`, stavy panelu, stáří dat, bezpečnostní kontroly cest/URL/názvu úlohy, argumenty `schtasks`, polling a zpětnou kompatibilitu `settings-wpf.json` | ✅ | — *(jen WPF)* |

### Kontrakt panelu Zabezpečení (schema 1)
- Neznámé JSON klíče se ignorují, každé pole smí být `null`. Časy jsou ISO 8601 UTC a zobrazují se v místním čase.
- Validace konfigurace (`gui.json`): `taskName` musí odpovídat `\A\\[\w .-]+(\\[\w .-]+)*\z`, `statusFile` musí být lokální cesta `X:\…` (bez UNC, `\\?\`, `\\.\` a `..`), `portalUrl` musí být absolutní `https` URL bez přihlašovacích údajů.
- Čtení souborů s `FileShare.ReadWrite | FileShare.Delete`, limit 1 MB, při `IOException` 5 pokusů po 200 ms. Texty ze souboru se zobrazují jen jako prostý text zkrácený na 200 znaků.
- `bitlocker[].protection`: `On`, `Off`, `Unknown` (jiná hodnota = `nezjištěno`). `lastAttempt.delivered` je po neúspěšném pokusu `null`.
- `defender`: `null` nebo objekt `{"realtime": bool | null, "signatures": ISO 8601 UTC | null}` (např. `{"realtime": true, "signatures": "2026-12-20T03:00:00Z"}`).

```json
{"schema": 1, "taskName": "\\Example\\Device audit", "statusFile": "C:\\ProgramData\\Example\\public\\status.json", "portalUrl": "https://portal.example/devices"}
```

```json
{
  "schema": 1,
  "device": "DEMO-PC",
  "lastAttempt": {"at": "2026-12-20T18:01:10Z", "ok": true, "error": null, "delivered": true},
  "collectedAt": "2026-12-20T18:00:08Z",
  "os": {"caption": "Microsoft Windows 11 Pro", "build": "26300", "lastBoot": "2026-12-14T05:26:14Z"},
  "updates": {"lastInstall": "2026-12-19T22:46:25Z", "rebootPending": false},
  "antivirus": [{"name": "Example AV", "enabled": true, "outdated": false}],
  "defender": {"realtime": true, "signatures": "2026-12-20T03:00:00Z"},
  "firewall": {"Domain": true, "Private": true, "Public": true},
  "bitlocker": [{"mount": "C:", "protection": "Off"}],
  "rdp": {"enabled": true, "nla": true},
  "smb1": false,
  "outdated": [
    {"id": "Example.App", "name": "Example App", "current": "1.0", "available": "1.1", "versionKnown": true},
    {"id": "Example.Tool", "name": "Example Tool", "current": "Unknown", "available": "2.0", "versionKnown": false}
  ],
  "outdatedCount": 1,
  "unknownCount": 1,
  "outdatedCheckedAt": "2026-12-20T18:00:08Z",
  "collectErrors": 0
}
```

**Programy (od v0.9.0, schema zůstává 1):** `outdated` nejvýš 200 položek, `null` = nezjištěno, `[]` = nic k aktualizaci, chybějící klíč = starší skript auditu (aplikace ukáže jen `outdatedCount`). `outdatedCount` počítá jen programy se známou verzí, `unknownCount` ostatní. `outdatedCheckedAt` je čas posledního úspěšného dotazu na `winget`, ne běhu auditu.

---

## Fáze 5 — Nový vzhled (v0.6.0–v0.7.0) *(jen WPF)*

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F5.1 | Levé menu | `ui:NavigationView`: Přehled, Aktualizace (odznak s počtem, při 0 skrytý), Zabezpečení, Historie; dole Nastavení. Pod 1000 px jen ikony s popiskem po najetí. Bez tlačítka zpět. Aplikace začíná na Přehledu | ✅ | — *(jen WPF)* |
| F5.2 | Přehled | Název počítače a Windows; karta aktualizací (počet, názvy, čas kontroly, Aktualizovat vše, Vybrat); karta auditu (stáří, odesláno, restart, Audit nyní, Podrobnosti); stručné zabezpečení; poslední 4 záznamy historie. Bez nastaveného `gui.json` se karta auditu i zabezpečení nezobrazí a zbytek vyplní místo | ✅ | — *(jen WPF)* |
| F5.3 | Aktualizace | Seznam, hledání, Možnosti (čtyři přepínače v rozbalovací nabídce), Zkontrolovat; spodní lišta s počtem vybraných, aktivními volbami, Výstup winget a hlavním tlačítkem. Za běhu lišta ukazuje průběh a Zastavit, po dokončení souhrn, Zopakovat neúspěšné a Spustit audit | ✅ | — *(jen WPF)* |
| F5.4 | Zabezpečení | Skupiny Ochrana, Systém a data, Vzdálený přístup místo šesti karet; stejné údaje a stavová hlášení, navíc `outdatedCount` („Zastaralé programy“). Stejně pojmenovaný antivir se stejným stavem jen jednou. Bez `gui.json` prázdný stav s tlačítkem Vybrat soubor | ✅ | — *(jen WPF)* |
| F5.5 | Historie | Filtry a údaje, důvod u neúspěchu, Otevřít log, Obnovit. Zopakovat jen u neúspěšné aktualizace balíčku, který je právě v seznamu | ✅ | — *(jen WPF)* |
| F5.6 | Nastavení | Volby winget, motiv, barva, `gui.json` (vybrat, odpojit), verze aplikace | ✅ | — *(jen WPF)* |
| F5.7 | Barva | Nový klíč `accentSource`: `"app"` (výchozí) nebo `"windows"`. Vlastní barva `#35B8C9` v tmavém a `#0B7A8A` ve světlém motivu. Červená pro chyby a závažnost `Důležité` v Nálozích (kontrast ≥ 4,5 : 1 v obou motivech). Neutrální stavy zabezpečení zůstávají neutrální | ✅ | — *(jen WPF)* |
| F5.8 | Telemetrie na Přehledu | Procesor (%, graf 2 min), paměť (obsazeno z celku, graf), pevné disky (volné z celku), doba běhu; jen při viditelném Přehledu, v paměti (60 vzorků), bez práv správce | ✅ | — *(jen WPF)* |
| F5.9 | Audity v historii | Zápis `action: "audit"` do `audit-log.jsonl` při auditu z aplikace (`packageId` a `packageName` prázdné, stav, trvání) | ✅ | — *(jen WPF)* |
| F5.10 | Značky stavů zabezpečení | Neutrální vektorové značky před textem na Přehledu i v Zabezpečení (`zapnuto`, `vypnuto`, `částečně`, `nezjištěno`) z výčtu `SecurityStateKind`, tyrkysová vždy vlastní podle motivu | ✅ | — *(jen WPF)* |
| F5.11 | Baterie na Přehledu | Procenta, nabíjení (`BatteryFlag & 8`) a stav `v zásuvce` přes `GetSystemPowerStatus` (`BatteryFlag` 128 = skrýt řádek, 255 = `nezjištěno`) | ✅ | — *(jen WPF)* |
| F5.12 | Výstraha málo místa na disku | Pevný disk s `< 10 %` volného místa zobrazuje oranžovou ikonu a text `málo místa` s kontrastem ≥ 4,5 : 1 v obou motivech (přesně `10 %` bez výstrahy) | ✅ | — *(jen WPF)* |
| F5.13 | Top 3 procesy podle paměti | Součet `WorkingSet64` podle názvu procesu (`Process.GetProcesses`), označení `přibližně`, obnova po 10 s | ✅ | — *(jen WPF)* |
| F5.14 | Zdraví počítače v Zabezpečení | Volitelná skupina z `disks`, `crashes` (*Restarty bez řádného vypnutí* + *Modré obrazovky*), `secureBoot`, `tpm` (*zapnuto / nepřipraven / nenalezen / nezjištěno*), `battery` v `status.json` (schema 1); skrytá, chybí-li všech 5 klíčů | ✅ | — *(jen WPF)* |

---

## Fáze 6 — Samoaktualizace (v0.8.0) *(jen WPF)*

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F6.1 | Velopack | NuGet `Velopack` a nástroj `vpk` připnuté na `1.2.161`; vlastní `Program.Main` s `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()` jako prvním příkazem; `packId = WingetUpdaterApp` | ✅ | — *(jen WPF)* |
| F6.2 | Podepsaný zdroj | Vlastní `SignedGitHubUpdateSource` (`IUpdateSource`): HTTPS-only, limit 1 MB a timeout, ověření ECDSA podpisu nad raw bajty `releases.win.json` před parsováním JSON, kontrola `PackageId`, jen plné balíčky, 64hex `SHA256`, `FileName` bez cesty | ✅ | — *(jen WPF)* |
| F6.3 | Podpis | ECDSA P-256 + SHA-256 (`System.Security.Cryptography`), sdílený `ReleaseSignatureVerifier` (aplikace + `tools/ReleaseSigner`), seznam veřejných klíčů (hlavní + záložní); stačí platný podpis jedním z nich, prázdný seznam odmítne všechny aktualizace | ✅ | — *(jen WPF)* |
| F6.4 | Kontrola | Odložená kontrola po startu bez blokování okna, poté 1× za 24 h a ručně v Nastavení; `AllowVersionDowngrade = false` | ✅ | — *(jen WPF)* |
| F6.5 | Nastavení | Přepínač `Aktualizovat aplikaci automaticky` (`autoUpdateApp`, výchozí zapnuto), verze, čas a výsledek poslední kontroly; vypnuto = jen upozornění a tlačítko stažení | ✅ | — *(jen WPF)* |
| F6.6 | Výměna | Nenápadný pruh „Nová verze X je připravená“ + „Restartovat a aktualizovat“; jinak při ukončení (`WaitExitThenApplyUpdates`, bez restartu); nikdy během běžící aktualizace balíčků nebo auditu | ✅ | — *(jen WPF)* |
| F6.7 | Chyby | Síťové chyby při automatické kontrole tiše; neplatný/chybějící podpis = viditelné varování „Vydání není podepsané, aktualizace odmítnuta“; každý pokus do `audit-log.jsonl` | ✅ | — *(jen WPF)* |
| F6.8 | Data | Nainstalovaná aplikace (`UpdateManager.IsInstalled`) ukládá nastavení a historii výhradně do `%LOCALAPPDATA%\Winget-Updater`; přenosná se chová jako dříve a samoaktualizaci nenabízí | ✅ | — *(jen WPF)* |
| F6.9 | Převzetí dat | V Nastavení „Převzít nastavení z přenosné verze“: výběr složky, kopie `settings-wpf.json` a `audit-log.jsonl`, zdroj beze změny, existující data nepřepsat bez potvrzení | ✅ | — *(jen WPF)* |

---

## Fáze 7 — Nálezy a přehlednost (v0.8.0) *(jen WPF)*

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F7.1 | Grafy Procesor a Paměť | Rámeček s linkami 100 % / 50 % / 0 % a popisky `100 %` / `0 %`, výška aspoň 64 px, pevně 60 vzorků zprava (při méně než 60 levá část prázdná), bez deformace při změně šířky okna | ✅ | — *(jen WPF)* |
| F7.2 | Název počítače v záhlaví | V titulkovém pruhu za názvem aplikace na všech stránkách, zkrácení výpustkou s tooltipem, `Window.Title = "<počítač> – Winget-Updater"`, okamžitá aktualizace z `HomeViewModel.ComputerName` | ✅ | — *(jen WPF)* |
| F7.3 | Stránka Nálezy | Položka menu za Zabezpečením (`Ctrl+4`, Historie `Ctrl+5`), odznak s počtem (při 0 skrytý), čistý vyhodnocovač (`FindingsEvaluator`), nejdřív `Důležité` (červeně, ikona + slovo), pak `Upozornění` (oranžově, ikona + slovo), pevné texty nápravy, sdílené příkazy ze Zabezpečení | ✅ | — *(jen WPF)* |
| F7.4 | Poctivé stavy | Hodnota `null` = řádek `Nezjištěno: …` (nikdy nález ani „v pořádku“). „Žádné nálezy“ jen při platném čerstvém auditu (≤ 10 dní), úspěšném posledním pokusu a bez nezjištěných údajů; poznámka pod seznamem o úplném vyhodnocení v portálu | ✅ | — *(jen WPF)* |
| F7.5 | O aplikaci | Položka pod Nastavením: ikona, název, verze, krátké SHA commitu, režim (nainstalovaná/přenosná), verze .NET a Windows, stav samoaktualizace, vložený `CHANGELOG.md` („Co je nového“), odkaz na GitHub, tlačítko „Otevřít složku s daty“, knihovny a licence | ✅ | — *(jen WPF)* |
| F7.6 | Stav zálohování | Karta „Zálohování“ na Přehledu (zdroj za `IBackupStatusSource`, výchozí `VeeamEventLogBackupSource` přes `EventLogReader` mimo UI vlákno, max 500 událostí, 190/110/191, upozornění počítáno jako dokončená s důvodem za `Job details:` max 200 znaků bez zápisu do logu), obnova každých 15 min, nezávisí na `gui.json` | ✅ | — *(jen WPF)* |
| F7.7 | Zálohování v Nastavení | Klíče `backupMode` (`"auto"` / `"external"` / `"off"`, výchozí `"auto"`) a `backupMaxAgeDays` (1–30, výchozí 3) v `settings-wpf.json` | ✅ | — *(jen WPF)* |

---

## Fáze 8 — Jednotné nálezy (v0.9.0) *(jen WPF)*

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F8.1 | Nález s názvy | Prvních 5 programů s verzemi, zbytek „a další N“, zdroj a čas údaje. Starší skript auditu: jen počet a vysvětlení | ✅ | — *(jen WPF)* |
| F8.2 | Neznámé verze | `current` = `Unknown` nebo prázdné; `< 1.2.3` je známá. Vlastní skupina na konci seznamu, bez předvýběru, mimo odznak, nález i hromadnou aktualizaci; v Nálezech samostatný řádek | ✅ | — *(jen WPF)* |
| F8.3 | Jeden zdroj pravdy | Novější z `winget-check.json` (`checkedAt`) a `outdatedCheckedAt`; údaj z budoucnosti (víc než 1 h) se ignoruje. Bez připnutých a právě aktualizovaných programů | ✅ | — *(jen WPF)* |
| F8.4 | Automatické připojení auditu | `HKLM\SOFTWARE\Winget-Updater`, hodnota `SecurityAgentConfig` (64bitový pohled) = místní cesta `X:\…` ke `gui.json`; UNC a síťové jednotky se odmítnou. `securityAgentMode`: chybí-li, platí `file` s vyplněnou cestou, jinak `auto` | ✅ | — *(jen WPF)* |
| F8.5 | Beru na vědomí | `findings-state.json` v datové složce: `code` (stálý, `FindingCodes`), závažnost, `level`, `items`, `occurrences`, otisk SHA-256, `acceptedAt`, `expiresAt`. Upozornění 30/90 dní, důležité nejvýš 7. Konec: vypršení, zhoršení, nebo vyřešení potvrzené úspěšným zdrojem; nedostupný zdroj přijetí nechává. Neplatný záznam se nepoužije, poškozený soubor se odloží jako `.bad`. Jen přijaté nálezy = „Žádné nové nálezy, přijaté: N“ | ✅ | — *(jen WPF)* |
| F8.6 | Běh na pozadí | Jen nainstalovaná aplikace. Nabídka pruhem do odpovědi, volba v Nastavení (`runInBackground`: chybí = nerozhodnuto). `HKCU\…\Run`, hodnota `Winget-Updater` = `"<cesta>" --background`, bez práv správce; odinstalace ji smaže. Chybí-li zápis při zapnuté volbě, nabídne se znovu | ✅ | — *(jen WPF)* |
| F8.7 | Jedna instance | Mutex a událost `Local\` s názvem podle složky aplikace; druhé spuštění ukáže okno první, spuštění s `--background` jen skončí. Na končící instanci čeká 10 s (na pozadí), jinak 1 s | ✅ | — *(jen WPF)* |
| F8.8 | Ikona a úspornost | `NotifyIcon` jen ve třídě `TrayIcon`. Křížek skryje okno, je-li běh na pozadí zapnutý; konec relace Windows aplikaci vždy ukončí. Plán `BackgroundSchedule`: takt 1 min, audit a zálohy 15 min, `winget` a nová verze 24 h (po chybě `winget` 4 h); skok času nad 3 min = probuzení, kontrola se zpožděním do 5 min. `winget` se sám spouští jen se skrytým oknem | ✅ | — *(jen WPF)* |
| F8.9 | Upozornění | Jen se skrytým oknem, z nepřijatých nálezů, jedno souhrnné; stejný kód nejdřív za 7 dní (`notified` ve `findings-state.json`). Jen názvy nálezů, nikdy podrobnosti zálohy. Druhy: `notifyFindings`, `notifyBackups`, `notifyUpdates` | ✅ | — *(jen WPF)* |
| F8.10 | Výměna verze na pozadí | Skryté okno a žádná práce: updater čeká na konec procesu, aplikace řádně skončí a spustí se s `--background`. Stejná verze znovu nejdřív za 24 h (`lastUpdateAttempt`). Při odhlášení Windows se výměna nespouští | ✅ | — *(jen WPF)* |
| F8.11 | Restart | `shutdown.exe /r /t 0` plnou cestou, bez `/f`, jen po potvrzení a ne během práce. Připomenutí 20:00 místního času dnes nebo zítra (`restartReminder`), zmeškané přijde po probuzení, restart ho zruší. Restart novější než audit: „čeká na restart“ je nezjištěno | ✅ | — *(jen WPF)* |
