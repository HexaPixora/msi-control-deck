# Read-only watch: logs a line whenever the firmware mode, the Windows power mode or MSI
# Center's own mode record changes. Reads come from the running Control Deck agent.
#   audit\Watch-Mode.ps1 -Minutes 8
param([int]$Minutes = 8)

$root = Split-Path $PSScriptRoot -Parent
$probe = Join-Path $root 'src\ControlDeck.Probe\bin\Release\net10.0-windows\ControlDeck.Probe.exe'
$log = Join-Path $PSScriptRoot 'mode-watch.txt'
$names = @{ 'ded574b5-45a0-4f42-8737-46345c09c238' = 'BestPerformance'; '00000000-0000-0000-0000-000000000000' = 'Balanced'; '961cc777-2547-4f9d-8174-7d86181b8a7a' = 'BestEfficiency' }
"=== watch started $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Add-Content $log -Encoding utf8
$last = ''
$end = (Get-Date).AddMinutes($Minutes)
while ((Get-Date) -lt $end) {
    try {
        $f = ((& $probe agent status) -join "`n" | ConvertFrom-Json).firmware.state
        $p = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes'
        $m = Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\MSI\MSI Center\Component\Base Module\User Scenario'
        $state = 'D2={0:X2} EB={1:X2} D4={2:X2} 98={3:X2} | windows AC={4} | msi Mode={5} ModeCH={6}' -f `
            $f.shiftModeRaw, $f.superBatteryRaw, $f.fanModeRaw, $f.coolerBoostRaw, $names["$($p.ActiveOverlayAcPowerScheme)"], $m.Mode, $m.ModeCH
        if ($state -ne $last) {
            "$(Get-Date -Format 'HH:mm:ss')  $state  | fan $($f.fanRpm) RPM, CPU $($f.cpuTemperatureC) C" | Add-Content $log -Encoding utf8
            $last = $state
        }
    } catch { }
    Start-Sleep -Seconds 5
}
"=== watch ended $(Get-Date -Format 'HH:mm:ss')" | Add-Content $log -Encoding utf8
