# Generate docs\变更索引.md from git log.
# Derived file: do not edit by hand. Run after commits, or use -Check to verify.
# Usage:
#   pwsh -NoProfile -File .\make-recent.ps1
#   pwsh -NoProfile -File .\make-recent.ps1 -Check

param(
    [switch]$Check,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$outRel = 'docs\变更索引.md'
$outPath = Join-Path $root $outRel
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$nl = "`n"

$prevEnc = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $log = @(& git -C $root log --date=format:'%Y-%m-%d %H:%M:%S' --format='%ad%x09%s' 2>$null)
} finally {
    [Console]::OutputEncoding = $prevEnc
}

$rows = @()
foreach ($row in $log) {
    if ($row -notmatch "`t") { continue }
    $parts = $row -split "`t", 2
    $subject = $parts[1].Replace('|', '\|')
    $rows += ('- {0} | {1}' -f $parts[0], $subject)
}

$lines = @(
    '# 变更索引（自动生成，勿手改）',
    '',
    '> 由 `make-recent.ps1` 从 `git log` 生成；按作者时间倒序，每条提交一行，持续累加。',
    '> 各单元的每版说明见各自 `CHANGELOG.md`；根 `CHANGELOG.md` 只记容器级变更。',
    '',
    '<!-- index:begin -->'
) + $rows + @('<!-- index:end -->')
$content = ($lines -join $nl) + $nl

if ($DryRun) {
    Write-Output $content
    exit 0
}
if ($Check) {
    $cur = if (Test-Path -LiteralPath $outPath) { [IO.File]::ReadAllText($outPath, [Text.Encoding]::UTF8) } else { '' }
    if ($cur.Replace("`r`n", "`n") -ne $content) {
        Write-Output ("stale: " + $outRel + '; run make-recent.ps1')
        exit 1
    }
    Write-Output 'change index is current'
    exit 0
}
[IO.File]::WriteAllText($outPath, $content, $utf8NoBom)
Write-Output ("wrote " + $outRel + " ($($rows.Count) entries)")