# Changelog

Všechny významné změny v projektu **Winget-Updater (WPF-UI / .NET 10)** jsou dokumentovány v tomto souboru.

Formát vychází z [Keep a Changelog](https://keepachangelog.com/cs/1.1.0/) a projekt používá [Sémantické verzování](https://semver.org/lang/cs/).

## [0.9.0] - 2026-12-29

### Přidáno
- **WPF-UI (`F8.1–F8.3`, Jednotné nálezy)**: nález o zastaralých programech uvádí názvy a verze (prvních 5, zbytek počtem) a svůj zdroj s časem. Bere novější z údajů: poslední úspěšnou kontrolu v aplikaci (`winget-check.json`), nebo audit. Po aktualizaci či připnutí programu se změní hned; neúspěšná kontrola starší platný údaj nepřepíše.
- **WPF-UI (`F8.4`)**: aplikace najde konfiguraci auditu sama podle registru; Nastavení má stavy Automaticky / Ručně vybraný soubor / Odpojeno.
- **WPF-UI (`F8.5`, Beru na vědomí)**: nález jde přijmout na 30 nebo 90 dní, důležitý na 7. Přesune se do části Přijaté s datem konce a tlačítkem Vrátit a nepočítá se do odznaku. Po vypršení nebo zhoršení (vyšší závažnost, vyšší počet, nová položka) se hlásí znovu.

- **WPF-UI (`F8.6–F8.8`, Běh na pozadí)**: nainstalovaná aplikace nabídne spouštění po přihlášení s ikonou u hodin (Otevřít, Zkontrolovat, Ukončit). Zavření okna ji pak jen skryje, druhé spuštění ukáže běžící okno. Se skrytým oknem se neměří výkon; audit a zálohy se čtou po 15 min, `winget` jednou za 24 h, po probuzení s náhodným zpožděním.
- **WPF-UI (`F8.9`, Upozornění)**: nové nálezy, zálohy a dostupné aktualizace v jednom upozornění, stejný nález nejdřív za 7 dní, přijatý nikdy. Každý druh jde vypnout.
- **WPF-UI (`F8.10`, Samoaktualizace se skrytým oknem)**: připravená verze se vymění sama a aplikace se vrátí k hodinám. Nepovedená výměna se neopakuje dřív než za 24 h.
- **WPF-UI (`F8.11`, Restart)**: u nálezu „čeká na restart“ jde restartovat hned po potvrzení, nebo si nechat připomenout ve 20:00 dnes či zítra. Aplikace sama nikdy nerestartuje.

### Změněno
- **WPF-UI (`F8.2`, Neznámé verze)**: `winget` se volá vždy s `--include-unknown`. Programy, u kterých nelze zjistit nainstalovanou verzi, mají vlastní skupinu, nejsou předem vybrané a nepočítají se do odznaku, nálezu ani do „Aktualizovat vše“. Volba „Zahrnout neznámé verze“ odpadla, starší nastavení se načte bez chyby.
- **WPF-UI / Odznak Aktualizace** nepočítá připnuté programy, stejně jako nález.

### Opraveno
- **WPF-UI / Nálezy**: po restartu se nález „čeká na restart“ z dřívějšího auditu už neukazuje, do dalšího auditu je nezjištěný.
- **Testy**: služba nastavení a záznamu s výslovně zadanou cestou už nesahá do složky uživatele.

## [0.8.2] - 2026-12-28

### Opraveno
- **WPF-UI / Seznam aktualizací**: když měly všechny nabízené programy krátká čísla verzí, oddělil `winget` sloupce jedinou mezerou, aplikace tabulku nepřečetla a hlásila „Všechny aplikace jsou aktuální“. Sloupce se nově určují i podle řádků tabulky (EN i CZ záhlaví, také seznam připnutých).
- **WPF-UI / Hlášení chyb**: nečitelný výstup nebo chyba programu `winget` se ukáže jako chyba kontroly, ne jako prázdný seznam.

## [0.8.1] - 2026-12-28

### Opraveno
- **WPF-UI / Posouvání stránek**: `NavigationView` obaloval stránky vnějším posuvníkem s neomezenou výškou, takže vlastní posuvník stránky se nezobrazil a kolečko myši nereagovalo (Nastavení, Přehled, Nálezy, O aplikaci i dlouhé seznamy). Stránky mají `ScrollViewer.CanContentScroll="False"`; přidán test posouvání.

## [0.8.0] - 2026-12-27

### Přidáno
- **WPF-UI (`F6.1–F6.9`, Samoaktualizace)**:
  - Integrace `Velopack` (`1.2.161`) s vlastním `Program.Main` (`VelopackApp.Build().SetAutoApplyOnStartup(false).Run()`), `packId = WingetUpdaterApp`.
  - Vlastní podepsaný zdroj `SignedGitHubUpdateSource` (`IUpdateSource`): stahuje `releases.win.json` a `releases.win.json.sig` pouze přes HTTPS (limit 1 MB, timeout), ověřuje ECDSA P-256 + SHA-256 podpis nad staženými bajty ještě před parsováním JSONu, vyžaduje shodu `PackageId`, pouze plné balíčky, 64znakový `SHA256` a bezpečný `FileName` bez cesty.
  - Sdílený ověřovač `ReleaseSignatureVerifier` (seznam veřejných klíčů: hlavní + záložní) a nástroj `tools/ReleaseSigner` (`keygen` s PBKDF2 ≥ 600 000 iterací a skrytým zadáním hesla, `sign`, `verify`, `check-keys`) + vydávací skript `scripts/release.ps1 -Commit <SHA>`.
  - Odložená kontrola po startu, periodická kontrola po 24 h a ruční kontrola v Nastavení (`autoUpdateApp`, výchozí zapnuto); pruh *„Nová verze X je připravená“* s tlačítkem *„Restartovat a aktualizovat“* a výměna při ukončení (`WaitExitThenApplyUpdates` bez restartu), nikdy během běžící aktualizace balíčků nebo auditu.
  - Oddělení dat pro nainstalovanou (`%LOCALAPPDATA%\Winget-Updater`) a přenosnou verzi + nástroj *„Převzít nastavení z přenosné verze“* bez přepsání existujících dat bez potvrzení.
- **WPF-UI (`F7.1–F7.7`, Nálezy a přehlednost)**:
  - `MetricSparkline` pro grafy Procesor a Paměť: rámeček s linkami `100 % / 50 % / 0 %`, výška ≥ 64 px, pevně 60 vzorků zprava bez deformace při změně šířky okna.
  - Název počítače v titulkovém pruhu na všech stránkách (zkrácený výpustkou s tooltipem) a `Window.Title = "<počítač> – Winget-Updater"`.
  - Stránka **Nálezy** (`Ctrl+4`, odznak s počtem, Historie posunuta na `Ctrl+5`): čistý vyhodnocovač `FindingsEvaluator` pro všechna pravidla auditu i zálohování, závažnost *Důležité* (červeně, ikona + slovo, kontrast ≥ 4,5 : 1) a *Upozornění* (oranžově), poctivé stavy (`Nezjištěno: …`), sdílené příkazy ze Zabezpečení.
  - Karta **Zálohování** na Přehledu (`IBackupStatusSource` + `VeeamEventLogBackupSource` přes `EventLogReader` mimo UI vlákno, události 190/110/191, důvod za `Job details:` zkrácený na 200 znaků bez zápisu do logu) a volby `backupMode` / `backupMaxAgeDays` v Nastavení.
  - Stránka **O aplikaci** pod Nastavením: ikona, verze, krátké SHA sestavení, režim, .NET/Windows, stav samoaktualizace, vložený `CHANGELOG.md`, odkaz na GitHub, tlačítko *„Otevřít složku s daty“* a licence použitých knihoven.

### Opraveno
- **WPF-UI / Revize před vydáním**: převzaté nastavení už nepřepíše uložení při zavření okna; úlohy Veeam Agent se rozliší podle skutečného tvaru zprávy; zaseknuté stahování se po limitu ukončí. Vydání vyžaduje dva různé veřejné klíče, commit z `main` a podpis ověřený klíči vestavěnými v aplikaci. `release.ps1` klonuje mimo složku artefaktů sestavení, projde i v repozitáři bez předchozího vydání a verzi `vpk` čte z `dotnet tool list`.
- **WPF-UI / Repozitář**: Odstraněny napevno zapsané uživatelské cesty (`$env:USERPROFILE`), `.gitignore` doplněn o `*.p8` a `*.pem`, a `ApplyDynamicBrushes` nastavuje `NavigationViewSelectionIndicatorForeground` pro vlastní barvu.
- **Testy**: Rozšířeno na **131 xUnit testů** (kompletní pokrytí pravidel `FindingsEvaluator`, Veeam zálohování, grafu `MetricSparkline`, podpisů ECDSA P-256, `SignedGitHubUpdateSource`, `AppUpdateService`, `AppDataPaths`, `PortableDataImporter` a STA vykreslení nových stránek).

## [0.7.1] - 2026-12-26

### Opraveno
- **WPF-UI**: `ApplyDynamicBrushes` v `SettingsViewModel` nově aktualizuje také klíče `ProgressBarForeground`, `ProgressRingForegroundThemeBrush`, `RadioButtonOuterEllipseCheckedStroke`, `RadioButtonOuterEllipseCheckedStrokePointerOver` a `LowSpaceWarningBrush`, takže ukazatele průběhu i přepínač barvy okamžitě odpovídají zvolenému motivu a zdroji barvy.
- **WPF-UI**: `SystemMetricsService.ParsePowerStatus` rozlišuje nabíjení (`BatteryFlag & 8`) a prosté připojení k síti (`ACLineStatus == 1` → *„100 %, v zásuvce“*).
- **WPF-UI**: Skupina *Zdraví počítače* zobrazuje *nezjištěno* i při `disks: null` nebo `crashes: null`, rozděluje `crashes` na dva řádky (*Restarty bez řádného vypnutí* a *Modré obrazovky*) a zpřesňuje stavy TPM (*zapnuto*, *nepřipraven*, *nenalezen*, *nezjištěno*).
- **WPF-UI**: Odpojení `gui.json` během probíhajícího načítání (`SetConfigPathAsync(null)`) korektně resetuje `IsLoading = false`.
- **WPF-UI**: `HomeViewModel.StopTelemetry` zahazuje `_previousCpuSample` (první hodnota po návratu nezkresluje průměr za pauzu) a při neúspěšném pozdějším čtení CPU zobrazuje *nezjištěno* místo starého čísla.
- **WPF-UI**: Výstraha *málo místa* používá ve světlém motivu tmavší oranžovou `#9A5B00` s kontrastem ≥ 4,5 : 1 na bílém pozadí.
- **Testy**: Rozšířeno na **100 xUnit testů** (testy pro všechny opravy revize včetně dynamických štětců, kontrastu výstrahy, baterie v zásuvce, TPM/crashes, resetu `IsLoading` a resetu CPU vzorku).

## [0.7.0] - 2026-12-26

### Přidáno
- **WPF-UI (`F5.8`, `F5.11–F5.13`, Etapa 2)**: Místní telemetrie na Přehledu bez práv správce (`SystemMetricsService`: `GetSystemTimes`, `GlobalMemoryStatusEx`, `DriveInfo`, `Environment.TickCount64`, `GetSystemPowerStatus`, `Process.GetProcesses`).
  - Procesor a paměť s 2minutovým `Polyline` grafem (60 vzorků v paměti, obnova po 2 s jen při viditelném Přehledu a neminimalizovaném okně), pevné disky (obnova po 60 s, oranžová výstraha *málo místa* pod 10 % volného místa), doba běhu, volitelný stav baterie (skrytý bez baterie) a 3 procesy s největší pamětí (*přibližně*, obnova po 10 s).
- **WPF-UI (`F5.9`)**: Audity spuštěné z aplikace se zapisují do `audit-log.jsonl` jako `action: "audit"` (kompatibilní se staršími verzemi i Tauri) a zobrazují se v Historii jako *Audit zařízení*.
- **WPF-UI (`F5.10`)**: Neutrální stavové značky (`SecurityStateGlyph` z výčtu `SecurityStateKind`: *zapnuto*, *vypnuto*, *částečně*, *nezjištěno*) před textem na Přehledu i v Zabezpečení, vždy ve vlastní tyrkysové barvě podle motivu (`#35B8C9` / `#0B7A8A`).
- **WPF-UI (`F5.14`)**: Volitelná skupina *Zdraví počítače* na stránce Zabezpečení z nepovinných klíčů `status.json` (`disks`, `crashes`, `secureBoot`, `tpm`, `battery`); skrytá, pokud chybí všech 5 klíčů.

### Opraveno
- **WPF-UI**: `RefreshRelativeTimes` za běhu auditu nepřepisuje nadpis *Audit právě běží…*; chyby připnutí balíčku (`TogglePin`) již nehlásí na Přehledu *Kontrola aktualizací selhala*; změna nebo odpojení `gui.json` během načítání zruší starý běh a načte novou konfiguraci.
- **WPF-UI**: `ProgressRing` a přepínač barvy v Nastavení respektují dynamickou barvu ovládacích prvků; nabídka *Možnosti* se zarovnává k pravému okraji tlačítka bez přesahu z okna; karty na stránce Zabezpečení jsou ve dvou nezávislých sloupcích bez prázdného místa pod kratšími kartami.
- **Testy**: Rozšířeno na **95 xUnit testů** (regresní testy A1–A3, testy telemetrie, baterie, hranice 10 % disku, slučování procesů, `action: "audit"`, značek `SecurityStateKind` a skupiny *Zdraví počítače*).

## [0.6.1] - 2026-12-26

### Opraveno
- **WPF-UI**: Tlačítka *Audit nyní* na Přehledu a *Spustit audit* po aktualizaci nyní počkají na případné probíhající sdílené načtení v `SecurityViewModel.RefreshAsync` (a pokud audit spustit nelze, zobrazí konkrétní důvod).
- **WPF-UI**: Přehled (`UpdatesHeadline`) i prázdný stav stránky *Aktualizace* (`IsEmptyState`) rozlišují stavy *ještě nezkontrolováno*, *kontrola selhala*, *kontrola zrušena* a *vše aktuální*.
- **WPF-UI**: Úspěšně aktualizované balíčky (`Succeeded`) se již nezapočítávají do zbývajícího počtu (`RemainingCount`), odznaku v menu, výběru *Vybrat vše* / *Aktualizovat vše* ani do nabídky *Zopakovat* v Historii (dostupnost se přepočítává i po dokončení dávky).
- **WPF-UI**: Dynamické sledování motivu Windows (`SystemThemeWatcher`) běží jen při volbě `System`, při změně motivu za běhu aplikuje i odpovídající vlastní barvu a chrání se proti rekurzivnímu volání `ApplicationThemeManager.Changed`.
- **WPF-UI**: Relativní stáří kontroly a auditu na Přehledu se obnovuje při otevření Přehledu a jednou za minutu (při viditelném okně); interval pod 1 minutu zobrazuje *právě teď*.
- **WPF-UI**: Druhé kliknutí na *Možnosti* čistě zavře rozbalovací nabídku (`OptionsPopup`), tlačítko *Zopakovat* v Historii je zakázáno při běžící operaci a dlouhé verze v seznamu se při úzkém okně (`820 × 560`) zalomí bez oříznutí.
- **Testy**: Rozšířeno na **84 xUnit testů** (regresní testy pro všechny opravy revize + STA layout test všech pěti stránek s naplněnými daty a `Measure/Arrange/UpdateLayout`).

## [0.6.0] - 2026-12-26

### Přidáno
- **WPF-UI (`F5.1–F5.7`, Etapa 1 nového vzhledu)**: Nové rozvržení s levým navigačním menu `ui:NavigationView` (*Přehled*, *Aktualizace* s odznakem počtu, *Zabezpečení*, *Historie*, v patičce *Nastavení*), kompaktní režim pod 1000 px šířky, klávesové zkratky (`Ctrl+1`–`Ctrl+4`, `Ctrl+,`, `F5`, `Esc`) a sdílené instance stránek přes `AppPageProvider` (přepínání stránek nepřeruší běžící operace ani neztratí výběr, hledání či řazení).
- **Přehled (`HomePage` / `HomeViewModel`)**: Přehled zařízení, karta aktualizací (*Aktualizovat vše*, *Vybrat*), volitelná karta auditu a stručného zabezpečení (skrytá bez nastaveného `gui.json`) a poslední 4 záznamy historie.
- **Aktualizace (`UpdatesPage`)**: Rozbalovací nabídka *Možnosti* (čtyři přepínače winget + výběr vše/nic), spodní stavová lišta s počtem vybraných, aktivními volbami, rozbalitelným *Výstupem winget*, průběhem/zastavením za běhu a souhrnem po dokončení (*Zopakovat neúspěšné*, *Spustit audit*).
- **Zabezpečení (`SecurityPage`)**: Nahrazuje původní overlay `SecurityPanel` třemi neutrálními skupinami (*Ochrana*, *Systém a data* včetně *Zastaralé programy*, *Vzdálený přístup*), slučováním duplicitních antivirů se stejným stavem a prázdným stavem s tlačítkem *Vybrat soubor* bez `gui.json`.
- **Historie (`HistoryPage` / `HistoryViewModel`)**: Zobrazení důvodu neúspěchu pod názvem balíčku a tlačítko *Zopakovat* pouze u neúspěšné aktualizace balíčku, který je aktuálně v seznamu dostupných aktualizací.
- **Nastavení (`SettingsPage` / `SettingsViewModel`) a barva (`F5.7`)**: Jediný vlastník nastavení `AppSettingsStore`, nový klíč `accentSource` (`"app"` = vlastní tyrkysová `#35B8C9` / `#0B7A8A`, nebo `"windows"` = barva systému Windows) s ověřeným kontrastem ≥ 4,5 : 1 v obou motivech.
- **Testy**: Rozšířeno na **78 xUnit testů** (nová sada `NavigationRedesignTests` včetně STA XAML testu všech pěti stránek, deduplikace antivirů, `accentSource`, `AppSettingsStore` a opakování z historie).

## [0.5.1] - 2026-12-26

### Opraveno
- **WPF-UI**: Opraveno zobrazování tlačítka **Portál** v panelu Zabezpečení – pole `_portalDomain` v `SecurityViewModel` nyní oznamuje také změnu `HasPortalUrl` (`[NotifyPropertyChangedFor(nameof(HasPortalUrl))]`).
- **Testy**: Rozšířeno na **64 xUnit testů** (přidán regresní test oznámení `PropertyChanged` pro `HasPortalUrl`).

## [0.5.0] - 2026-12-25

### Přidáno
- **WPF-UI (`F4.1–F4.6`)**: Volitelný panel **Zabezpečení** (`SecurityPanel`, `SecurityViewModel`, `SecurityStatusService`) napojený přes volitelný konfigurační soubor `gui.json` (`securityAgentConfig` v `settings-wpf.json`, bez nastavené cesty zůstává přepínač skrytý).
  - Neutrální zobrazení šesti karet (*Antivir*, *Firewall*, *Šifrování disku*, *Windows Update a restart*, *Vzdálená plocha*, *SMBv1*) se stavy `zapnuto` / `vypnuto` / `nezjištěno`, hlavičkou zařízení, místním časem a stářím sběru.
  - Spouštění naplánované úlohy (*Audit nyní*) přes `schtasks.exe /run /tn` s čekáním na novější `lastAttempt.at` (limit 10 min, vypnuto při běhu jako správce), nabídka *Spustit audit* po úspěšné dávkové aktualizaci a tlačítko pro otevření `https` portálu s viditelnou doménou.
  - Bezpečnostní validace názvu úlohy, lokální cesty ke stavovému souboru a `https` URL, čtení s `FileShare.ReadWrite | FileShare.Delete` (limit 1 MB, 5 pokusů při `IOException`) a zkracování textů na 200 znaků.
- **Testy**: Rozšířeno na **63 xUnit testů** (nová sada `SecurityPanelTests` a vzorové JSON soubory v `tests/WingetUpdater.Tests/Samples/`).

## [0.4.0] - 2026-12-13

### Přidáno
- **WPF-UI (`F3.4`)**: Sdílený portable audit log `<složka-.exe>\audit-log.jsonl` (`AuditLogService`, rotace při 5 MB na `audit-log.1.jsonl`, fallback `%LOCALAPPDATA%\Winget-Updater\`, UTF-8 bez BOM) zaznamenávající všechny akce `upgrade`, `pin` a `unpin` s měřením doby běhu + Fluent overlay panel **Historie** (filtrování podle textu a stavu, odznak varianty `wpf`/`tauri`, tlačítka *Obnovit* a *Otevřít soubor logu*).
- **Tauri v2 (`F3.4`)**: Plná parita sdíleného audit logu `<složka-.exe>\audit-log.jsonl` (`audit.rs`, rotace při 5 MB, fallback `%LOCALAPPDATA%\Winget-Updater\`, záznam akcí `upgrade`/`pin`/`unpin` včetně zrušených položek) + modální panel **Historie** v React UI (filtrování podle textu a stavu, odznak varianty `wpf`/`tauri`, *Obnovit* a *Otevřít soubor logu*).
- **Testy**: Rozšířeno na **28 xUnit testů** (WPF-UI) + **12 Rust unit testů** (Tauri v2: JSONL round-trip, tolerance poškozených řádků, rotace, ISO-8601 UTC).

## [0.3.0] - 2026-12-13

### Přidáno
- **WPF-UI (`F3.1`)**: Podpora připnutých / ignorovaných balíčků přes `winget pin` (`winget pin list`, `winget pin add`, `winget pin remove`, `winget upgrade --include-pinned`).
  - Vizuální odlišení připnutých balíčků v seznamu (odznak *Připnuto*, snížená neprůhlednost, ikona připnutí/odepnutí na řádku i v kontextovém menu).
  - Připnuté balíčky jsou ve výchozím stavu odškrtnuté a *Vybrat vše* je automaticky vynechá; přepínač *Zobrazit připnuté (N)* (`showPinned` v `settings-wpf.json`) umožňuje připnuté balíčky skrýt.
- **Tauri v2 (`F3.1`)**: Plná parita podpory připnutých / ignorovaných balíčků přes `winget pin` (`winget pin list`, `winget pin add`, `winget pin remove`, `winget upgrade --include-pinned`), vizuální odlišení (*Připnuto* odznak, snížená neprůhlednost, tlačítko připnout/odepnout na řádku i v kontextovém menu), vyloučení připnutých z hromadného výběru, přepínač *Zobrazit připnuté (N)* (`showPinned` v `settings-tauri.json`) a nativní `color-scheme` pro tmavý/světlý motiv.
- **Testy**: Rozšířeno na 22 xUnit testů (WPF-UI) + 8 Rust unit testů (Tauri v2: `parse_pin_list` EN/CZ/prázdný výstup + `showPinned` v `settings.rs`).

## [0.2.0] - 2026-12-13

### Přidáno
- **WPF-UI**: Vlastní Windows 11 Fluent ikona aplikace (`Assets/app.ico` a `Assets/app.png` pro `.exe`, hlavní panel i titulkovou lištu).
- **WPF-UI**: Portable perzistence nastavení do `<složka-.exe>\settings-wpf.json` (fallback `%LOCALAPPDATA%\Winget-Updater\settings-wpf.json`, camelCase JSON) – ukládání přepínačů, motivu, řazení a geometrie okna.
- **WPF-UI**: Tlačítko pro aktualizaci jednotlivého balíčku přímo na řádku, klikací řazení sloupců (*Balíček*, *Zdroj*, *Stav*), kontextové menu na řádku a zobrazení verze v titulkové liště.
- **Tauri v2**: Plná parita Fáze 2 (`v0.2.0`) – portable ukládání nastavení do `<složka-.exe>\settings-tauri.json` (fallback `%LOCALAPPDATA%\Winget-Updater\settings-tauri.json`) včetně obnovy velikosti/pozice okna, tlačítko pro aktualizaci jednotlivého balíčku, klikací řazení sloupců, kontextové menu na řádku, zobrazení verze v hlavičce a Rust unit testy (`settings.rs`).
- **Architektura**: Zavedena sdílená pravidla v `AGENTS.md`, matice parity `FEATURES.md` a nasazovací skript `scripts/publish-local.ps1` pro fixní portable Release `.exe`.
- **Testy**: 17 xUnit testů (WPF-UI) + 5 Rust unit testů (Tauri v2).

## [0.1.1] - 2026-12-13

### Opraveno
- **WPF-UI**: Opraven špatný kontrast (černé písmo) u názvů balíčků a nových verzí v seznamu v tmavém motivu (`TextFillColorPrimaryBrush` na `ListViewItem` i položkách šablony).
- **WPF-UI**: Opraveno ořezávání checkboxů v prvním sloupci seznamu balíčků (`MinWidth="0"`, `Padding="0"`).

## [0.1.0] - 2026-12-13

### Přidáno
- **WPF-UI**: Úvodní MVP aplikace v .NET 10 + WPF-UI (Fluent Design / Mica).
- Načítání a parsování `winget upgrade` (podpora anglických i českých hlaviček, odstranění ANSI kódů a spinnerů).
- Živé vyhledávání, hromadný výběr balíčků, dávková aktualizace s živým průběhem a rozbalitelným logem, zrušení operace a opakování neúspěšných balíčků.
- Přepínače `--silent`, `--accept-package-agreements`, `--include-unknown` a přepínání světlého/tmavého motivu.
- xUnit testy parseru v `tests/WingetUpdater.Tests/`.
- Přesměrování build artefaktů mimo Google Disk (`Directory.Build.props` → `%LOCALAPPDATA%\Winget-Updater-Build`).
