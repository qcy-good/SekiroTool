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

$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$script:fail = 0
$script:pass = 0

function Ok($m)   { $script:pass++; Write-Host ("  [OK]   " + $m) }
function Bad($m)  { $script:fail++; Write-Host ("  [FAIL] " + $m) -ForegroundColor Red }
function Info($m) { Write-Host ("  --     " + $m) -ForegroundColor DarkGray }
function Head($m) { Write-Host ""; Write-Host $m -ForegroundColor Cyan }

# ---------- Chinese literals as code points (never write them literally) ----------
$DOC_NAME  = [string]::Join('', [char[]]@(0x4EA4, 0x63A5, 0x6587, 0x6863)) + '.md'          # handover doc
$ME3_DIR   = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x6D, 0x65, 0x33, 0x6574, 0x5408)) # me3 bundle dir
$ME3_FILE  = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x6574, 0x5408)) + '.me3'          # profile name
$SAVE_DIR  = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x5B58, 0x6863, 0x7BA1, 0x7406, 0x5668))
$README    = [string]::Join('', [char[]]@(0x4F7F, 0x7528, 0x8BF4, 0x660E)) + '.txt'
$LAUNCHER  = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x542F, 0x52A8, 0x5668)) + '.exe'
$BAK_DIR   = [string]::Join('', [char[]]@(0x5907, 0x4EFD))                                   # backup dir
$ARCH_DIR  = [string]::Join('', [char[]]@(0x5F52, 0x6863, 0x5F, 0x32, 0x30, 0x32, 0x36, 0x31, 0x32, 0x30, 0x37))
$SPEC_DIR  = [string]::Join('', [char[]]@(0x8DE8, 0x9879, 0x76EE))                           # cross-project dir
$SPEC_NAME = [string]::Join('', [char[]]@(0x5C0F, 0x9879, 0x76EE, 0x89C4, 0x8303)) + '.md'
$FLOW_LABEL = [string]::Join('', [char[]]@(0x6D41, 0x7A0B, 0x7248, 0x672C, 0xFF1A))           # "flow version:"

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
$docRaw = Get-Content -LiteralPath $docPath -Encoding UTF8 -Raw
$docLines = Get-Content -LiteralPath $docPath -Encoding UTF8

# Archive names may live in the entry or in any docs/*.md page (container layout
# moved detail out of the entry on 2026-12-16), so search the whole doc set.
$corpus = $docRaw
$corpusDocs = Join-Path $root 'docs'
if (Test-Path -LiteralPath $corpusDocs) {
    foreach ($cf in @(Get-ChildItem -LiteralPath $corpusDocs -File -Filter '*.md')) {
        $corpus += "`n" + (Get-Content -LiteralPath $cf.FullName -Encoding UTF8 -Raw)
    }
}

# ---------- 1. root directory whitelist (8.3 hard rule) ----------
Head "1. root whitelist"
$allowExt = @('.md', '.ps1', '.zip', '.7z', '.gitignore', '.gitattributes', '.json')
$allowName = @('LICENSE')
$badExt = @('.obj', '.o', '.class', '.pdb', '.ilk', '.exp', '.lib', '.res', '.tlog')
$rootFiles = Get-ChildItem -LiteralPath $root -File
$rogue = @($rootFiles | Where-Object { ($allowExt -notcontains $_.Extension.ToLower()) -and ($allowName -notcontains $_.Name) })
if ($rogue.Count -eq 0) { Ok ("all {0} root file(s) are whitelisted" -f $rootFiles.Count) }
else { $rogue | ForEach-Object { Bad ("non-whitelisted file in root: " + $_.Name) } }

$residue = @(Get-ChildItem -LiteralPath $root -Recurse -File -Depth 0 |
    Where-Object { $badExt -contains $_.Extension.ToLower() })
if ($residue.Count -eq 0) { Ok "no compiler residue in root" }
else { $residue | ForEach-Object { Bad ("compiler residue in root: " + $_.Name) } }

# The deployment tree (me3 dir, save manager) is outside git on purpose, so a fresh
# clone has none of it. Gate on it: release machine runs everything, a clone runs the
# portable groups and reports one skip line instead of a wall of red.
$hasDeploy = Test-Path -LiteralPath (Join-Path $root $ME3_DIR)
if ($hasDeploy) {
Head "2. deliverables (exists + size + SHA256)"
$rowRe = [regex]'^\|\s*`(?<p>[^`]+)`\s*\|(?<c>[^|]*)\|\s*(?<s>[\d,]+)\s*\|\s*`(?<h>[0-9A-Fa-f]{64})`\s*\|'
# Loose probe: a row that LOOKS like a deliverable row but whose hash is not exactly
# 64 hex chars. Without this, a truncated/typo'd hash makes the strict regex above
# skip the row silently and the check still reports ALL GREEN (found 2026-12-10:
# the coop DLL row carried a 63-char hash and went unverified).
$looseRe = [regex]'^\|\s*`(?<p>[^`]+)`\s*\|[^|]*\|\s*(?<s>[\d,]+)\s*\|\s*`(?<h>[0-9A-Fa-f]+)`\s*\|'
$deliv = @()
foreach ($line in $docLines) {
    $m = $rowRe.Match($line)
    if (-not $m.Success) {
        $lm = $looseRe.Match($line)
        if ($lm.Success -and $lm.Groups['h'].Value.Length -ne 64) {
            Bad ("malformed hash in section 2 table: {0}  hash has {1} chars, expected 64" -f $lm.Groups['p'].Value, $lm.Groups['h'].Value.Length)
        }
        continue
    }
    $deliv += [pscustomobject]@{
        Rel  = $m.Groups['p'].Value
        Size = [long]($m.Groups['s'].Value -replace ',', '')
        Hash = $m.Groups['h'].Value.ToUpperInvariant()
    }
}
foreach ($d in $deliv) {
    $full = Join-Path $root $d.Rel
    if (-not (Test-Path -LiteralPath $full)) { Bad ("missing file: " + $d.Rel); continue }
    $gotSize = (Get-Item -LiteralPath $full).Length
    if ($gotSize -ne $d.Size) { Bad ("size mismatch: {0}  table {1:N0} / actual {2:N0}" -f $d.Rel, $d.Size, $gotSize) }
    else { Ok ("size ok: " + $d.Rel) }

    $gotHash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($gotHash -ne $d.Hash) { Bad ("hash mismatch: {0}  table {1} / actual {2}" -f $d.Rel, $d.Hash.Substring(0,16), $gotHash.Substring(0,16)) }
    else { Ok ("hash ok: " + $d.Rel) }
}
if ($deliv.Count -eq 0) { Bad "no deliverable row parsed from section 2 (table format changed?)" }
else { Info ("{0} deliverable row(s) checked" -f $deliv.Count) }

# Side tools: not in the section 2 table, but part of the deliverable set.
$toolDir = Join-Path $root $SAVE_DIR
foreach ($f in @('SaveManager.cs', 'build.ps1', $README)) {
    $p = Join-Path $toolDir $f
    if (Test-Path -LiteralPath $p) { Ok ("save manager file present: " + $f) } else { Bad ("save manager file missing: " + $f) }
}
$exeName = $SAVE_DIR + '.exe'
$exeCandidates = @(
    (Join-Path $root $exeName),
    (Join-Path (Join-Path $root $ME3_DIR) $exeName)
)
$exeHit = $exeCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($exeHit) { Ok ("save manager exe present: " + $exeHit) } else { Bad ("save manager exe missing (root or " + $ME3_DIR + "): " + $exeName) }

# ---------- 3. me3 profile: every registered entry exists ----------
Head "3. me3 profile"
$me3 = Join-Path (Join-Path $root $ME3_DIR) $ME3_FILE
if (-not (Test-Path -LiteralPath $me3)) { Bad ("missing profile: " + $ME3_DIR + "\" + $ME3_FILE) }
else {
    $me3Text = Get-Content -LiteralPath $me3 -Encoding UTF8 -Raw
    $pathMatches = [regex]::Matches($me3Text, "path\s*=\s*'([^']+)'")
    if ($pathMatches.Count -eq 0) { Bad "no path entry parsed from the profile" }
    foreach ($pm in $pathMatches) {
        $rel = $pm.Groups[1].Value
        $full = Join-Path (Join-Path $root $ME3_DIR) $rel
        if (Test-Path -LiteralPath $full) { Ok ("profile entry exists: " + $rel) }
        else { Bad ("profile registers a missing path: " + $rel) }
    }
    $enabledCount = [regex]::Matches($me3Text, 'enabled\s*=\s*(true|false)').Count
    if ($enabledCount -eq $pathMatches.Count) { Ok ("{0} entries all carry an enabled flag" -f $enabledCount) }
    else { Bad ("enabled count ({0}) != path count ({1}) - the launcher may not read every entry" -f $enabledCount, $pathMatches.Count) }
}
}
else {
    Head "2. deliverables (exists + size + SHA256)"
    Info "fresh clone: no deployment tree under the root - groups 2 and 3 skipped"
    Head "3. me3 profile"
    Info "skipped together with group 2 (run this gate on the release machine)"
}

# ---------- 4. version history source (G level: CHANGELOG + optional S ledger) ----------
Head "4. version history"
$changelog = Join-Path $root 'CooP-Sekiro-src\CHANGELOG.md'
if (-not (Test-Path -LiteralPath $changelog)) {
    Bad "CooP-Sekiro-src\CHANGELOG.md is missing (G level keeps the version history there)"
} else {
    $uiPath = Join-Path $root 'CooP-Sekiro-src\crates\coop-dll\src\ui.rs'
    $ver = ''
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

# ---------- 5. every archived item is registered in the ledger ----------
Head "5. archive vs ledger"
$arch = Join-Path (Join-Path $root $BAK_DIR) $ARCH_DIR
if (-not (Test-Path -LiteralPath $arch)) { Info ("no " + $BAK_DIR + "\" + $ARCH_DIR + "\ - skipped") }
else {
    # sort with an ordinal comparer so pwsh 7 and 5.1 print the same order
    $archItems = @(Get-ChildItem -LiteralPath $arch | Sort-Object -Property @{ Expression = { $_.Name }; Ascending = $true } -CaseSensitive)
    foreach ($it in $archItems) {
        if ($corpus.Contains($it.Name)) { Ok ("registered: " + $it.Name) }
        else { Bad ("archived but never written into the ledger: " + $it.Name) }
    }
}

# ---------- 6. section 8 flow version == cross-project spec version ----------
Head "6. flow version"
# The spec lives next to the repo folder (..\SPEC_DIR\SPEC_NAME), never an absolute path.
$spec = Join-Path (Join-Path (Split-Path $root -Parent) $SPEC_DIR) $SPEC_NAME
if (-not (Test-Path -LiteralPath $spec)) { Info ("spec not found (" + $SPEC_NAME + "), skipped") }
else {
    $specText = Get-Content -LiteralPath $spec -Encoding UTF8 -Raw
    $flowRe = $FLOW_LABEL + '\**\s*(20\d\d-\d\d-\d\d)'
    $sm = [regex]::Match($specText, $flowRe)
    $dm = [regex]::Match($docRaw, $flowRe)
    if (-not $sm.Success -or -not $dm.Success) { Info "flow version not recognised, skipped" }
    elseif ($sm.Groups[1].Value -eq $dm.Groups[1].Value) {
        Ok ("section 8 flow version == spec version (" + $dm.Groups[1].Value + ")")
    }
    else {
        Bad ("flow version not back-filled: spec " + $sm.Groups[1].Value + " / doc " + $dm.Groups[1].Value)
    }
}

# ---------- 7. legacy release zip reconciliation (zip retired 2026-12-12) ----------
Head "7. release package (legacy zip, optional)"
Add-Type -AssemblyName System.IO.Compression.FileSystem | Out-Null
$pkg = $deliv | Where-Object { $_.Rel -like '*.zip' } | Select-Object -First 1
if (-not $pkg) { Info "no release package row in section 2, skipped" }
else {
    $zipPath = Join-Path $root $pkg.Rel
    if (-not (Test-Path -LiteralPath $zipPath)) { Bad ("release package missing: " + $pkg.Rel) }
    else {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            $drift = @()
            $missing = @()
            $inner = @($deliv | Where-Object { $_.Rel -like ($ME3_DIR + '\*') })
            $prefixLen = $ME3_DIR.Length + 1
            foreach ($d in $inner) {
                $relInZip = $d.Rel.Substring($prefixLen).Replace('\', '/')
                $e = $zip.Entries | Where-Object { $_.FullName -eq $relInZip } | Select-Object -First 1
                # Not in the package: added in the workspace, not packed yet. Normal
                # intermediate state - packing is manual, release timing is the user's call.
                if (-not $e) { $missing += $relInZip; continue }
                $ms = New-Object System.IO.MemoryStream
                $e.Open().CopyTo($ms)
                $eh = (-join ([System.Security.Cryptography.SHA256]::Create().ComputeHash($ms.ToArray()) | ForEach-Object { $_.ToString('x2') })).ToUpperInvariant()
                $ms.Dispose()
                if ($eh -ne $d.Hash -or $e.Length -ne $d.Size) { $drift += $relInZip }
                else { Ok ("package matches disk: " + $relInZip) }
            }
            # The launcher exe has no row in section 2, so compare it by size only.
            $exeDisk = Join-Path (Join-Path $root $ME3_DIR) $LAUNCHER
            $exeZip = $zip.Entries | Where-Object { $_.Name -eq $LAUNCHER } | Select-Object -First 1
            if (-not $exeZip) { Bad ("package is missing " + $LAUNCHER) }
            elseif (Test-Path -LiteralPath $exeDisk) {
                if ($exeZip.Length -ne (Get-Item -LiteralPath $exeDisk).Length) { $drift += $LAUNCHER }
                else { Ok "launcher in package matches disk" }
            }
            if ($missing.Count -gt 0) { Info ("not in package (workspace is ahead): " + ($missing -join ', ') + "  - run the packaging script before distributing") }
            if ($drift.Count -eq 0) { Ok "release package matches disk (ready to ship)" }
            else { Info ("package is older than disk, normal because packing is manual: " + ($drift -join ', ') + "  - run the packaging script before distributing") }
            $logs = @($zip.Entries | Where-Object { $_.Name -like '*.log' })
            if ($logs.Count -eq 0) { Ok "no runtime log inside the package" }
            else { Bad ("package carries runtime logs: " + (($logs | ForEach-Object { $_.Name }) -join ', ')) }
        }
        finally { $zip.Dispose() }
    }
}

# ---------- 9. version bump ----------
Head "9. version bump"
$verScript = Join-Path $root 'CooP-Sekiro-src\check-version.ps1'
if (-not (Test-Path -LiteralPath $verScript)) {
    Bad "version checker not found: CooP-Sekiro-src\check-version.ps1"
} else {
    $verOut = & $verScript 2>&1
    if (($verOut -join "`n") -match 'version check OK') {
        Ok (($verOut | Where-Object { $_ -match '^MOD_VERSION = ' } | Select-Object -First 1) + " (guides agree)")
    } else {
        Bad "version check failed (CooP-Sekiro-src\check-version.ps1)"
        $verOut | ForEach-Object { Info $_ }
    }
}

# ---------- 10. container structure (docs split + lock file) ----------
Head "10. container structure"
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
