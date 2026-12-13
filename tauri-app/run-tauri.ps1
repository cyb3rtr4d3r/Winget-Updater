param(
    [ValidateSet("dev", "build", "build-frontend", "test-rust")]
    [string]$Action = "dev"
)

$ErrorActionPreference = "Stop"

$cargoBin = Join-Path $env:USERPROFILE ".cargo\bin"
if ((Test-Path $cargoBin) -and ($env:PATH -notlike "*$cargoBin*")) {
    $env:PATH = "$cargoBin;$env:PATH"
}

$sourceDir = $PSScriptRoot
$buildRoot = Join-Path $env:LOCALAPPDATA "Winget-Updater-Build"
$workDir = Join-Path $buildRoot "tauri-work"
$env:CARGO_TARGET_DIR = Join-Path $buildRoot "tauri-target"
New-Item -ItemType Directory -Force -Path $workDir | Out-Null

# Sync only source files to local NTFS disk (keeps node_modules and target off Google Drive)
robocopy $sourceDir $workDir /MIR /XD node_modules target dist gen .git /XF run-tauri.ps1 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) {
    throw "Robocopy failed with exit code $LASTEXITCODE"
}

Push-Location $workDir
try {
    if ($Action -eq "test-rust") {
        Set-Location (Join-Path $workDir "src-tauri")
        cargo test
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        return
    }

    if (-not (Test-Path (Join-Path $workDir "node_modules"))) {
        Write-Host "Installing npm packages in $workDir..."
        npm install
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    switch ($Action) {
        "build-frontend" {
            npm run build
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        "dev" {
            npm run tauri dev
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        "build" {
            npm run tauri build
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
    }
}
finally {
    Pop-Location
}
