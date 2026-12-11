# Builds everything and starts the agent and the tray app for development.
# Run from an elevated PowerShell if you want temperatures and fan speed;
# without elevation the agent still serves apps, services and memory.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:TEMP = Join-Path $root '.cache\tmp'; $env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:TEMP | Out-Null

Push-Location (Join-Path $root 'ui')
try { pnpm install; pnpm build } finally { Pop-Location }

dotnet build (Join-Path $root 'ControlDeck.sln') --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Get-Process ControlDeck.Agent, ControlDeck.App -ErrorAction SilentlyContinue | Stop-Process -Force
$bin = 'bin\Debug\net10.0-windows'
Start-Process (Join-Path $root "src\ControlDeck.Agent\$bin\ControlDeck.Agent.exe") -WindowStyle Hidden
Start-Process (Join-Path $root "src\ControlDeck.App\$bin\ControlDeck.App.exe")
Write-Host 'Control Deck is running. Click the tray icon to open the window; Exit is in its right-click menu.'
