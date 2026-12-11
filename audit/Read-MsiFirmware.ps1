# Read-only snapshot of MSI firmware state through the MSI_ACPI WMI class.
# Calls ONLY "Get_" methods. It cannot change any setting.
# Run from an elevated (Administrator) PowerShell:
#   powershell -ExecutionPolicy Bypass -File D:\Workflow\MSI\audit\Read-MsiFirmware.ps1 -Label Balanced
param([Parameter(Mandatory = $true)][string]$Label)

$ErrorActionPreference = 'Stop'
$outFile = Join-Path $PSScriptRoot 'firmware-read.txt'

# Hard allowlist: method name -> sub-feature bytes that may be requested.
$allowed = [ordered]@{
    'Get_WMI'         = @(0x00)                       # interface version
    'Get_EC'          = @(0x00)                       # controller firmware string
    'Get_Temperature' = @(0x00)                       # CPU / GPU temperature
    'Get_Fan'         = @(0x00)                       # fan tachometer readings
    'Get_AP'          = @(0x01)                       # fan mode
    'Get_Thermal'     = @(0x03)                       # Cooler Boost flag
    'Get_Data'        = @(0xD2, 0xD4, 0x98, 0xEB, 0xD7)  # shift mode, fan mode, cooler boost, super battery, charge limit
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Host 'Not elevated. Open PowerShell as Administrator and run again.' -ForegroundColor Yellow; exit 1 }

$acpi = Get-WmiObject -Namespace root\WMI -Class MSI_ACPI
if (-not $acpi) { Write-Host 'MSI_ACPI instance not found.'; exit 1 }

function Read-Msi([string]$Method, [byte]$Sub) {
    if (-not $Method.StartsWith('Get_')) { throw "Refusing non-read method $Method" }
    $inp = $acpi.GetMethodParameters($Method)
    # Some methods (Get_WMI, Get_EC) declare the package as output only and take no input.
    if ($inp -and ($inp.Properties | Where-Object { $_.Name -eq 'Data' })) {
        $pkg = ([wmiclass]'root\WMI:Package_32').CreateInstance()
        $bytes = New-Object byte[] 32
        $bytes[0] = $Sub
        $pkg.Bytes = $bytes
        $inp.Data = $pkg
    } else {
        $inp = $null
    }
    $res = $acpi.InvokeMethod($Method, $inp, $null)
    return , ([byte[]]$res.Data.Bytes)
}

$lines = @()
$lines += "===== $Label  |  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ====="
foreach ($method in $allowed.Keys) {
    foreach ($sub in $allowed[$method]) {
        try {
            $b = Read-Msi $method ([byte]$sub)
            $hex = ($b | ForEach-Object { $_.ToString('X2') }) -join ' '
            $line = '{0,-16} sub=0x{1:X2} : {2}' -f $method, $sub, $hex
            if ($method -eq 'Get_EC') {
                $txt = -join ($b[1..31] | Where-Object { $_ -ge 32 -and $_ -lt 127 } | ForEach-Object { [char]$_ })
                $line += "   text='$txt'"
            }
        } catch {
            $line = '{0,-16} sub=0x{1:X2} : FAILED {2}' -f $method, $sub, $_.Exception.Message
        }
        $lines += $line
        Start-Sleep -Milliseconds 600   # stay well under the controller's safe polling rate
    }
}
$lines += ''
$lines | Add-Content -Path $outFile -Encoding utf8
$lines | ForEach-Object { Write-Host $_ }
Write-Host "Saved to $outFile" -ForegroundColor Green
