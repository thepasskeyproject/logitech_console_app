# Copy the allowlisted scripts and manifest to %USERPROFILE%\ConsoleActions\actions, which is the
# only folder the plugin will run anything from.
# Refuses to deploy if any script doesn't match the hash pinned in manifest.json, and removes
# scripts in the runtime folder that the manifest no longer lists (so they can't linger).
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$dst = Join-Path $env:USERPROFILE 'ConsoleActions\actions'
$manifest = Get-Content (Join-Path $src 'manifest.json') -Raw | ConvertFrom-Json

New-Item -ItemType Directory -Force $dst | Out-Null
$listed = @()
foreach ($a in $manifest.actions) {
    if ($a.script -notmatch '^[A-Za-z0-9_-]{1,60}\.(ps1|sh)$') { throw "Bad script name: $($a.script)" }
    $file = Join-Path $src $a.script
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $a.sha256) { throw "$($a.id): $($a.script) does not match its pinned sha256. Run tools\pin-hashes.ps1 and review the diff." }
    $listed += $a.script
}

$listed = $listed | Select-Object -Unique
foreach ($s in $listed) { Copy-Item (Join-Path $src $s) $dst -Force }
Copy-Item (Join-Path $src 'manifest.json') $dst -Force

Get-ChildItem $dst -File | Where-Object { $_.Name -ne 'manifest.json' -and $listed -notcontains $_.Name } | ForEach-Object {
    Write-Output "removing unlisted $($_.Name)"; Remove-Item $_.FullName
}
Write-Output "deployed $($listed.Count) action(s) to $dst"
