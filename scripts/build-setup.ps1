# Builds dist\ControlDeckSetup-<version>.exe. Needs Inno Setup 6 (winget install JRSoftware.InnoSetup).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $root '.cache\publish'
$env:TEMP = Join-Path $root '.cache\tmp'; $env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:TEMP | Out-Null

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup' }

Push-Location (Join-Path $root 'ui')
try { pnpm install --silent; pnpm build | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'UI build failed.' } } finally { Pop-Location }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
foreach ($project in 'ControlDeck.Agent', 'ControlDeck.App') {
    dotnet publish (Join-Path $root "src\$project") -c Release -o $stage --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
}

$version = (Get-Item (Join-Path $stage 'ControlDeck.App.exe')).VersionInfo.ProductVersion -replace '\+.*$'
& $iscc "/DAppVersion=$version" /Qp (Join-Path $root 'installer\ControlDeck.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
Get-Item (Join-Path $root "dist\ControlDeckSetup-$version.exe")
