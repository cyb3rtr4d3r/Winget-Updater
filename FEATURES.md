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
- **Primární cesta (portable):** přímo ve složce běžícího `.exe` (např. `C:\Users\Pavel\Software\PortableSW\Winget-Updater\`):
  - WPF-UI: `Path.Combine(AppContext.BaseDirectory, "settings-wpf.json")`
  - Tauri v2: `current_exe().parent().join("settings-tauri.json")`
- **Fallback (jen pokud složka `.exe` není zapisovatelná):** `%LOCALAPPDATA%\Winget-Updater\settings-wpf.json` resp. `settings-tauri.json`.
- **Jednotné camelCase JSON klíče:** `useSilent`, `acceptPackageAgreements`, `includeUnknown`, `showPinned`, `themePreference`, `windowWidth`, `windowHeight`, `windowLeft`, `windowTop`, `isWindowMaximized`, `sortColumn`, `sortDescending`.

---

## Fáze 3 — Plánovaná rozšíření (v0.3.0+)

| ID | Funkce | Specifikace | WPF-UI | Tauri v2 |
|---|---|---|---|---|
| F3.1 | Ignorované / připnuté balíčky | Podpora `winget pin` (připnutí/odepnutí balíčku, vizuální odlišení a filtrování) | ✅ | ✅ |
| F3.2 | System tray + plánovaná kontrola | Minimalizace do oznamovací oblasti, periodická kontrola aktualizací na pozadí a Windows notifikace | ⬜ | ⬜ |
| F3.3 | Distribuční balíček | Single-file `.exe` (`PublishSingleFile`) pro WPF-UI / samostatné Release `.exe` pro Tauri v2 přes `scripts/publish-local.ps1` | ✅ | ✅ |
| F3.4 | Audit log a historie aktualizací | Sdílený portable append-only `audit-log.jsonl` vedle `.exe` (rotace při 5 MB, fallback `%LOCALAPPDATA%\Winget-Updater\`) + panel/okno **Historie** v UI (filtrování podle textu/stavu, tlačítko *Otevřít soubor logu*) | ⬜ | ⬜ |

### Kontrakt audit logu (`F3.4`)
- **Primární cesta (portable, sdílený soubor pro obě varianty):** `<složka-.exe>\audit-log.jsonl` (např. `C:\Users\Pavel\Software\PortableSW\Winget-Updater\audit-log.jsonl`).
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
