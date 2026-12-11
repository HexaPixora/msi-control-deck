# Builds everything and starts the agent and the tray app for development.
#   scripts\dev.ps1            panel hides when it loses focus (normal behaviour)
#   scripts\dev.ps1 -Pin       panel stays open
# Run from an elevated PowerShell if you want temperatures and fan speed;
# without elevation the agent still serves apps, services and memory.
param([switch]$Pin)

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
$appArgs = @('--show'); if ($Pin) { $appArgs += '--pin' }
Start-Process (Join-Path $root "src\ControlDeck.App\$bin\ControlDeck.App.exe") -ArgumentList $appArgs
Write-Host 'Control Deck is running. Use the tray icon to open the panel; Exit is in its right-click menu.'
