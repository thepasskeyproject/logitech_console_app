# Scrub check for Options+ profile exports (.lp5) before they go into the repo (and so to GitHub).
#
#   tools\check-profile.ps1 profiles\inbox\Write.lp5     check one export; if clean, copy it to profiles\
#   tools\check-profile.ps1 -All                         re-check every profiles\*.lp5 (run before committing)
#
# An export can carry macros (typed text), app and file paths, URLs and hostnames. This script fails
# on anything that looks work-specific or personal:
#   - built-in patterns: user folders, email addresses, IPv4 literals other than 127.0.0.1, private keys,
#     password/token/secret/api-key words
#   - terms taken from your local config: the GitLab host and its domain, lab hosts, label prefixes,
#     your Windows user name
#   - any extra terms you list, one per line, in config\scrub.local.txt (gitignored)
# The work-specific terms are read at run time from local files, so they never appear in the repo.
# Exit code 0 = clean, 1 = findings, 2 = usage or read error.
param(
    [String]$Path,
    [Switch]$All
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
$profilesDir = Join-Path $repo 'profiles'
$configDir = Join-Path $env:USERPROFILE 'ConsoleActions\config'

# ---- what to look for -------------------------------------------------------------------------------
$patterns = [ordered]@{
    'user folder'   = '(?i)[A-Z]:\\{1,2}Users\\{1,2}(?!Public\\)[^\\"]+|/home/[a-z_][a-z0-9_-]*|/mnt/[a-z]/Users/[^/"]+'
    'email address' = '(?i)[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}'
    'IPv4 address'  = '\b(?!127\.0\.0\.1\b)(?!0\.0\.0\.0\b)(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}\b'
    'private key'   = '-----BEGIN [A-Z ]*PRIVATE KEY-----'
    'secret word'   = '(?i)\b(password|passwd|api[_-]?key|secret|bearer|token)\b["'']?\s*[:=]'
}

$terms = New-Object System.Collections.Generic.List[String]
function Add-Term([String]$t) { if ($t -and $t.Trim().Length -ge 3) { $terms.Add($t.Trim()) } }

Add-Term $env:USERNAME
$console = Join-Path $configDir 'console.local.json'
if (Test-Path $console) {
    $c = Get-Content $console -Raw | ConvertFrom-Json
    if ($c.gitlabHost) {
        Add-Term $c.gitlabHost
        $parts = $c.gitlabHost.Split('.')
        if ($parts.Count -ge 2) { Add-Term (($parts[-2..-1]) -join '.') }          # company domain
        if ($parts.Count -ge 3) { Add-Term $parts[-2] }                             # company name label
    }
    foreach ($p in @($c.labelStripPrefixes)) { Add-Term ($p -replace '[_-]+$', '') }
}
$lab = Join-Path $configDir 'lab.local.json'
if (Test-Path $lab) { foreach ($t in (Get-Content $lab -Raw | ConvertFrom-Json).targets) { Add-Term $t.id; Add-Term $t.host } }
$extra = Join-Path $configDir 'scrub.local.txt'
if (Test-Path $extra) { Get-Content $extra | Where-Object { $_ -notmatch '^\s*(#|$)' } | ForEach-Object { Add-Term $_ } }
$terms = $terms | Sort-Object -Unique

# ---- scanning ---------------------------------------------------------------------------------------
# Each entry is read both as UTF-8 and as UTF-16LE, so text inside JSON, XML or binary blobs is caught.
function Get-Texts([Byte[]]$bytes) {
    @([Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
}

function Test-Export([String]$file) {
    $findings = New-Object System.Collections.Generic.List[String]
    $bytes = [IO.File]::ReadAllBytes($file)
    $entries = @()
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0x50 -and $bytes[1] -eq 0x4B) {          # "PK": a zip package
        $zip = [IO.Compression.ZipFile]::OpenRead($file)
        try {
            foreach ($e in $zip.Entries) {
                if ($e.FullName -match '(^|/)\.\.(/|$)' -or $e.FullName.StartsWith('/')) { $findings.Add("$($e.FullName): unsafe path in package") }
                $ms = New-Object IO.MemoryStream
                $s = $e.Open(); $s.CopyTo($ms); $s.Dispose()
                $entries += ,@($e.FullName, $ms.ToArray())
            }
        } finally { $zip.Dispose() }
    } else {
        $entries += ,@('(file)', $bytes)
    }

    foreach ($entry in $entries) {
        $name = $entry[0]
        foreach ($text in (Get-Texts $entry[1])) {
            foreach ($k in $patterns.Keys) {
                foreach ($m in [regex]::Matches($text, $patterns[$k]) | Select-Object -First 3) {
                    $findings.Add("${name}: $k  [$($m.Value)]")
                }
            }
            foreach ($t in $terms) {
                if ($text.IndexOf($t, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $findings.Add("${name}: local term  [$t]") }
            }
        }
    }
    return $findings | Sort-Object -Unique
}

if ($All) {
    $files = @(Get-ChildItem $profilesDir -Filter *.lp5 -File)
    if ($files.Count -eq 0) { Write-Output 'no profiles\*.lp5 yet'; exit 0 }
} elseif ($Path) {
    if (-not (Test-Path $Path -PathType Leaf) -or [IO.Path]::GetExtension($Path) -ne '.lp5') { Write-Output 'usage: check-profile.ps1 <file.lp5> | -All'; exit 2 }
    $files = @(Get-Item $Path)
} else {
    Write-Output 'usage: check-profile.ps1 <file.lp5> | -All'; exit 2
}

$bad = 0
foreach ($f in $files) {
    $found = @(Test-Export $f.FullName)
    if ($found.Count -gt 0) {
        $bad++
        Write-Output "FAIL  $($f.Name)  ($($found.Count) finding(s)):"
        $found | ForEach-Object { Write-Output "      $_" }
    } else {
        Write-Output "CLEAN $($f.Name)  (checked against $($terms.Count) local term(s))"
        if (-not $All) {
            $dest = Join-Path $profilesDir $f.Name
            if ($f.FullName -ne $dest) { Copy-Item $f.FullName $dest -Force; Write-Output "      copied to profiles\$($f.Name)" }
        }
    }
}
if ($bad -gt 0) {
    Write-Output ''
    Write-Output 'Not copied. Fix the profile in Options+ (remove or genericize the macro, path or URL), export again, re-run.'
    exit 1
}
exit 0
