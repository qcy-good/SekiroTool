param([switch]$WriteDoc)

# SekiroTool 容器级自检（说明见 交接文档.md 第 8.5 节）。
# 用法：
#   pwsh -NoProfile -File .\check-all.ps1
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\check-all.ps1
#   pwsh -NoProfile -File .\check-all.ps1 -WriteDoc   # 重新生成 check-all说明.md
# 退出码：0 = 全绿；1 = 至少一项红。
#
# 编码：本文件含中文，必须保存成 UTF-8 带 BOM。否则 Windows PowerShell 5.1 会按
# GBK/ANSI 把中文读成乱码；丢了 BOM 的话第 0.1 项会直接判红（它扫的是原始字节，
# 不依赖本文件能否被正确解码）。
#
# 约定：所有 [FAIL] 行的关键信息保持纯 ASCII（文件路径 + 字节偏移）。这样即使本文件
# 被存成无 BOM、中文全变乱码，你仍能一眼看出红在哪个文件、第几个字节。

$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot

$outDocName  = 'check-all说明.md'
$docHead     = '# check-all.ps1 脚本说明'
$docNote     = '> 本文件由 `check-all.ps1 -WriteDoc` 自动生成，请勿手改；检查项增减后重新运行生成命令即可。'
$docCountFmt = '共 {0} 项检查：'

$checks = @(
    [pscustomobject]@{
        Id    = '0.1'
        Group = '0. 脚本编码'
        Title = '跟踪 .ps1 编码'
        Desc  = '所有被 git 跟踪的 .ps1 必须二选一：纯 ASCII（可无 BOM），或 UTF-8 带 BOM。否则 Windows PowerShell 5.1 会按 GBK/ANSI 误读无 BOM 的非 ASCII 脚本，中文变乱码、正则匹配不到、路径拼不出，检查静默失效。'
        Run   = {
            param($ctx)
            try { git --version | Out-Null } catch { return @{ Skip = $true; Msg = 'git 不可用，跳过 .ps1 编码扫描' } }
            $prevEnc = [Console]::OutputEncoding
            try {
                [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
                $files = @(& git -C $ctx.Root -c core.quotepath=false ls-files -- '*.ps1' 2>$null)
                $gitExit = $LASTEXITCODE
            } finally {
                [Console]::OutputEncoding = $prevEnc
            }
            if ($gitExit -ne 0) { return @{ Skip = $true; Msg = 'git ls-files 失败，跳过 .ps1 编码扫描' } }

            $bad = @()
            foreach ($rel in $files) {
                if ([string]::IsNullOrWhiteSpace($rel)) { continue }
                $path = Join-Path $ctx.Root ($rel -replace '/', '\')
                try { $bytes = [System.IO.File]::ReadAllBytes($path) }
                catch { $bad += ($rel + ' (unreadable)'); continue }
                $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
                if ($hasBom) { continue }
                $firstAt = -1
                for ($i = 0; $i -lt $bytes.Length; $i++) {
                    if ($bytes[$i] -gt 0x7F) { $firstAt = $i; break }
                }
                if ($firstAt -ge 0) { $bad += ('{0} (no BOM + non-ASCII, first at byte {1})' -f $rel, $firstAt) }
            }
            if ($bad.Count -eq 0) {
                return @{ Ok = $true; Msg = ('{0} 个被跟踪 .ps1 均为纯 ASCII 或 UTF-8 带 BOM' -f @($files).Count) }
            }
            return @{ Ok = $false; Msg = ('ps1 must be pure ASCII or UTF-8 with BOM: ' + ($bad -join '; ')) }
        }
    },
    [pscustomobject]@{
        Id    = '1.1'
        Group = '1. 容器结构'
        Title = '跟踪文件无个人标识'
        Desc  = 'git 跟踪文件里不得出现作者 SteamID 或本机用户路径等个人标识，避免公开仓库泄露。'
        Run   = {
            param($ctx)
            try { git --version | Out-Null } catch { return @{ Skip = $true; Msg = 'git 不可用，跳过个人标识扫描' } }
            # 这两个串故意拆开拼：本文件自己也在扫描范围内，整串写进来会被自己命中。
            $steamId  = '76561198989' + '302711'
            $userPath = 'C:\Users\' + [char]0x59 + 'ang'
            $leaks = @()
            if (@(git -C $ctx.Root grep -l -I -F $steamId 2>$null).Count -gt 0) { $leaks += 'steam id' }
            if (@(git -C $ctx.Root grep -l -I -F $userPath 2>$null).Count -gt 0) { $leaks += 'local user path' }
            if ($leaks.Count -eq 0) { return @{ Ok = $true; Msg = '跟踪文件里没有 SteamID / 本机路径' } }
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
        if ($c.Group -ne $lastGroup) {
            if ($lastGroup -ne '') { [void]$sb.AppendLine('') }
            [void]$sb.AppendLine('### ' + $c.Group)
            $lastGroup = $c.Group
        }
        $n++
        [void]$sb.AppendLine(('{0}. **{1}**：{2}' -f $n, $c.Title, $c.Desc))
    }
    $outPath = Join-Path $root $outDocName
    [System.IO.File]::WriteAllText($outPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ('已生成 ' + $outDocName + '（' + $checks.Count + ' 项）')
    exit 0
}

# [OK] / [FAIL] / ALL GREEN 这几个标记保持英文：万一本文件丢了 BOM、中文全变乱码，
# 你仍能靠它们判断跑没跑过、红没红。
function Ok($m)   { $script:pass++; Write-Host ("  [OK]   " + $m) }
function Bad($m)  { $script:fail++; Write-Host ("  [FAIL] " + $m) -ForegroundColor Red }
function Info($m) { Write-Host ("  --     " + $m) -ForegroundColor DarkGray }
function Head($m) { Write-Host ""; Write-Host $m -ForegroundColor Cyan }

$script:fail = 0
$script:pass = 0
$ctx = @{ Root = $root }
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