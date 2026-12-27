param(
    [ValidateSet("All", "Wpf", "Tauri")]
    [string]$Target = "All",

    [string]$OutputDir = (Join-Path $env:USERPROFILE "Software\PortableSW\Winget-Updater")
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

# Ensure dotnet and cargo are reachable even in fresh/non-reloaded shells
$extraPaths = @(
    "C:\Program Files\dotnet",
    (Join-Path $env:USERPROFILE ".cargo\bin")
)
foreach ($p in $extraPaths) {
    if ((Test-Path $p) -and ($env:Path -notlike "*$p*")) {
        $env:Path = "$p;$env:Path"
    }
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

function Copy-WithLockCheck([string]$source, [string]$destination) {
    if (-not (Test-Path $source)) {
        throw "Výstupní soubor nebyl nalezen: $source"
    }
    try {
        Copy-Item -Path $source -Destination $destination -Force
    }
    catch {
        throw "Nepodařilo se přepsat '$destination'. Zavři prosím běžící aplikaci a zkus to znovu.`n$($_.Exception.Message)"
    }
}

Push-Location $repoRoot
try {
    if ($Target -in @("All", "Wpf")) {
        Write-Host "`n=== Sestavuji WPF-UI (.NET 10) Release single-file ===" -ForegroundColor Cyan
        $wpfPublishDir = Join-Path $env:LOCALAPPDATA "Winget-Updater-Build\publish\wpf"
        New-Item -ItemType Directory -Force -Path $wpfPublishDir | Out-Null

        dotnet publish "src\WingetUpdater\WingetUpdater.csproj" `
            -c Release `
            -r win-x64 `
            --self-contained false `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:DebugType=None `
            -p:DebugSymbols=false `
            -o $wpfPublishDir
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        $wpfSrc = Join-Path $wpfPublishDir "WingetUpdater.exe"
        $wpfDst = Join-Path $OutputDir "WingetUpdater-WPF.exe"
        Copy-WithLockCheck $wpfSrc $wpfDst
        Write-Host "OK: $wpfDst" -ForegroundColor Green
    }

    if ($Target -in @("All", "Tauri")) {
        Write-Host "`n=== Sestavuji Tauri v2 (Rust + React) Release ===" -ForegroundColor Cyan
        & (Join-Path $repoRoot "tauri-app\run-tauri.ps1") -Action build
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        $tauriSrc = Join-Path $env:LOCALAPPDATA "Winget-Updater-Build\tauri-target\release\winget-updater-tauri.exe"
        $tauriDst = Join-Path $OutputDir "WingetUpdater-Tauri.exe"
        Copy-WithLockCheck $tauriSrc $tauriDst
        Write-Host "OK: $tauriDst" -ForegroundColor Green
    }

    Write-Host "`n=== Hotovo! Fixní spustitelné soubory v: $OutputDir ===" -ForegroundColor Green
    Get-ChildItem -Path $OutputDir -Filter "WingetUpdater-*.exe" |
        Select-Object Name, @{Name="MB";Expression={[math]::Round($_.Length / 1MB, 2)}}, LastWriteTime |
        Format-Table -AutoSize
}
finally {
    Pop-Location
}
