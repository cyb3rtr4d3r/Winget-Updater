param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$Commit,

    [Parameter(Mandatory = $true)]
    [string]$PrivateKeyPath,

    [string]$RepoUrl = "https://github.com/cyb3rtr4d3r/Winget-Updater.git",
    [string]$GitHubRepo = "cyb3rtr4d3r/Winget-Updater",
    [string]$VpkVersion = "1.2.161"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $PrivateKeyPath)) {
    throw "Soukromý klíč nebyl nalezen: $PrivateKeyPath"
}

# Must stay outside Winget-Updater-Build: MSBuild excludes everything under ArtifactsPath from compilation.
$workRoot = Join-Path $env:LOCALAPPDATA "Winget-Updater-Release"
$cloneDir = Join-Path $workRoot "repo"
$publishDir = Join-Path $workRoot "publish"
$releasesDir = Join-Path $workRoot "releases"

if (Test-Path $workRoot) {
    Remove-Item -Path $workRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $workRoot | Out-Null

Write-Host "=== 1. Čistý klon repozitáře do $cloneDir ===" -ForegroundColor Cyan
git clone --no-checkout $RepoUrl $cloneDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Push-Location $cloneDir
try {
    git checkout --detach $Commit
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $actualSha = (git rev-parse HEAD).Trim()
    if ($actualSha -ne $Commit) {
        throw "Neshoda SHA: očekáváno $Commit, skutečnost $actualSha."
    }
    git merge-base --is-ancestor $actualSha origin/main
    if ($LASTEXITCODE -ne 0) { throw "Commit $actualSha není ve větvi main." }

    [xml]$csproj = Get-Content "src\WingetUpdater\WingetUpdater.csproj"
    $versionText = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($versionText)) {
        throw "Nepodařilo se přečíst <Version> z WingetUpdater.csproj."
    }
    $tagName = "v$versionText"

    $existingTag = git tag -l $tagName
    if (-not [string]::IsNullOrWhiteSpace($existingTag)) {
        throw "Tag $tagName už v repozitáři existuje."
    }

    # "release list" is empty before the first release; "release view" fails and stops Windows PowerShell 5.1.
    $latestTag = (gh release list --repo $GitHubRepo --exclude-drafts --exclude-pre-releases --limit 1 --json tagName -q '.[].tagName')
    if ($LASTEXITCODE -ne 0) { throw "Nepodařilo se zjistit poslední vydání na GitHubu (gh auth login?)." }
    if (-not [string]::IsNullOrWhiteSpace($latestTag)) {
        $latestVer = [version]($latestTag.Trim().TrimStart('v'))
        $nextVer = [version]$versionText
        if ($nextVer -le $latestVer) {
            throw "Verze v .csproj ($nextVer) není vyšší než poslední vydání ($latestVer)."
        }
    }

    Write-Host "=== 2. Kontrola klíčů a spuštění testů ===" -ForegroundColor Cyan
    dotnet run --project "tools\ReleaseSigner\ReleaseSigner.csproj" -- check-keys
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet test WingetUpdater.slnx
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "=== 3. Publish win-x64 self-contained (bez single-file) ===" -ForegroundColor Cyan
    dotnet publish "src\WingetUpdater\WingetUpdater.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "=== 4. Balení Velopack (vpk $VpkVersion, bez delty) ===" -ForegroundColor Cyan
    $vpkTool = dotnet tool list -g | Where-Object { $_ -match "^vpk\s+$([regex]::Escape($VpkVersion))\s" }
    if (-not $vpkTool) {
        throw "Nástroj vpk ve verzi $VpkVersion nebyl nalezen. Nainstalujte jej: dotnet tool install -g vpk --version $VpkVersion"
    }

    vpk pack `
        --packId WingetUpdaterApp `
        --packVersion $versionText `
        --packDir $publishDir `
        --mainExe WingetUpdater.exe `
        --delta None `
        --outputDir $releasesDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "=== 5. Podpis a okamžité ověření releases.win.json ===" -ForegroundColor Cyan
    $manifestPath = Join-Path $releasesDir "releases.win.json"
    $sigPath = Join-Path $releasesDir "releases.win.json.sig"
    if (-not (Test-Path $manifestPath)) {
        throw "Soubor $manifestPath nebyl vytvořen."
    }

    dotnet run --project "tools\ReleaseSigner\ReleaseSigner.csproj" -- sign $manifestPath $PrivateKeyPath $sigPath
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet run --project "tools\ReleaseSigner\ReleaseSigner.csproj" -- verify $manifestPath $sigPath
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n=== Souhrn připravovaného vydání ===" -ForegroundColor Yellow
    Write-Host "Verze:  $versionText ($tagName)"
    Write-Host "Commit: $actualSha"
    Write-Host "Soubory k nahrání:"
    $assets = Get-ChildItem -Path $releasesDir -File
    $assets | Select-Object Name, Length | Format-Table -AutoSize

    $confirm = Read-Host "Zveřejnit toto vydání na GitHubu ($GitHubRepo)? Napište ANO pro pokračování"
    if ($confirm -ne "ANO") {
        Write-Host "Vydání zrušeno uživatelem." -ForegroundColor Yellow
        exit 0
    }

    Write-Host "=== 6. Vytvářím koncept vydání (draft) a nahrávám soubory ===" -ForegroundColor Cyan
    $assetPaths = $assets | ForEach-Object { $_.FullName }
    gh release create $tagName @assetPaths `
        --repo $GitHubRepo `
        --target $actualSha `
        --title "Winget-Updater $tagName" `
        --generate-notes `
        --draft
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "=== 7. Zveřejňuji kompletní vydání $tagName ===" -ForegroundColor Green
    gh release edit $tagName --repo $GitHubRepo --draft=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "Hotovo: vydání $tagName bylo zveřejněno." -ForegroundColor Green
}
finally {
    Pop-Location
}
