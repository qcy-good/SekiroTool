param([switch]$WriteDoc)

# SekiroTool self-check (handover doc section 8.5).
# Usage:
#   pwsh -NoProfile -File .\check-all.ps1
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\check-all.ps1
#   pwsh -NoProfile -File .\check-all.ps1 -WriteDoc   # generate script description doc
# Exit code: 0 = all green, 1 = at least one FAIL.
#
# This file is ASCII-only ON PURPOSE (group 0 guards it). Chinese text is
# stored as \uXXXX escapes and decoded at runtime by U(), so Windows
# PowerShell 5.1 cannot misread it as ANSI mojibake.

$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$selfPath = if ($PSCommandPath) { $PSCommandPath } else { $MyInvocation.MyCommand.Path }

function U([string]$s) {
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $s.Length) {
        if ($i + 5 -lt $s.Length -and $s[$i] -eq '\' -and $s[$i + 1] -eq 'u') {
            $hex = $s.Substring($i + 2, 4)
            if ($hex -match '^[0-9A-Fa-f]{4}$') {
                [void]$sb.Append([char][Convert]::ToInt32($hex, 16))
                $i += 6
                continue
            }
        }
        [void]$sb.Append($s[$i])
        $i++
    }
    return $sb.ToString()
}

$docName = U('\u4ea4\u63a5\u6587\u6863.md')
$outDocName = U('check-all\u8bf4\u660e.md')
$docHead = U('# check-all.ps1 \u811a\u672c\u8bf4\u660e')
$docNote = U('> \u672c\u6587\u4ef6\u7531 `check-all.ps1 -WriteDoc` \u81ea\u52a8\u751f\u6210\uff0c\u8bf7\u52ff\u624b\u6539\uff1b\u68c0\u67e5\u9879\u589e\u51cf\u540e\u91cd\u65b0\u8fd0\u884c\u751f\u6210\u547d\u4ee4\u5373\u53ef\u3002')
$docCountFmt = U('\u5171 {0} \u9879\u68c0\u67e5\uff1a')
$docsDirName = 'docs'

$docNameRules = U('\u89c4\u5219.md')
$docNamePits = U('\u5751.md')
$docNameData = U('\u6570\u636e\u6e90.md')
$docNameUi = U('\u754c\u9762.md')
$docNameProd = U('\u4ea7\u7269.md')

$checks = @(
    [pscustomobject]@{
        Id = '0.1'
        Group = '0. self check (ASCII only)'
        DocGroup = U('0. \u811a\u672c\u81ea\u8eab\u53ef\u6267\u884c')
        Title = U('\u811a\u672c\u7eaf ASCII')
        Desc = U('check-all.ps1 \u4e0d\u5f97\u51fa\u73b0\u975e ASCII \u5b57\u8282\uff1b\u6240\u6709\u4e2d\u6587\u6587\u6848\u4e0e\u8def\u5f84\u5b57\u9762\u91cf\u7528 Unicode \u8f6c\u4e49\u6784\u9020\uff0c\u907f\u514d Windows PowerShell 5.1 \u6309 ANSI \u89e3\u7801\u5bfc\u81f4\u68c0\u67e5\u9759\u9ed8\u5931\u6548\u3002')
        Run = {
            param($ctx)
            $bytes = [System.IO.File]::ReadAllBytes($ctx.SelfPath)
            $from = 0
            if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $from = 3 }
            $badAt = -1
            for ($i = $from; $i -lt $bytes.Length; $i++) {
                if ($bytes[$i] -gt 0x7F) { $badAt = $i; break }
            }
            if ($badAt -ge 0) {
                return @{ Ok = $false; Msg = ("check-all.ps1 is not pure ASCII (first non-ASCII at offset {0})" -f $badAt) }
            }
            return @{ Ok = $true; Msg = ("check-all.ps1 is pure ASCII ({0} bytes)" -f $bytes.Length) }
        }
    },
    [pscustomobject]@{
        Id = '1.1'
        Group = '1. version history'
        DocGroup = U('1. \u7248\u672c\u5386\u53f2')
        Title = U('CHANGELOG \u8986\u76d6\u5f53\u524d\u7248\u672c')
        Desc = U('\u8bfb\u53d6 CooP-Sekiro-src\crates\coop-dll\src\ui.rs \u7684 MOD_VERSION\uff0c\u786e\u8ba4 CooP-Sekiro-src\CHANGELOG.md \u542b\u5bf9\u5e94 v<\u7248\u672c> \u6bb5\u843d\u3002')
        Run = {
            param($ctx)
            $changelog = Join-Path $ctx.Root 'CooP-Sekiro-src\CHANGELOG.md'
            if (-not (Test-Path -LiteralPath $changelog)) {
                return @{ Ok = $false; Msg = 'CooP-Sekiro-src\CHANGELOG.md is missing (G level keeps version history there)' }
            }
            $uiPath = Join-Path $ctx.Root 'CooP-Sekiro-src\crates\coop-dll\src\ui.rs'
            $ver = ''
            if (Test-Path -LiteralPath $uiPath) {
                $uiText = Get-Content -LiteralPath $uiPath -Raw
                $vm = [regex]::Match($uiText, 'MOD_VERSION:\s*&str\s*=\s*"([^"]+)"')
                if ($vm.Success) { $ver = $vm.Groups[1].Value }
            }
            if (-not $ver) { return @{ Ok = $false; Msg = 'cannot read MOD_VERSION from CooP-Sekiro-src\crates\coop-dll\src\ui.rs' } }
            $ctx.Version = $ver
            $clText = Get-Content -LiteralPath $changelog -Raw
            if ($clText.Contains('v' + $ver)) {
                return @{ Ok = $true; Msg = ("CHANGELOG has a v{0} section" -f $ver) }
            }
            return @{ Ok = $false; Msg = ("CHANGELOG has no v{0} section (tag and changelog drifted apart)" -f $ver) }
        }
    },
    [pscustomobject]@{
        Id = '2.1'
        Group = '2. container structure'
        DocGroup = U('2. \u5bb9\u5668\u7ed3\u6784')
        Title = U('\u5165\u53e3\u6587\u6863\u884c\u6570')
        Desc = U('\u4ea4\u63a5\u6587\u6863.md \u4e0d\u8d85\u8fc7 150 \u884c\uff1b\u8d85\u957f\u65f6\u628a\u7ec6\u8282\u79fb\u5230 docs\ \u5b50\u6587\u6863\u3002')
        Run = {
            param($ctx)
            $docPath = Join-Path $ctx.Root $ctx.DocName
            if (-not (Test-Path -LiteralPath $docPath)) { return @{ Ok = $false; Msg = 'handover doc is missing' } }
            $entryLines = @(Get-Content -LiteralPath $docPath -Encoding UTF8).Count
            if ($entryLines -le 150) { return @{ Ok = $true; Msg = ("entry doc is {0} lines (limit 150)" -f $entryLines) } }
            return @{ Ok = $false; Msg = ("entry doc is {0} lines, over the 150-line limit - move detail into docs\" -f $entryLines) }
        }
    },
    [pscustomobject]@{
        Id = '2.2'
        Group = '2. container structure'
        DocGroup = U('2. \u5bb9\u5668\u7ed3\u6784')
        Title = U('docs \u4e94\u4ef6\u5957')
        Desc = U('docs\ \u4e0b\u5fc5\u987b\u5b58\u5728\u89c4\u5219.md\u3001\u5751.md\u3001\u6570\u636e\u6e90.md\u3001\u754c\u9762.md\u3001\u4ea7\u7269.md \u4e94\u4e2a\u6587\u4ef6\u3002')
        Run = {
            param($ctx)
            $missing = @()
            foreach ($n in $ctx.DocNames) {
                if (-not (Test-Path -LiteralPath (Join-Path (Join-Path $ctx.Root $ctx.DocsDirName) $n))) { $missing += $n }
            }
            if ($missing.Count -eq 0) { return @{ Ok = $true; Msg = 'docs five-piece set present' } }
            return @{ Ok = $false; Msg = ('docs missing: ' + ($missing -join ', ')) }
        }
    },
    [pscustomobject]@{
        Id = '2.3'
        Group = '2. container structure'
        DocGroup = U('2. \u5bb9\u5668\u7ed3\u6784')
        Title = U('\u9501\u6587\u4ef6\u767b\u8bb0\u4e0e\u7248\u672c')
        Desc = U('plugins.lock.json \u5fc5\u987b\u53ef\u89e3\u6790\uff1b\u6bcf\u4e2a\u767b\u8bb0\u5355\u5143\u7684\u8def\u5f84\u4e0e changelog\uff08\u82e5\u6709\uff09\u5b58\u5728\uff0c\u5e26 version_file \u7684\u5355\u5143\u7248\u672c\u4e0e\u5f53\u524d\u6e90\u7801 MOD_VERSION \u4e00\u81f4\u3002')
        Run = {
            param($ctx)
            $lockPath = Join-Path $ctx.Root 'plugins.lock.json'
            if (-not (Test-Path -LiteralPath $lockPath)) { return @{ Ok = $false; Msg = 'plugins.lock.json is missing' } }
            $lock = $null
            try { $lock = Get-Content -LiteralPath $lockPath -Raw -Encoding UTF8 | ConvertFrom-Json }
            catch { return @{ Ok = $false; Msg = 'plugins.lock.json does not parse' } }
            $drift = @()
            foreach ($u in $lock.units) {
                if (-not (Test-Path -LiteralPath (Join-Path $ctx.Root $u.path))) { $drift += ($u.id + ' path') }
                if ($u.changelog -and -not (Test-Path -LiteralPath (Join-Path $ctx.Root $u.changelog))) { $drift += ($u.id + ' changelog') }
                if ($u.version_file -and $u.version -and $ctx.Version -and ($u.version -ne $ctx.Version)) { $drift += ($u.id + ' version ' + $u.version + ' != ' + $ctx.Version) }
            }
            if ($drift.Count -eq 0) { return @{ Ok = $true; Msg = ("lock file pins {0} unit(s), paths and source versions match" -f @($lock.units).Count) } }
            return @{ Ok = $false; Msg = ('lock file drift: ' + ($drift -join '; ')) }
        }
    },
    [pscustomobject]@{
        Id = '2.4'
        Group = '2. container structure'
        DocGroup = U('2. \u5bb9\u5668\u7ed3\u6784')
        Title = U('\u5355\u5143\u6811\u5df2\u8ddf\u8e2a\u4e14\u65e0\u5d4c\u5957\u4ed3\u5e93')
        Desc = U('plugins.lock.json \u767b\u8bb0\u7684\u6bcf\u4e2a\u5355\u5143\u76ee\u5f55\u4e0d\u5f97\u6709\u5d4c\u5957 .git\uff0c\u4e14\u81f3\u5c11\u6709\u4e00\u4e2a\u6587\u4ef6\u88ab git \u8ddf\u8e2a\u3002')
        Run = {
            param($ctx)
            try { git --version | Out-Null } catch { return @{ Skip = $true; Msg = 'git not available, unit tree check skipped' } }
            $lockPath = Join-Path $ctx.Root 'plugins.lock.json'
            if (-not (Test-Path -LiteralPath $lockPath)) { return @{ Ok = $false; Msg = 'plugins.lock.json is missing' } }
            $lock = $null
            try { $lock = Get-Content -LiteralPath $lockPath -Raw -Encoding UTF8 | ConvertFrom-Json }
            catch { return @{ Ok = $false; Msg = 'plugins.lock.json does not parse' } }
            $unitProblems = @()
            foreach ($u in $lock.units) {
                $unitDir = Join-Path $ctx.Root $u.path
                $nested = @(Get-ChildItem -LiteralPath $unitDir -Directory -Force -Filter '.git' -ErrorAction SilentlyContinue)
                if ($nested.Count -gt 0) { $unitProblems += ($u.id + ' has a nested .git') }
                $tracked = @(git -C $ctx.Root ls-files -- $u.path 2>$null).Count
                if ($tracked -eq 0) { $unitProblems += ($u.id + ' has no tracked file') }
            }
            if ($unitProblems.Count -eq 0) { return @{ Ok = $true; Msg = 'unit trees are tracked, no nested repository' } }
            return @{ Ok = $false; Msg = ('unit problems: ' + ($unitProblems -join '; ')) }
        }
    },
    [pscustomobject]@{
        Id = '2.5'
        Group = '2. container structure'
        DocGroup = U('2. \u5bb9\u5668\u7ed3\u6784')
        Title = U('\u8ddf\u8e2a\u6587\u4ef6\u65e0\u4e2a\u4eba\u6807\u8bc6')
        Desc = U('git \u8ddf\u8e2a\u6587\u4ef6\u4e2d\u4e0d\u5f97\u51fa\u73b0\u4f5c\u8005 SteamID \u6216\u672c\u673a\u7528\u6237\u8def\u5f84\u7b49\u4e2a\u4eba\u6807\u8bc6\u3002')
        Run = {
            param($ctx)
            try { git --version | Out-Null } catch { return @{ Skip = $true; Msg = 'git not available, identifier scan skipped' } }
            $steamId = '76561198989' + '302711'
            $userPath = 'C:\Users\' + [char]0x59 + 'ang'
            $leaks = @()
            if (@(git -C $ctx.Root grep -l -I -F $steamId 2>$null).Count -gt 0) { $leaks += 'steam id' }
            if (@(git -C $ctx.Root grep -l -I -F $userPath 2>$null).Count -gt 0) { $leaks += 'local user path' }
            if ($leaks.Count -eq 0) { return @{ Ok = $true; Msg = 'no personal identifiers in tracked files' } }
            return @{ Ok = $false; Msg = ('personal identifiers in tracked files: ' + ($leaks -join ', ')) }
        }
    }
)

if ($WriteDoc) {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine($docHead)
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine($docNote)
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine(($docCountFmt -f $checks.Count))
    [void]$sb.AppendLine('')
    $lastGroup = ''
    $n = 0
    foreach ($c in $checks) {
        if ($c.DocGroup -ne $lastGroup) {
            if ($lastGroup -ne '') { [void]$sb.AppendLine('') }
            [void]$sb.AppendLine('### ' + $c.DocGroup)
            $lastGroup = $c.DocGroup
        }
        $n++
        [void]$sb.AppendLine(('{0}. **{1}**: {2}' -f $n, $c.Title, $c.Desc))
    }
    $outPath = Join-Path $root $outDocName
    [System.IO.File]::WriteAllText($outPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ('wrote ' + $outDocName + ' (' + $checks.Count + ' check(s))')
    exit 0
}

function Ok($m)   { $script:pass++; Write-Host ("  [OK]   " + $m) }
function Bad($m)  { $script:fail++; Write-Host ("  [FAIL] " + $m) -ForegroundColor Red }
function Info($m) { Write-Host ("  --     " + $m) -ForegroundColor DarkGray }
function Head($m) { Write-Host ""; Write-Host $m -ForegroundColor Cyan }

$script:fail = 0
$script:pass = 0
$ctx = @{
    Root = $root
    SelfPath = $selfPath
    DocName = $docName
    DocsDirName = $docsDirName
    DocNames = @($docNameRules, $docNamePits, $docNameData, $docNameUi, $docNameProd)
    Version = ''
}
$lastGroup = ''
foreach ($c in $checks) {
    if ($c.Group -ne $lastGroup) { Head $c.Group; $lastGroup = $c.Group }
    $r = & $c.Run $ctx
    if ($r.Skip) { Info ($c.Id + ' ' + $r.Msg) }
    elseif ($r.Ok) { Ok ($c.Id + ' ' + $r.Msg) }
    else { Bad ($c.Id + ' ' + $r.Msg) }
}

Write-Host ""
if ($script:fail -eq 0) {
    Write-Host ("ALL GREEN: {0} passed, 0 failed" -f $script:pass) -ForegroundColor Green
    exit 0
} else {
    Write-Host ("FAILED: {0} passed, {1} failed" -f $script:pass, $script:fail) -ForegroundColor Red
    exit 1
}
