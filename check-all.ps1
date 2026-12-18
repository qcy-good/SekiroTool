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

$outDocName = U('check-all\u8bf4\u660e.md')
$docHead = U('# check-all.ps1 \u811a\u672c\u8bf4\u660e')
$docNote = U('> \u672c\u6587\u4ef6\u7531 `check-all.ps1 -WriteDoc` \u81ea\u52a8\u751f\u6210\uff0c\u8bf7\u52ff\u624b\u6539\uff1b\u68c0\u67e5\u9879\u589e\u51cf\u540e\u91cd\u65b0\u8fd0\u884c\u751f\u6210\u547d\u4ee4\u5373\u53ef\u3002')
$docCountFmt = U('\u5171 {0} \u9879\u68c0\u67e5\uff1a')

$checks = @(
    [pscustomobject]@{
        Id = '0.1'
        Group = '0. script encoding'
        DocGroup = U('0. \u811a\u672c\u7f16\u7801')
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
        Id = '0.2'
        Group = '0. script encoding'
        DocGroup = U('0. \u811a\u672c\u7f16\u7801')
        Title = U('\u8ddf\u8e2a .ps1 \u7f16\u7801')
        Desc = U('\u6240\u6709\u88ab git \u8ddf\u8e2a\u7684 .ps1 \u5fc5\u987b\u4e8c\u9009\u4e00\uff1a\u7eaf ASCII\uff08\u53ef\u65e0 BOM\uff09\uff0c\u6216 UTF-8 \u5e26 BOM\uff1b\u9632\u6b62 Windows PowerShell 5.1 \u6309 ANSI \u89e3\u7801\u65e0 BOM \u7684\u975e ASCII \u811a\u672c\u5bfc\u81f4\u4e71\u7801\u6216\u9759\u9ed8\u5931\u6548\u3002')
        Run = {
            param($ctx)
            try { git --version | Out-Null } catch { return @{ Skip = $true; Msg = 'git not available, ps1 encoding scan skipped' } }
            $prevEnc = [Console]::OutputEncoding
            try {
                [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
                $files = @(& git -C $ctx.Root -c core.quotepath=false ls-files -- '*.ps1' 2>$null)
                $gitExit = $LASTEXITCODE
            } finally {
                [Console]::OutputEncoding = $prevEnc
            }
            if ($gitExit -ne 0) { return @{ Skip = $true; Msg = 'git ls-files failed, ps1 encoding scan skipped' } }
            $bad = @()
            foreach ($rel in $files) {
                if ([string]::IsNullOrWhiteSpace($rel)) { continue }
                $path = Join-Path $ctx.Root ($rel -replace '/', '\')
                try { $bytes = [System.IO.File]::ReadAllBytes($path) }
                catch { $bad += ($rel + ' (unreadable)'); continue }
                $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
                if ($hasBom) { continue }
                $nonAscii = $false
                for ($i = 0; $i -lt $bytes.Length; $i++) {
                    if ($bytes[$i] -gt 0x7F) { $nonAscii = $true; break }
                }
                if ($nonAscii) { $bad += ($rel + ' (non-ASCII without UTF-8 BOM)') }
            }
            if ($bad.Count -eq 0) {
                return @{ Ok = $true; Msg = ("{0} tracked .ps1 file(s) are pure ASCII or UTF-8 with BOM" -f @($files).Count) }
            }
            return @{ Ok = $false; Msg = ('ps1 files must be pure ASCII or UTF-8 with BOM: ' + ($bad -join '; ')) }
        }
    },
    [pscustomobject]@{
        Id = '1.1'
        Group = '1. container structure'
        DocGroup = U('1. \u5bb9\u5668\u7ed3\u6784')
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
