# Read-only snapshot of everything a "mode" consists of: the firmware state (from the
# running Control Deck agent, which only reads), the Windows power mode, and MSI Center's
# own record of the selected scenario. Appends to audit\mode-snapshots.txt.
#   audit\Read-Mode.ps1 -Label Balanced
param([Parameter(Mandatory)][string]$Label)

$root = Split-Path $PSScriptRoot -Parent
$probe = Join-Path $root 'src\ControlDeck.Probe\bin\Release\net10.0-windows\ControlDeck.Probe.exe'
$status = (& $probe agent status) -join "`n" | ConvertFrom-Json
$f = $status.firmware.state

$names = @{
    'ded574b5-45a0-4f42-8737-46345c09c238' = 'Best performance'
    '00000000-0000-0000-0000-000000000000' = 'Balanced'
    '961cc777-2547-4f9d-8174-7d86181b8a7a' = 'Best power efficiency'
}
$power = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes'
$ac = "$($power.ActiveOverlayAcPowerScheme)"; $dc = "$($power.ActiveOverlayDcPowerScheme)"
$msi = Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\MSI\MSI Center\Component\Base Module\User Scenario' -ErrorAction SilentlyContinue

$lines = @(
    "=== $Label  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    "firmware: performance=$($f.performanceMode) fanMode=$($f.fanMode) coolerBoost=$($f.coolerBoost) superBattery=$($f.superBattery)"
    "sensors:  CPU $($f.cpuTemperatureC) C, GPU $($f.gpuTemperatureC) C, fan $($f.fanRpm) RPM"
    "windows power mode: AC=$($names[$ac]) ($ac), battery=$($names[$dc]) ($dc)"
    "msi center record: Mode=$($msi.Mode) ModeCH=$($msi.ModeCH) Intelligent=$($msi.Intelligent)"
    ''
)
$lines | Add-Content (Join-Path $PSScriptRoot 'mode-snapshots.txt') -Encoding utf8
$lines
