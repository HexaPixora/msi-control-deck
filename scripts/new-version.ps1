# Prepares a release: sets the version, dates its changes in whats-new.json and copies
# them to CHANGELOG.md. Write the changes there first. Run it on the branch that goes
# into develop; the merge of develop into main then publishes the version.
#
#   .\scripts\new-version.ps1 1.7.0
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$utf8 = New-Object Text.UTF8Encoding $false
$props = Join-Path $root 'Directory.Build.props'
$notes = Join-Path $root 'src\ControlDeck.Core\Updates\whats-new.json'
$changelog = Join-Path $root 'CHANGELOG.md'
$today = Get-Date -Format 'yyyy-MM-dd'

$propsText = [IO.File]::ReadAllText($props)
$old = [regex]::Match($propsText, '<Version>(.+?)</Version>').Groups[1].Value
if ([version]$Version -le [version]$old) { throw "The version is $old already." }

$notesText = [IO.File]::ReadAllText($notes)
$entry = ($notesText | ConvertFrom-Json).versions | Where-Object { $_.version -eq $Version }
if (-not $entry -or -not $entry.changes) { throw "Write the changes of $Version in whats-new.json first." }
if (-not $entry.date) {
    $notesText = [regex]::Replace($notesText, "(?m)^(\s*)""version"": ""$([regex]::Escape($Version))"",", "`$0`n`$1""date"": ""$today"",")
}

$changelogText = [IO.File]::ReadAllText($changelog)
$newline = if ($changelogText.Contains("`r`n")) { "`r`n" } else { "`n" }
$link = "https://github.com/HexaPixora/msi-control-deck/compare/v$old...v$Version"
$section = @("## [$Version]($link) ($today)", '') + @($entry.changes | ForEach-Object { "* $_" }) + @('', '')
$first = $changelogText.IndexOf('## [')
if ($first -lt 0) { throw 'CHANGELOG.md has no version to write above.' }

[IO.File]::WriteAllText($props, $propsText.Replace("<Version>$old</Version>", "<Version>$Version</Version>"), $utf8)
[IO.File]::WriteAllText($notes, $notesText, $utf8)
[IO.File]::WriteAllText($changelog, $changelogText.Insert($first, ($section -join $newline)), $utf8)
Write-Host "$old -> $Version, dated $today. Check the three files, then commit them."
