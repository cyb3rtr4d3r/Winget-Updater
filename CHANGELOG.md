# Changelog

Všechny významné změny v projektu **Winget-Updater (WPF-UI / .NET 10)** jsou dokumentovány v tomto souboru.

Formát vychází z [Keep a Changelog](https://keepachangelog.com/cs/1.1.0/) a projekt používá [Sémantické verzování](https://semver.org/lang/cs/).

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
