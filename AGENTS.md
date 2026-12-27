# Winget-Updater — Sdílená pravidla pro všechny konverzace

Tento soubor platí automaticky pro všechny konverzace a agenty pracující v tomto repozitáři (Globální architekt, WPF-UI i Tauri v2).

## 1. FEATURE-first přístup a parita funkcí (`FEATURES.md`)
- **`FEATURES.md` je jediný zdroj pravdy** pro funkční paritu mezi variantami **WPF-UI (.NET 10)** a **Tauri v2 (Rust + React)**.
- Před zahájením implementace nové funkce nebo synchronizace vždy zkontroluj `FEATURES.md` a řiď se jeho specifikací (včetně datových/konfiguračních kontraktů).
- Po dokončení funkce a úspěšném průchodu testů vždy aktualizuj příslušný řádek v `FEATURES.md` na `✅` pro svou variantu a zapiš změnu do `CHANGELOG.md` pod svou variantu (`WPF-UI` nebo `Tauri v2`).

## 2. Monorepo na jedné větvi `main`
- **Nepřepínej git větve** (obě vývojové konverzace sdílejí stejnou lokální složku na Google Disku).
- **Do `main` se nezapisuje přímo.** Hotové commity pošli bez přepnutí větve: `git push origin HEAD:refs/heads/agy/<téma>`. Pull request otevírá a slučuje (merge commit) vlastník; potom `git pull --ff-only`.
- Každá vývojová konverzace commituje **pouze své soubory** a používá konvenční prefix:
  - WPF-UI: `src/WingetUpdater/`, `tests/WingetUpdater.Tests/` → `feat(wpf):`, `fix(wpf):`, `test(wpf):`
  - Tauri v2: `tauri-app/` → `feat(tauri):`, `fix(tauri):`, `test(tauri):`
  - Sdílené dokumenty (`README.md`, `FEATURES.md`, `AGENTS.md`, `scripts/`): `docs:`, `chore:`

## 3. Build cache a fixní Release cesty
- **Žádné build artefakty na Google Disk:** `bin/`, `obj/`, `node_modules/`, `target/`, `dist/` zůstávají přesměrované v `%LOCALAPPDATA%\Winget-Updater-Build`.
- Fixní spustitelné Release `.exe` se nasazují přes `.\scripts\publish-local.ps1 -Target <Wpf|Tauri|All>` do `%USERPROFILE%\Software\PortableSW\Winget-Updater\`.

## 4. Konfigurační soubory (portable vedle `.exe`)
- WPF-UI ukládá konfiguraci do `<složka-.exe>\settings-wpf.json` (fallback `%LOCALAPPDATA%\Winget-Updater\settings-wpf.json`).
- Tauri v2 ukládá konfiguraci do `<složka-.exe>\settings-tauri.json` (fallback `%LOCALAPPDATA%\Winget-Updater\settings-tauri.json`).
- Oba soubory používají jednotné camelCase JSON klíče definované v `FEATURES.md`.

## 5. Komunikace a rozhodování
- Při každém dotazu, rozhodování nebo výběru mezi možnostmi **vždy nabídni a jasně označ doporučenou variantu** (jako první volbu s označením „Doporučeno“ / `(Recommended)`) a uveď stručný důvod proč.
