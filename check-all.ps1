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
# 约定：所有 [FAIL] 行的关键信息保持纯 ASCII（文件路径 + 行号 + 字节偏移/路径片段）。
# 这样即使本文件被存成无 BOM、中文全变乱码，你仍能一眼看出红在哪个文件、第几行。
# [FAIL] 下面的缩进行是逐条明细（文件:行 路径片段），人和 AI 可以照着直接改。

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
            if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return @{ Skip = $true; Msg = 'git 不可用，跳过 .ps1 编码扫描' } }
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
                if ($firstAt -ge 0) {
                    $lineNo = 1
                    for ($j = 0; $j -lt $firstAt; $j++) { if ($bytes[$j] -eq 0x0A) { $lineNo++ } }
                    $bad += ('{0} (no BOM + non-ASCII, first at byte {1}, line {2})' -f $rel, $firstAt, $lineNo)
                }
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
        Title = '跟踪文件无绝对路径'
        Desc  = 'git 跟踪文件里不得出现带盘符的绝对路径（盘符 + 冒号 + 反斜杠或正斜杠），对别人毫无意义；改成相对路径或占位符。判红时在 [FAIL] 下面逐行列出全部命中（文件:行 路径片段），方便照着直接改。白名单按前缀放行（不区分大小写）：标准系统路径（C:\Windows\、C:\Program Files\、C:\Program Files (x86)\）、占位符（C:\Users\<user>、C:\Users\<你>、C:\path\to\）、上游快照示例（C:\Users\admin\、C:\game-archive\、D:\ModBase）、单测夹具（C:\Users\xCl、C:\Users\a\、C:\S0000.sl2\、C:\x\、C:\mods\、D:\Games\SteamLibrary、E:\MoreGames）。'
        Run   = {
            param($ctx)
            if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return @{ Skip = $true; Msg = 'git 不可用，跳过绝对路径扫描' } }

            # 白名单前缀：命中路径把 / 归一成 \ 并压掉连续反斜杠后（转义字符串里的 \\），
            # 不区分大小写以这些前缀开头就放行。本文件也在扫描范围内，所以下面每一条
            # 示例本身必须能被白名单放行，否则会自己判红。
            $allow = @(
                'C:\Windows',                     # 标准系统路径（含第三方头文件里的 c:/windows/fonts、WINDIR 兜底）
                'C:\Program Files\',              # 标准系统路径
                'C:\Program Files (x86)\',        # 标准系统路径（vcvars64.bat 候选、Steam 默认目录）
                'C:\Users\<user>',                # 占位符（文档惯例）
                'C:\Users\<你>',                   # 占位符（旧迁移说明）
                'C:\path\to\',                    # 占位符（deploy.ps1 示例）
                'C:\Users\admin\',                # 上游 me3-src 文档示例
                'C:\game-archive\',               # 上游 me3-src FAQ 示例
                'D:\ModBase',                     # 上游 me3-src 单测夹具
                'C:\Users\xCl',                   # 单测夹具 coop-dll savefile.rs（含 xCl\xf8 转义字节串）
                'C:\Users\a\',                    # 单测夹具 coop-dll savefile.rs
                'C:\S0000.sl2\',                  # 单测夹具 coop-dll savefile.rs
                'C:\x\',                          # 单测夹具 coop-audit lib.rs
                'C:\mods\',                       # 单测夹具 coop-dll testsync.rs（转义字符串）
                'D:\Games\SteamLibrary',          # 单测夹具 coop-launcher main.rs
                'E:\MoreGames'                    # 单测夹具 coop-launcher main.rs
            )
            $rx = [regex]'(?<![A-Za-z0-9+._%-])[A-Za-z]:[\\/]'

            $raw = @()
            $gitExit = 0
            $prevEnc = [Console]::OutputEncoding
            try {
                [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
                $raw = @(& git -C $ctx.Root -c core.quotepath=false grep -n -I --no-color -E '[A-Za-z]:[\\/]' 2>$null)
                $gitExit = $LASTEXITCODE
            } finally {
                [Console]::OutputEncoding = $prevEnc
            }
            if ($gitExit -gt 1) { return @{ Skip = $true; Msg = 'git grep 失败，跳过绝对路径扫描' } }

            $hits = @()
            $badFiles = @{}
            foreach ($ln in $raw) {
                if ([string]::IsNullOrEmpty($ln)) { continue }
                $c1 = $ln.IndexOf(':')
                if ($c1 -lt 1) { continue }
                $c2 = $ln.IndexOf(':', $c1 + 1)
                if ($c2 -lt 0) { continue }
                $file = $ln.Substring(0, $c1)
                $lineNo = $ln.Substring($c1 + 1, $c2 - $c1 - 1)
                $txt = $ln.Substring($c2 + 1)
                foreach ($m in $rx.Matches($txt)) {
                    $len = [Math]::Min(64, $txt.Length - $m.Index)
                    $probe = $txt.Substring($m.Index, $len).Replace('/', '\') -replace '\\+', '\'
                    $ok = $false
                    foreach ($a in $allow) {
                        if ($probe.StartsWith($a, [System.StringComparison]::OrdinalIgnoreCase)) { $ok = $true; break }
                    }
                    if ($ok) { continue }
                    $tok = ($txt.Substring($m.Index) -split '[\s`"'']')[0]
                    if ($tok.Length -gt 60) { $tok = $tok.Substring(0, 60) }
                    $hits += ('{0}:{1} {2}' -f $file, $lineNo, $tok)
                    $badFiles[$file] = 1
                }
            }
            if ($hits.Count -eq 0) { return @{ Ok = $true; Msg = '跟踪文件里没有带盘符的绝对路径' } }
            return @{ Ok = $false; Lines = $hits; Msg = ('absolute paths in tracked files: ' + $hits.Count + ' hit(s) in ' + $badFiles.Count + ' file(s)') }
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
    else {
        Bad ($c.Id + ' ' + $r.Msg)
        if ($r.Lines) { foreach ($ln in $r.Lines) { Write-Host ('         ' + $ln) } }
    }
}

Write-Host ""
if ($script:fail -eq 0) {
    Write-Host ("ALL GREEN: {0} passed, 0 failed" -f $script:pass) -ForegroundColor Green
    exit 0
} else {
    Write-Host ("FAILED: {0} passed, {1} failed" -f $script:pass, $script:fail) -ForegroundColor Red
    exit 1
}