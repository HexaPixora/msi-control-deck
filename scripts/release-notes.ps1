# Prints the text of the GitHub release for the version in Directory.Build.props.
# The words come from src\ControlDeck.Core\Updates\whats-new.json. Older versions of
# the app show the list under "What's new" before they update, so keep that heading.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$versions = @((Get-Content (Join-Path $root 'src\ControlDeck.Core\Updates\whats-new.json') -Raw -Encoding UTF8 | ConvertFrom-Json).versions)
$entry = $versions | Where-Object { $_.version -eq $version }
if (-not $entry) { throw "whats-new.json has no changes for $version." }
if (-not $entry.date) { throw "whats-new.json has no date for $version. Run scripts\new-version.ps1 $version." }

$before = $versions[[array]::IndexOf($versions, $entry) + 1].version
"## What's new`n"
$entry.changes | ForEach-Object { "- $_" }
"`n[All code changes](https://github.com/HexaPixora/msi-control-deck/compare/v$before...v$version)"
