param(
    [switch]$Check,
    [switch]$DryRun
)

# Generate the container change digest from git history.
#
# Two derived artifacts, one source (git log):
#   1. the "recent changes" block inside 交接文档.md (last N entries);
#   2. docs\变更索引.md (full list, continuously accumulating).
#
# Timestamps use the AUTHOR date so an amend by land.ps1 does not change them.
# Usage:
#   pwsh -NoProfile -File .\make-recent.ps1
#   pwsh -NoProfile -File .\make-recent.ps1 -Check
#   pwsh -NoProfile -File .\make-recent.ps1 -DryRun

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$doc = Join-Path $root '交接文档.md'
$indexRel = 'docs\变更索引.md'
$indexPath = Join-Path $root $indexRel
$begin = '<!-- recent:begin -->'
$end = '<!-- recent:end -->'
$blockLimit = 10
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$text = [IO.File]::ReadAllText($doc, [Text.Encoding]::UTF8)
$nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }

$prevEnc = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $log = @(& git -C $root log --date=format:'%Y-%m-%d %H:%M:%S' --format='%ad%x09%s' 2>$null)
} finally {
    [Console]::OutputEncoding = $prevEnc
}

$entries = @()
foreach ($row in $log) {
    if ($row -notmatch "`t") { continue }
    $parts = $row -split "`t", 2
    $ts = $parts[0]
    $subject = $parts[1]
    if ($subject -match '^release\(([^)]+)\):\s*(v\S+)\s+-\s+(.+)$') {
        $entries += ('- {0} | {1} {2} | {3}' -f $ts, $matches[1], $matches[2], $matches[3])
    } elseif ($subject -match '^docs\(release\):\s*(\S+)\s+(v\S+)\s+-\s+(.+)$') {
        $entries += ('- {0} | {1} {2} | {3}' -f $ts, $matches[1], $matches[2], $matches[3])
    } elseif ($subject -match '^[a-z]+\(([^)]+)\):\s*(.+)$') {
        $cat = if ($matches[1] -eq 'container') { 'container' } else { $matches[1] }
        $entries += ('- {0} | {1} | {2}' -f $ts, $cat, $matches[2])
    } elseif ($subject -match '^[a-z]+:\s*(.+)$') {
        $entries += ('- {0} | container | {1}' -f $ts, $matches[1])
    } else {
        $entries += ('- {0} | container | {1}' -f $ts, $subject)
    }
}

$blockEntries = if ($entries.Count -gt $blockLimit) { $entries[0..($blockLimit - 1)] } else { $entries }
$block = $begin + $nl + ($blockEntries -join $nl) + $nl + $end

$indexLines = @(
    '# 变更索引（自动生成，勿手改）',
    '',
    '> 由 `make-recent.ps1` 从 `git log` 生成：每次 `land.ps1 -Release` 一条（单元 / 版本 / 摘要），普通改动一条。',
    '> 时间取提交的作者时间（北京时间）；按时间倒序，持续累加。',
    '> 各单元每版说明见各自 `CHANGELOG.md`；2026-12-16 前的容器记录已冻结到 `docs\archive\container-changelog.md`。',
    '',
    '<!-- index:begin -->'
) + $entries + @('<!-- index:end -->')
$indexBody = ($indexLines -join $nl) + $nl

$norm = { param($s) $s.Replace("`r`n", "`n") }
$currentBlockMatch = [regex]::Match($text, [regex]::Escape($begin) + '(?s).*?' + [regex]::Escape($end))
if (-not $currentBlockMatch.Success) {
    Write-Output 'recent block not found in 交接文档.md'
    throw 'recent block missing'
}
$currentBlock = $currentBlockMatch.Value
$currentIndex = if (Test-Path -LiteralPath $indexPath) { [IO.File]::ReadAllText($indexPath, [Text.Encoding]::UTF8) } else { '' }

if ($DryRun) {
    Write-Output '--- block ---'
    Write-Output $block
    Write-Output '--- index ---'
    Write-Output $indexBody
    exit 0
}
if ($Check) {
    $stale = @()
    if ((& $norm $currentBlock) -ne (& $norm $block)) { $stale += 'entry doc block' }
    if ((& $norm $currentIndex) -ne (& $norm $indexBody)) { $stale += $indexRel }
    if ($stale.Count -gt 0) {
        Write-Output ('stale: ' + ($stale -join ', ') + '; run make-recent.ps1')
        exit 1
    }
    Write-Output 'recent digest and change index are current'
    exit 0
}

$changed = @()
if ((& $norm $currentBlock) -ne (& $norm $block)) {
    $newDoc = [regex]::Replace($text, [regex]::Escape($begin) + '(?s).*?' + [regex]::Escape($end), { param($m) $block })
    [IO.File]::WriteAllText($doc, $newDoc, $utf8NoBom)
    $changed += 'block'
}
if ((& $norm $currentIndex) -ne (& $norm $indexBody)) {
    [IO.File]::WriteAllText($indexPath, $indexBody, $utf8NoBom)
    $changed += 'index'
}
if ($changed.Count -gt 0) {
    Write-Output ("recent digest updated ($($entries.Count) entries; " + ($changed -join ', ') + ')')
} else {
    Write-Output 'recent digest unchanged'
}