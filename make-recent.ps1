param(
    [switch]$Check,
    [switch]$DryRun
)

# Generate the per-unit change digest from git history.
#
# Derived artifacts, one source (git log):
#   1. the "recent changes" block inside 交接文档.md (container scope, last N);
#   2. the "recent changes" block inside docs\handover\<unit>\单元交接文档.md
#      (that unit's commits, last N);
#   3. docs\变更索引.md (container scope full list);
#   4. docs\handover\<unit>\单元变更索引.md (that unit's full list).
#
# A commit belongs to a unit when the scope in its subject is the unit id
# (land.ps1 writes release(<id>): / <type>(<id>):).  Everything else
# (container, historical unscoped commits, merges) goes to the container.
# Timestamps use the AUTHOR date so an amend by land.ps1 does not change them.
# Usage:
#   pwsh -NoProfile -File .\make-recent.ps1
#   pwsh -NoProfile -File .\make-recent.ps1 -Check
#   pwsh -NoProfile -File .\make-recent.ps1 -DryRun

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$begin = '<!-- recent:begin -->'
$end = '<!-- recent:end -->'
$indexBegin = '<!-- index:begin -->'
$indexEnd = '<!-- index:end -->'
$blockLimit = 10
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Read-Text([string]$path) { return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) }
function Get-Nl([string]$text) { if ($text.Contains("`r`n")) { return "`r`n" } else { return "`n" } }
function Normalize([string]$s) { return $s.Replace("`r`n", "`n") }

$lock = (Read-Text (Join-Path $root 'plugins.lock.json')) | ConvertFrom-Json
$units = @()
$unitIds = @{}
foreach ($u in @($lock.units)) {
    $id = [string]$u.id
    $units += [pscustomobject]@{ Id = $id; Path = [string]$u.path }
    $unitIds[$id] = $true
}
# Retired units (removed from plugins.lock.json): skip their old commits so they do not
# fall through into the container digest/index. Keep in sync with unit removals.
$retiredScopes = @('launcher', 'savemanager')

function Write-RecentDoc {
    # 每次运行顺手刷新本机的 make-recent说明.md（被 .gitignore 的 /* 忽略，不入库）。
    try {
        $lines = @()
        $lines += '# make-recent说明（make-recent.ps1 自动生成，勿手改）'
        $lines += ''
        $lines += ('- 生成时间：' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
        $lines += '- 脚本：`make-recent.ps1`'
        $lines += ''
        $lines += '## 一句话'
        $lines += ''
        $lines += '从 `git log` 重新生成「最近变更」块和变更索引，让交接文档 / 单元交接文档里的记录始终跟提交历史一致。平时由 `land.ps1` 自动调用，一般不用手跑。'
        $lines += ''
        $lines += '## 会刷新的 4 类文件'
        $lines += ''
        $lines += '| 产物 | 位置 | 内容 | 写法 |'
        $lines += '| --- | --- | --- | --- |'
        $lines += '| 最近变更块 | `交接文档.md` 的 `<!-- recent:begin -->`…`<!-- recent:end -->` | 容器级提交，最近 10 条 | 只替换标记之间的内容 |'
        $lines += '| 最近变更块 | `docs\handover\<单元>\单元交接文档.md` 的同款标记 | 该单元提交，最近 10 条 | 只替换标记之间的内容 |'
        $lines += '| 变更索引 | `docs\变更索引.md` 的 `<!-- index:begin -->`…`<!-- index:end -->` | 容器级提交全量 | 重写整个文件（自动生成，勿手改） |'
        $lines += '| 变更索引 | `docs\handover\<单元>\单元变更索引.md` | 该单元提交全量 | 重写整个文件（自动生成，勿手改） |'
        $lines += ''
        $lines += '## 归属规则'
        $lines += ''
        $lines += '- 提交标题是 `release(<单元>): v… - …` 或 `<类型>(<单元>): …` → 归该单元；'
        $lines += '- 其余（`container`、旧的无 scope 提交、merge 等）→ 归容器；'
        $lines += ('- 已退役单元的旧提交（' + (($retiredScopes | ForEach-Object { '`' + $_ + '`' }) -join '、') + '）直接跳过，不落进容器；')
        $lines += '- 时间取作者时间（北京时间 `yyyy-MM-dd HH:mm:ss`），按时间倒序；最近变更块只保留前 10 条；'
        $lines += '- 比较新旧内容时忽略 CRLF / LF 差异。'
        $lines += ''
        $lines += '## 用法'
        $lines += ''
        $lines += '```powershell'
        $lines += 'pwsh -NoProfile -File .\make-recent.ps1          # 生成 / 刷新上面 4 类文件'
        $lines += 'pwsh -NoProfile -File .\make-recent.ps1 -Check   # 只检查是否过期：过期打印 stale: ... 并退出 1'
        $lines += 'pwsh -NoProfile -File .\make-recent.ps1 -DryRun  # 只列出每个目标多少条、stale 还是 up to date'
        $lines += '```'
        $lines += ''
        $lines += '## 当前配置（来自 plugins.lock.json 和脚本）'
        $lines += ''
        $lines += ('- 已登记单元（各自有一份单元交接文档最近变更块 + 变更索引）：' + (($units | ForEach-Object { '`' + $_.Id + '`' }) -join '、'))
        $lines += ('- 退役跳过：' + (($retiredScopes | ForEach-Object { '`' + $_ + '`' }) -join '、'))
        $lines += ('- 最近变更块条数上限：' + $blockLimit)
        $docPath = Join-Path $root 'make-recent说明.md'
        [IO.File]::WriteAllText($docPath, (($lines -join "`n") + "`n"), $utf8NoBom)
    } catch { }
}
Write-RecentDoc

$prevEnc = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $log = @(& git -C $root log --date=format:'%Y-%m-%d %H:%M:%S' --format='%ad%x09%s' 2>$null)
} finally {
    [Console]::OutputEncoding = $prevEnc
}

$containerEntries = New-Object System.Collections.ArrayList
$unitEntries = @{}
foreach ($u in $units) { $unitEntries[$u.Id] = New-Object System.Collections.ArrayList }

foreach ($row in $log) {
    if ($row -notmatch "`t") { continue }
    $parts = $row -split "`t", 2
    $ts = $parts[0]
    $subject = $parts[1]
    $scope = 'container'
    $line = ''
    if ($subject -match '^release\(([^)]+)\):\s*(v\S+)\s+-\s+(.+)$') {
        $scope = $matches[1]
        $line = '- {0} | {1} {2} | {3}' -f $ts, $scope, $matches[2], $matches[3]
    } elseif ($subject -match '^docs\(release\):\s*(\S+)\s+(v\S+)\s+-\s+(.+)$') {
        $scope = $matches[1]
        $line = '- {0} | {1} {2} | {3}' -f $ts, $scope, $matches[2], $matches[3]
    } elseif ($subject -match '^[a-z]+\(([^)]+)\):\s*(.+)$') {
        $scope = $matches[1]
        $line = '- {0} | {1} | {2}' -f $ts, $scope, $matches[2]
    } elseif ($subject -match '^[a-z]+:\s*(.+)$') {
        $line = '- {0} | container | {1}' -f $ts, $matches[1]
    } else {
        $line = '- {0} | container | {1}' -f $ts, $subject
    }
    if ($retiredScopes -contains $scope) {
        continue
    }
    if ($unitIds.ContainsKey($scope)) {
        [void]$unitEntries[$scope].Add($line)
    } else {
        [void]$containerEntries.Add($line)
    }
}

$targets = @()

function Add-BlockTarget([string]$path, [string]$label, $entries) {
    $all = @($entries)
    $recent = if ($all.Count -gt $blockLimit) { @($all[0..($blockLimit - 1)]) } else { $all }
    $script:targets += [pscustomobject]@{
        Path = $path; Label = $label; Kind = 'block'; Total = $all.Count; Entries = $recent
    }
}

function Add-IndexTarget([string]$path, [string]$label, [string[]]$header, $entries) {
    $script:targets += [pscustomobject]@{
        Path = $path; Label = $label; Kind = 'index'; Total = @($entries).Count; Entries = @($entries); Header = $header
    }
}

Add-BlockTarget (Join-Path $root '交接文档.md') '交接文档.md' $containerEntries
Add-IndexTarget (Join-Path $root 'docs\变更索引.md') 'docs\变更索引.md' @(
    '# 容器级变更索引（自动生成，勿手改）',
    '',
    '> 由 `make-recent.ps1` 从 `git log` 生成：只收提交标题 scope 不属于任何单元 id 的容器级提交（`container` 以及旧的无 scope / 其他 scope 提交）。',
    '> 时间取提交的作者时间（北京时间）；按时间倒序，持续累加。各单元自己的索引见 `docs\handover\<单元>\单元变更索引.md`；2026-12-16 前的容器记录已冻结到 `docs\archive\container-changelog.md`。'
) $containerEntries

foreach ($u in $units) {
    $dirRel = 'docs\handover\' + $u.Path
    $dir = Join-Path $root $dirRel
    Add-BlockTarget (Join-Path $dir '单元交接文档.md') ($dirRel + '\单元交接文档.md') $unitEntries[$u.Id]
    Add-IndexTarget (Join-Path $dir '单元变更索引.md') ($dirRel + '\单元变更索引.md') @(
        ('# 单元变更索引 · {0}（自动生成，勿手改）' -f $u.Id),
        '',
        ('> 由 `make-recent.ps1` 从 `git log` 生成：只收提交标题 scope 为本单元 id（`{0}`）的提交；时间取提交的作者时间（北京时间），按时间倒序，持续累加。' -f $u.Id),
        '> 本单元最近 10 条同时显示在同目录 `单元交接文档.md`；跨单元的容器级改动见根目录 `交接文档.md` 与 `docs\变更索引.md`；每版细节见本单元 `CHANGELOG.md`。'
    ) $unitEntries[$u.Id]
}

foreach ($t in $targets) {
    if ($t.Kind -eq 'block') {
        if (-not (Test-Path -LiteralPath $t.Path)) { throw ('recent block file missing: ' + $t.Label) }
        $text = Read-Text $t.Path
        $nl = Get-Nl $text
        $pattern = [regex]::Escape($begin) + '(?s).*?' + [regex]::Escape($end)
        if (-not [regex]::IsMatch($text, $pattern)) {
            throw ('recent block not found in ' + $t.Label + ' (add <!-- recent:begin --> / <!-- recent:end -->)')
        }
        $inner = if (@($t.Entries).Count -gt 0) { @($t.Entries) -join $nl } else { '- （暂无记录）' }
        $block = $begin + $nl + $inner + $nl + $end
        $newText = [regex]::Replace($text, $pattern, { param($m) $block })
        $oldText = $text
    } else {
        if (Test-Path -LiteralPath $t.Path) {
            $oldText = Read-Text $t.Path
            $nl = Get-Nl $oldText
        } else {
            $oldText = ''
            $nl = "`n"
        }
        $lines = @()
        $lines += @($t.Header)
        $lines += ''
        $lines += $indexBegin
        if (@($t.Entries).Count -gt 0) { $lines += @($t.Entries) } else { $lines += '- （暂无记录）' }
        $lines += $indexEnd
        $newText = (($lines -join $nl) + $nl)
    }
    $t | Add-Member -NotePropertyName NewText -NotePropertyValue $newText
    $t | Add-Member -NotePropertyName Changed -NotePropertyValue ((Normalize $oldText) -ne (Normalize $newText))
}

if ($DryRun) {
    foreach ($t in $targets) {
        $state = if ($t.Changed) { 'stale' } else { 'up to date' }
        Write-Output ('{0} | {1} entries | {2}' -f $t.Label, $t.Total, $state)
    }
    exit 0
}
if ($Check) {
    $stale = @($targets | Where-Object { $_.Changed } | ForEach-Object { $_.Label })
    if ($stale.Count -gt 0) {
        Write-Output ('stale: ' + ($stale -join ', ') + '; run make-recent.ps1')
        exit 1
    }
    Write-Output 'recent digest and change index are current'
    exit 0
}

$updated = @()
foreach ($t in $targets) {
    if ($t.Changed) {
        $parent = Split-Path -Parent $t.Path
        if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
        [IO.File]::WriteAllText($t.Path, $t.NewText, $utf8NoBom)
        $updated += $t.Label
    }
}
if ($updated.Count -gt 0) {
    Write-Output ('recent digest updated (container {0} entries; {1} units; updated: {2})' -f $containerEntries.Count, $units.Count, ($updated -join ', '))
} else {
    Write-Output 'recent digest unchanged'
}
exit 0