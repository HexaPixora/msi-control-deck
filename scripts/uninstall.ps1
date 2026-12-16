# Removes Control Deck for MSI: service, shortcut, start-with-Windows entry, app entry and files.
# Used by Settings > Apps > Installed apps > Control Deck for MSI > Uninstall.
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    # Started from Settings without elevation: ask for it once and run again.
    Start-Process powershell.exe -Verb RunAs -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`""
    return
}

$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ControlDeck'
$installDir = (Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation
$service = 'ControlDeck.Agent'

if (Get-Service $service -ErrorAction SilentlyContinue) {
    Stop-Service $service -Force -ErrorAction SilentlyContinue
    sc.exe delete $service | Out-Null
}
Get-Process ControlDeck.App, ControlDeck.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2

foreach ($name in 'Control Deck for MSI', 'Control Deck') { Remove-Item (Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$name.lnk") -Force -ErrorAction SilentlyContinue }
Remove-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name 'ControlDeck' -ErrorAction SilentlyContinue
Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue

# Only delete a folder that really is a Control Deck install.
if ($installDir -and (Test-Path (Join-Path $installDir 'ControlDeck.Agent.exe'))) {
    Set-Location $env:TEMP
    # This script lives in that folder, so remove it from a separate process after we exit.
    Start-Process cmd.exe -WindowStyle Hidden -ArgumentList '/c', "timeout /t 2 /nobreak >nul & rmdir /s /q `"$installDir`""
}
Write-Host 'Control Deck for MSI has been removed.'
