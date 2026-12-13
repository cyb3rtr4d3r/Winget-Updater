# Changelog

Všechny významné změny v projektu **Winget-Updater (WPF-UI / .NET 10)** jsou dokumentovány v tomto souboru.

Formát vychází z [Keep a Changelog](https://keepachangelog.com/cs/1.1.0/) a projekt používá [Sémantické verzování](https://semver.org/lang/cs/).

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
