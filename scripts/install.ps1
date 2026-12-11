# Installs Control Deck as a normal Windows app. Run from an Administrator PowerShell:
#
#   D:\Workflow\MSI\scripts\install.ps1
#
# What it does:
#   - builds the app and copies it to the install folder
#   - registers the agent as a Windows service that starts with Windows
#   - adds a Start Menu shortcut and starts the tray icon at sign-in
#   - lists Control Deck under Settings > Apps > Installed apps (with Uninstall)
# Running it again upgrades the installed copy in place.
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'Control Deck'),
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an Administrator PowerShell.'
}

$root = Split-Path $PSScriptRoot -Parent
$service = 'ControlDeck.Agent'
$stage = Join-Path $root '.cache\publish'
$env:TEMP = Join-Path $root '.cache\tmp'; $env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:TEMP | Out-Null

Write-Host '1/5 Building...'
Push-Location (Join-Path $root 'ui')
try { pnpm install --silent; pnpm build | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'UI build failed.' } } finally { Pop-Location }
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
foreach ($project in 'ControlDeck.Agent', 'ControlDeck.App') {
    dotnet publish (Join-Path $root "src\$project") -c Release -o $stage --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
}
$version = (Get-Item (Join-Path $stage 'ControlDeck.App.exe')).VersionInfo.ProductVersion -replace '\+.*$'

Write-Host '2/5 Stopping any running copy...'
if (Get-Service $service -ErrorAction SilentlyContinue) { Stop-Service $service -Force -ErrorAction SilentlyContinue }
Get-Process ControlDeck.App, ControlDeck.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2

Write-Host "3/5 Copying files to $InstallDir..."
New-Item -ItemType Directory -Force $InstallDir | Out-Null
# Only administrators may change the program files: the agent runs as SYSTEM
# and trusts the tray app by its location in this folder.
icacls $InstallDir /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
Get-ChildItem $InstallDir -Exclude 'webview-data' | Remove-Item -Recurse -Force
Copy-Item (Join-Path $stage '*') $InstallDir -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $InstallDir -Force
# The panel's browser profile is the one folder the signed-in user may write to.
$data = Join-Path $InstallDir 'webview-data'
New-Item -ItemType Directory -Force $data | Out-Null
icacls $data /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null

Write-Host '4/5 Registering the service, shortcut and app entry...'
$agentExe = Join-Path $InstallDir 'ControlDeck.Agent.exe'
$appExe = Join-Path $InstallDir 'ControlDeck.App.exe'
if (Get-Service $service -ErrorAction SilentlyContinue) {
    sc.exe config $service binPath= "`"$agentExe`"" start= auto | Out-Null
} else {
    New-Service -Name $service -BinaryPathName "`"$agentExe`"" -DisplayName 'Control Deck Agent' -StartupType Automatic `
        -Description 'Reads temperatures and fan state and carries out Control Deck actions.' | Out-Null
}
sc.exe failure $service reset= 86400 actions= restart/5000/restart/5000/none/0 | Out-Null

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut((Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Control Deck.lnk'))
$link.TargetPath = $appExe; $link.WorkingDirectory = $InstallDir; $link.Description = 'Control Deck'; $link.Save()

Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name 'ControlDeck' -Value "`"$appExe`" --background"

$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ControlDeck'
New-Item $key -Force | Out-Null
$sizeKb = [int]((Get-ChildItem $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
$values = @{
    DisplayName     = 'Control Deck'
    DisplayVersion  = $version
    Publisher       = 'HexaPixora'
    InstallLocation = $InstallDir
    DisplayIcon     = $appExe
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'uninstall.ps1')`""
}
foreach ($name in $values.Keys) { Set-ItemProperty $key -Name $name -Value $values[$name] }
foreach ($name in 'NoModify', 'NoRepair') { Set-ItemProperty $key -Name $name -Value 1 -Type DWord }
Set-ItemProperty $key -Name 'EstimatedSize' -Value $sizeKb -Type DWord

Write-Host '5/5 Starting...'
Start-Service $service
if (-not $NoStart) {
    # Start the tray app as the normal (non-elevated) desktop user, not as this elevated shell.
    Start-Process explorer.exe "`"$(Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Control Deck.lnk')`""
}
Write-Host "Control Deck $version is installed. Open it from the Start Menu or its tray icon."
