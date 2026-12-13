# Puts the plain-language changes of a version at the top of its GitHub release.
# The app shows that list before an update. The words come from
# src\ControlDeck.Core\Updates\whats-new.json.
#
#   .\scripts\release-notes.ps1 -Tag v1.2.0            changes the release (needs gh and GH_TOKEN)
#   .\scripts\release-notes.ps1 -Tag v1.2.0 -Show      only prints the new text
param(
    [Parameter(Mandatory)][string]$Tag,
    [switch]$Show
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false # gh answers in UTF-8.
$root = Split-Path $PSScriptRoot -Parent
$version = $Tag -replace '^.*?(\d+\.\d+\.\d+).*$', '$1'
$notes = Get-Content (Join-Path $root 'src\ControlDeck.Core\Updates\whats-new.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$entry = $notes.versions | Where-Object { $_.version -eq $version }
if (-not $entry) { throw "whats-new.json has no changes for $version." }

$before = (gh release view $Tag --json body --jq .body) -join "`n"
if ($LASTEXITCODE -ne 0) { throw "The release $Tag could not be read." }
if ($before -match "(?m)^#+ What's new\s*$") { Write-Host "$Tag already says what is new."; return }

$list = ($entry.changes | ForEach-Object { "- $_" }) -join "`n"
$text = "## What's new`n`n$list`n`n$before"
if ($Show) { return $text }

$file = New-TemporaryFile
try {
    [IO.File]::WriteAllText($file.FullName, $text)
    gh release edit $Tag --notes-file $file.FullName
    if ($LASTEXITCODE -ne 0) { throw "The release $Tag could not be changed." }
} finally {
    Remove-Item $file.FullName
}
