# Winget-Updater

Moderní desktopová UI/UX aplikace pro Windows 11 nad funkcí `winget upgrade`.

Repozitář obsahuje **dvě plnohodnotné varianty** vedle sebe pro přímé srovnání:
1. **WPF-UI (.NET 10 / C#)** – nativní Windows 11 Fluent Design (Mica) v `src/WingetUpdater/`
2. **Tauri v2 (Rust + React / TypeScript)** – lehká web-view varianta v `tauri-app/`

## Implementované MVP funkce (obě varianty)

- **Přehled dostupných aktualizací** z `winget upgrade` (název, ID, aktuální → nová verze, zdroj) včetně živého vyhledávání.
- **Výběr balíčků pomocí checkboxů** (výchozí: vše vybráno, tlačítka *Vybrat vše / Zrušit výběr*) + hlavní tlačítko **Aktualizovat vše / vybrané (N)** a možnost operaci kdykoli **Zastavit**.
- **Živý průběh aktualizace** – celkový progress bar s procenty, stavový odznak u každého balíčku (*Připraveno / Ve frontě / Aktualizuje se… / Hotovo / Chyba / Zrušeno*) a rozbalitelný **živý log** s tlačítky *Kopírovat* a *Vymazat*.
- **Přepínače chování**:
  - `--silent` (tichá instalace)
  - `--accept-package-agreements` (automatické přijetí licencí)
  - `--include-unknown` (zahrnutí balíčků s neznámou verzí, automaticky obnoví seznam)
- **Souhrn výsledků** po dokončení (úspěšné / neúspěšné / zrušené) s tlačítkem **Zopakovat neúspěšné**.
- **Světlý / tmavý motiv** (automaticky podle systému + ruční přepínač).

## Build cache mimo Google Disk

Všechny dočasné build složky (`bin/`, `obj/`, `node_modules/`, `target/`, `dist/`) jsou přesměrovány na lokální NTFS disk do `%LOCALAPPDATA%\Winget-Updater-Build`, takže složka na Google Disku zůstává čistá a buildy jsou rychlé:

- **.NET / WPF-UI:** [Directory.Build.props](Directory.Build.props) (`UseArtifactsOutput` + `ArtifactsPath`).
- **Tauri v2:** [tauri-app/run-tauri.ps1](tauri-app/run-tauri.ps1) zrcadlí pouze zdrojáky do `%LOCALAPPDATA%\Winget-Updater-Build\tauri-work` a tam spouští `npm` a `cargo` (`target-dir` v `%LOCALAPPDATA%\Winget-Updater-Build\tauri-target`).

```text
Winget-Updater/
├── Directory.Build.props                 # Přesměrování .NET bin/obj do %LOCALAPPDATA%\Winget-Updater-Build
├── WingetUpdater.slnx                    # .NET 10 řešení (WPF-UI)
├── src/WingetUpdater/                    # WPF-UI aplikace (Models, Services, ViewModels, Views)
├── tests/WingetUpdater.Tests/            # xUnit testy parseru
└── tauri-app/                            # Tauri v2 aplikace (React + TypeScript + Rust)
    ├── run-tauri.ps1                     # Spouštěcí/build skript přes lokální C: cache
    ├── src/                              # React + TypeScript UI
    └── src-tauri/                        # Rust backend (winget.rs, parser.rs + unit testy)
```

## Spuštění a testy

### 1. WPF-UI varianta (.NET 10)
```powershell
# Spuštění aplikace
dotnet run --project src\WingetUpdater\WingetUpdater.csproj

# Spuštění unit testů
dotnet test WingetUpdater.slnx

# Release build (výstup v %LOCALAPPDATA%\Winget-Updater-Build\bin\WingetUpdater\release\)
dotnet build WingetUpdater.slnx -c Release
```

### 2. Tauri v2 varianta (Rust + React)
Požadavky: Node.js, Rust (`rustup`) a Visual Studio C++ Build Tools (MSVC linker).

```powershell
# Vývojové spuštění Tauri okna
.\tauri-app\run-tauri.ps1 -Action dev

# Build pouze frontendu (TypeScript + Vite)
.\tauri-app\run-tauri.ps1 -Action build-frontend

# Rust unit testy parseru
.\tauri-app\run-tauri.ps1 -Action test-rust

# Produkční Tauri build
.\tauri-app\run-tauri.ps1 -Action build
```

### 3. Fixní spustitelné Release verze (kdykoli ke spuštění)
Aktuální samostatné Release `.exe` obou variant se nasazují do fixní složky `C:\Users\Pavel\Software\PortableSW\Winget-Updater`:
- **WPF-UI:** `C:\Users\Pavel\Software\PortableSW\Winget-Updater\WingetUpdater-WPF.exe`
- **Tauri v2:** `C:\Users\Pavel\Software\PortableSW\Winget-Updater\WingetUpdater-Tauri.exe`

Obnovení po nových úpravách:
```powershell
# Sestaví a aktualizuje obě verze (nebo jen jednu: -Target Wpf / -Target Tauri)
.\scripts\publish-local.ps1 -Target All
```

## Možná rozšíření do další fáze
- Podpora ignorovaných / připnutých balíčků (`winget pin`).
- Běh v system trayi a plánovaná kontrola aktualizací s Windows notifikacemi.
- Jednosouborové publikování (`PublishSingleFile`) pro WPF-UI nebo MSI/NSIS instalátor pro Tauri.

## Vývojové konvence (monorepo)
- **Jedna hlavní větev `main`:** Obě varianty se vyvíjejí na větvi `main` v oddělených složkách (`src/` + `tests/` vs. `tauri-app/`), bez přepínání větví ve sdíleném workspace.
- **Scoped commity:** Každý vývojový proud přidává do commitu jen své soubory (`git add src/ tests/` nebo `git add tauri-app/`) a používá prefix `feat(wpf):`, `fix(wpf):`, `feat(tauri):`, `fix(tauri):`, případně `docs:` / `chore:`.
- **Sdílené soubory (`README.md`, `FEATURES.md`, `CHANGELOG.md`):** Koordinuje globální architekt; funkční paritu mezi oběma verzemi hlídá matice v [FEATURES.md](FEATURES.md), v `CHANGELOG.md` oddělujeme změny po variantách (`WPF-UI` / `Tauri v2`).
