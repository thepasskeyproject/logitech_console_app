# Developer helper: recompute the sha256 of every script listed in actions/manifest.json.
# Run it after you edit a script, then REVIEW the manifest diff in git before deploying.
# The hash change is the record that a key's behavior changed.
$ErrorActionPreference = 'Stop'
$actions = Join-Path $PSScriptRoot '..\actions' | Resolve-Path
$manifestPath = Join-Path $actions 'manifest.json'
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json

foreach ($a in $manifest.actions) {
    if ($a.script -notmatch '^[A-Za-z0-9_-]{1,60}\.(ps1|sh)$') { throw "Bad script name: $($a.script)" }
    $hash = (Get-FileHash (Join-Path $actions $a.script) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($a.sha256 -ne $hash) { Write-Output "$($a.id): $($a.sha256) -> $hash"; $a.sha256 = $hash }
}

$json = ($manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"   # LF: see .gitattributes
[IO.File]::WriteAllText($manifestPath, $json + "`n", (New-Object Text.UTF8Encoding $false))
Write-Output "manifest.json updated; review with: git diff actions/manifest.json"
