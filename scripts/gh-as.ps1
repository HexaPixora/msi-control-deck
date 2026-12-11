# Runs one git or gh command as the umairbreet GitHub account without
# switching the active gh account. Usage:
#   scripts\gh-as.ps1 git push -u origin my-branch
#   scripts\gh-as.ps1 gh pr create --base develop --fill
param([Parameter(Mandatory = $true, Position = 0)][string]$Tool,
      [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest)

$env:GH_TOKEN = gh auth token --user umairbreet
try {
    if ($Tool -eq 'git') {
        & git -c credential.helper= -c 'credential.helper=!gh auth git-credential' @Rest
    } elseif ($Tool -eq 'gh') {
        & gh @Rest
    } else {
        throw "Only git or gh are supported, got '$Tool'."
    }
    exit $LASTEXITCODE
} finally {
    Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue
}
