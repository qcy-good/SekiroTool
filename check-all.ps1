# SekiroTool self-check (handover doc section 8.5).
# Usage:  pwsh -NoProfile -File .\check-all.ps1
#         powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\check-all.ps1
# Exit code: 0 = all green, 1 = at least one FAIL (each FAIL prints expected vs actual).
#
# This file is ASCII-only ON PURPOSE. Windows PowerShell 5.1 reads a BOM-less
# .ps1 as ANSI, so a Chinese literal does not fail loudly: it turns into
# mojibake, the regex or path it belongs to stops matching, and the check either
# reports a phantom red or silently skips itself. All Chinese literals below are
# built from [char] code points. Group 0 guards this rule so it cannot rot.
#
# Both shells must print the same thing; a difference means this script has an
# environment dependency, not that the shell is broken.
#
# Kept groups (2026-12-16): 0 script ASCII, 1 version history, 2 container structure.

$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$script:fail = 0
$script:pass = 0

function Ok($m)   { $script:pass++; Write-Host ("  [OK]   " + $m) }
function Bad($m)  { $script:fail++; Write-Host ("  [FAIL] " + $m) -ForegroundColor Red }
function Info($m) { Write-Host ("  --     " + $m) -ForegroundColor DarkGray }
function Head($m) { Write-Host ""; Write-Host $m -ForegroundColor Cyan }

# ---------- Chinese literals as code points (never write them literally) ----------
$DOC_NAME = [string]::Join('', [char[]]@(0x4EA4, 0x63A5, 0x6587, 0x6863)) + '.md'  # handover doc

# ---------- 0. this script must stay pure ASCII ----------
Head "0. self check (ASCII only)"
$selfPath = if ($PSCommandPath) { $PSCommandPath } else { $MyInvocation.MyCommand.Path }
$selfBytes = [System.IO.File]::ReadAllBytes($selfPath)
$from = 0
if ($selfBytes.Length -ge 3 -and $selfBytes[0] -eq 0xEF -and $selfBytes[1] -eq 0xBB -and $selfBytes[2] -eq 0xBF) { $from = 3 }
$badAt = @()
for ($i = $from; $i -lt $selfBytes.Length; $i++) { if ($selfBytes[$i] -gt 0x7F) { $badAt += $i } }
if ($badAt.Count -gt 0) {
    Bad ("check-all.ps1 is not pure ASCII: {0} byte(s), first at offset {1} - build Chinese literals with [char] codes" -f $badAt.Count, $badAt[0])
}
else { Ok ("check-all.ps1 is pure ASCII ({0} bytes)" -f $selfBytes.Length) }

$docPath = Join-Path $root $DOC_NAME
if (-not (Test-Path -LiteralPath $docPath)) {
    Write-Host ("handover doc not found: " + $DOC_NAME) -ForegroundColor Red
    exit 1
}
$docLines = Get-Content -LiteralPath $docPath -Encoding UTF8

# ---------- 1. version history source (G level: CHANGELOG + optional S ledger) ----------
Head "1. version history"
$ver = ''
$changelog = Join-Path $root 'CooP-Sekiro-src\CHANGELOG.md'
if (-not (Test-Path -LiteralPath $changelog)) {
    Bad "CooP-Sekiro-src\CHANGELOG.md is missing (G level keeps the version history there)"
} else {
    $uiPath = Join-Path $root 'CooP-Sekiro-src\crates\coop-dll\src\ui.rs'
    if (Test-Path -LiteralPath $uiPath) {
        $uiText = Get-Content -LiteralPath $uiPath -Raw
        $vm = [regex]::Match($uiText, 'MOD_VERSION:\s*&str\s*=\s*"([^"]+)"')
        if ($vm.Success) { $ver = $vm.Groups[1].Value }
    }
    if (-not $ver) { Bad "cannot read MOD_VERSION from CooP-Sekiro-src\crates\coop-dll\src\ui.rs" }
    else {
        $clText = Get-Content -LiteralPath $changelog -Raw
        if ($clText.Contains("v" + $ver)) { Ok ("CHANGELOG has a v{0} section" -f $ver) }
        else { Bad ("CHANGELOG has no v{0} section (tag and changelog drifted apart)" -f $ver) }
    }
}
# A leftover S-level ledger, if the doc still has one, must stay consecutive.
$nums = @()
foreach ($line in $docLines) {
    $m = [regex]::Match($line, '^\s*-\s*(\d{2,3})\s*\|\s*20\d\d-')
    if ($m.Success) { $nums += [int]$m.Groups[1].Value }
}
if ($nums.Count -eq 0) { Info "G level: no S-level ledger in the doc (expected)" }
else {
    $expect = 1
    $broken = $false
    foreach ($n in $nums) {
        if ($n -ne $expect) { Bad ("ledger gap: expected #{0}, found #{1}" -f $expect, $n); $broken = $true }
        $expect = $n + 1
    }
    if (-not $broken) { Ok ("ledger 01-{0} consecutive, {1} entries" -f $nums[-1], $nums.Count) }
}

# ---------- 2. container structure (docs split + lock file) ----------
Head "2. container structure"
$entryLines = @(Get-Content -LiteralPath $docPath -Encoding UTF8).Count
if ($entryLines -le 150) { Ok ("entry doc is {0} lines (limit 150)" -f $entryLines) }
else { Bad ("entry doc is {0} lines, over the 150-line limit - move detail into docs\" -f $entryLines) }

$DOC_RULES = [string]::Join('', [char[]]@(0x89C4, 0x5219)) + '.md'
$DOC_PITS  = [string]::Join('', [char[]]@(0x5751)) + '.md'
$DOC_DATA  = [string]::Join('', [char[]]@(0x6570, 0x636E, 0x6E90)) + '.md'
$DOC_UI    = [string]::Join('', [char[]]@(0x754C, 0x9762)) + '.md'
$DOC_PROD  = [string]::Join('', [char[]]@(0x4EA7, 0x7269)) + '.md'
$docsDir = Join-Path $root 'docs'
$missingDocs = @()
foreach ($n in @($DOC_RULES, $DOC_PITS, $DOC_DATA, $DOC_UI, $DOC_PROD)) {
    if (-not (Test-Path -LiteralPath (Join-Path $docsDir $n))) { $missingDocs += $n }
}
if ($missingDocs.Count -eq 0) { Ok "docs five-piece set present" }
else { Bad ("docs missing: " + ($missingDocs -join ', ')) }

$lockPath = Join-Path $root 'plugins.lock.json'
if (-not (Test-Path -LiteralPath $lockPath)) { Bad "plugins.lock.json is missing" }
else {
    $lock = $null
    try { $lock = Get-Content -LiteralPath $lockPath -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { Bad "plugins.lock.json does not parse" }
    if ($lock) {
        $drift = @()
        foreach ($u in $lock.units) {
            if (-not (Test-Path -LiteralPath (Join-Path $root $u.path))) { $drift += ($u.id + " path") }
            if ($u.version -and $ver -and ($u.version -ne $ver)) { $drift += ($u.id + " version " + $u.version + " != " + $ver) }
        }
        if ($drift.Count -eq 0) { Ok ("lock file pins {0} unit(s), versions match" -f @($lock.units).Count) }
        else { Bad ("lock file drift: " + ($drift -join '; ')) }
        $gitOk = $true
        try { git --version | Out-Null } catch { $gitOk = $false }
        if ($gitOk) {
            # Not "must be clean": a dirty unit is the normal state while you edit.
            # What actually breaks a container is a nested .git (parent repo stops
            # tracking it) or a unit whose files never made it in.
            $unitProblems = @()
            foreach ($u in $lock.units) {
                $unitDir = Join-Path $root $u.path
                $nested = @(Get-ChildItem -LiteralPath $unitDir -Directory -Force -Filter '.git' -ErrorAction SilentlyContinue)
                if ($nested.Count -gt 0) { $unitProblems += ($u.id + " has a nested .git") }
                $tracked = @(git -C $root ls-files -- $u.path 2>$null).Count
                if ($tracked -eq 0) { $unitProblems += ($u.id + " has no tracked file") }
            }
            if ($unitProblems.Count -eq 0) { Ok "unit trees are tracked, no nested repository" }
            else { Bad ("unit problems: " + ($unitProblems -join '; ')) }

            # Public hygiene: no author's SteamID or local user path in tracked files.
            # Built from fragments so this script does not match itself.
            $steamId = '76561198989' + '302711'
            $userPath = 'C:\Users\' + [char]0x59 + 'ang'
            $leaks = @()
            if (@(git -C $root grep -l -I -F $steamId 2>$null).Count -gt 0) { $leaks += 'steam id' }
            if (@(git -C $root grep -l -I -F $userPath 2>$null).Count -gt 0) { $leaks += 'local user path' }
            if ($leaks.Count -eq 0) { Ok "no personal identifiers in tracked files" }
            else { Bad ("personal identifiers in tracked files: " + ($leaks -join ', ')) }
        }
        else { Info "git not available, unit tree checks skipped" }
    }
}

# ---------- summary ----------
Write-Host ""
if ($script:fail -eq 0) {
    Write-Host ("ALL GREEN: {0} passed, 0 failed" -f $script:pass) -ForegroundColor Green
    exit 0
} else {
    Write-Host ("FAILED: {0} passed, {1} failed" -f $script:pass, $script:fail) -ForegroundColor Red
    exit 1
}