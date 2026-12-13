# Winget-Updater

Moderní desktopová UI/UX aplikace pro Windows 11 nad funkcí `winget upgrade`, postavená na **C# / .NET 10** a **WPF-UI (Fluent Design / Mica)**.

## Aktuální stav (MVP implementováno)

Všechny plánované MVP funkce jsou implementovány, pokryty parser testy a ověřeny na reálném výstupu `winget`:

- **Přehled dostupných aktualizací** z `winget upgrade` (název, ID, aktuální → nová verze, zdroj) včetně živého vyhledávání.
- **Výběr balíčků pomocí checkboxů** (výchozí: vše vybráno, tlačítka *Vybrat vše / Zrušit výběr*) + hlavní tlačítko **Aktualizovat vše / vybrané (N)** a možnost operaci kdykoli **Zastavit**.
- **Živý průběh aktualizace** – celkový progress bar s procenty, stavový odznak a indikátor u každého balíčku (*Připraveno / Ve frontě / Aktualizuje se… / Hotovo / Chyba / Zrušeno*) a rozbalitelný **živý log** s tlačítky *Kopírovat* a *Vymazat*.
- **Přepínače chování**:
  - `--silent` (tichá instalace)
  - `--accept-package-agreements` (automatické přijetí licencí)
  - `--include-unknown` (zahrnutí balíčků s neznámou verzí, automaticky obnoví seznam)
- **Souhrn výsledků** po dokončení (úspěšné / neúspěšné / zrušené) s tlačítkem **Zopakovat neúspěšné**.
- **Nativní Windows 11 Fluent Design** (Mica efekt, automatické sledování systémového světlého/tmavého motivu + přepínač v titulkové liště).

## Architektura a build cache mimo Google Disk

Dočasné build výstupy (`bin/` a `obj/`) jsou přesměrovány pomocí [Directory.Build.props](Directory.Build.props) (`UseArtifactsOutput` + `ArtifactsPath`) na lokální disk do `%LOCALAPPDATA%\Winget-Updater-Build`. Složka projektu na Google Disku tak zůstává čistá a buildy jsou rychlé.

```text
Winget-Updater/
├── Directory.Build.props                 # Přesměrování bin/obj do %LOCALAPPDATA%\Winget-Updater-Build
├── WingetUpdater.slnx                    # .NET 10 řešení
├── src/WingetUpdater/
│   ├── Models/                           # Datové modely (WingetPackage, UpgradeOptions, stavy)
│   ├── Services/                         # WingetService + lokalizačně odolný WingetOutputParser
│   ├── ViewModels/                       # MainViewModel, PackageItemViewModel (CommunityToolkit.Mvvm)
│   ├── Converters/                       # Hodnotové konvertory pro UI
│   └── Views/                            # MainWindow (WPF-UI FluentWindow)
└── tests/WingetUpdater.Tests/            # xUnit testy parseru (EN/CZ výstup, ANSI/spinner znaky)
```

## Spuštění a testy

Požadavky: Windows 10/11 s nainstalovaným `winget` a **.NET 10 SDK**.

```powershell
# Spuštění aplikace
dotnet run --project src\WingetUpdater\WingetUpdater.csproj

# Spuštění unit testů
dotnet test WingetUpdater.slnx

# Release build (výstup v %LOCALAPPDATA%\Winget-Updater-Build\bin\WingetUpdater\release\)
dotnet build WingetUpdater.slnx -c Release
```

## Možná rozšíření do další fáze
- Podpora ignorovaných / připnutých balíčků (`winget pin`).
- Běh v system trayi a plánovaná kontrola aktualizací s Windows notifikacemi.
- Jednosouborové publikování (`dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true`) pro snadné spouštění z nabídky Start.
