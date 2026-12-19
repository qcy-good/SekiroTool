#requires -Version 5.1
<#
land.ps1 - finish one update in one command (local only, never pushes).

What it does:
  1. validate arguments and unit (single-line, no pipe in Summary, no drive-letter absolute paths);
  2. for -Release: write unit CHANGELOG top section and update plugins.lock.json
     (coop must already have MOD_VERSION bumped, and the tag must not exist);
  3. stage all non-ignored changes (new files included) and fail if nothing to commit;
  4. run check-all.ps1 on the staged worktree (on failure restore release file edits,
     unstage and stop);
  5. commit locally with Why / Verified;
  6. run make-recent.ps1, amend the generated recent block and change index
     (of the landed unit, or of container for -Unit docs) into that commit,
     and verify with make-recent.ps1 -Check;
  7. for -Release: create a local annotated tag (coop: v<version>;
     others: <unit>/v<version>).

Unit values: a releaseable unit id from plugins.lock.json, or "docs" for
container/documentation-only changes. It does not compile, deploy, or push.

Usage:
  pwsh -NoProfile -File .\land.ps1 -Unit hpnumbers -Type fix -Summary "..." -Why "..." -Verified "..."
  pwsh -NoProfile -File .\land.ps1 -Unit hpnumbers -Type feat -Summary "..." -Why "..." -Verified "..." -Release -Version 0.2.0
  pwsh -NoProfile -File .\land.ps1 -Unit docs -Type docs -Summary "..." -Why "..." -Verified "..."
  ... -DryRun
#>

param(
    [Parameter(Mandatory = $true)][string]$Unit,
    [ValidateSet('feat', 'fix', 'docs', 'chore', 'refactor', 'test', 'perf')]
    [string]$Type = 'feat',
    [Parameter(Mandatory = $true)][string]$Summary,
    [Parameter(Mandatory = $true)][string]$Why,
    [Parameter(Mandatory = $true)][string]$Verified,
    [string]$Version = '',
    [switch]$Release,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Read-Text([string]$path) { return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) }
function Write-Text([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, $utf8NoBom) }

function Assert-CheckAllEncoding {
    # check-all.ps1 含中文，必须 UTF-8 带 BOM。BOM 一旦被抹掉，5.1 会把中文按 GBK 读成
    # 乱码并直接语法报错（Unexpected token），那时脚本内部的检查根本跑不到——所以这道
    # 守卫只能在文件外，不能靠 check-all.ps1 自己。
    $p = Join-Path $root 'check-all.ps1'
    if (-not (Test-Path -LiteralPath $p)) { return }
    $bytes = [IO.File]::ReadAllBytes($p)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { return }
    $firstAt = -1
    for ($i = 0; $i -lt $bytes.Length; $i++) { if ($bytes[$i] -gt 0x7F) { $firstAt = $i; break } }
    if ($firstAt -lt 0) { return }   # 无 BOM 但纯 ASCII：合法状态
    throw (("check-all.ps1 has non-ASCII bytes (first at byte {0}) but no UTF-8 BOM. " -f $firstAt) +
           'Re-save it as UTF-8 with BOM, otherwise PowerShell 5.1 reads the Chinese as GBK and the self-check dies with a parse error.')
}

function Invoke-Gate([string]$phase) {
    Assert-CheckAllEncoding
    & (Join-Path $root 'check-all.ps1') *> $null
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        & (Join-Path $root 'check-all.ps1') | Out-Host
        throw ("check-all.ps1 failed " + $phase)
    }
}

function Write-LandDoc($lockObj) {
    # 每次运行顺手刷新本机的 land说明.md（被 .gitignore 的 /* 忽略，不入库）。
    try {
        $lines = @()
        $lines += '# land说明（land.ps1 自动生成，勿手改）'
        $lines += ''
        $lines += ('- 生成时间：' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
        $lines += '- 脚本：`land.ps1`'
        $lines += ''
        $lines += '## 一句话'
        $lines += ''
        $lines += '改完代码或文档、验证通过后，用一条命令收尾：自检 → 本地提交 → 刷新「最近变更」和变更索引；发版时再写 CHANGELOG、改 plugins.lock.json 版本、打本地 tag。**不编译、不部署、不 push**。'
        $lines += ''
        $lines += '## 用法'
        $lines += ''
        $lines += '```powershell'
        $lines += 'pwsh -NoProfile -File .\land.ps1 -Unit <单元> -Type <类型> -Summary "改了什么" -Why "为什么" -Verified "怎么验证的"'
        $lines += '# 发版再加 -Release -Version <版本>；只预览加 -DryRun'
        $lines += '```'
        $lines += ''
        $lines += '| 参数 | 必填 | 说明 |'
        $lines += '| --- | --- | --- |'
        $lines += '| `-Unit` | 是 | 单元 id（见文末表格），或 `docs` 表示只改文档/容器级内容 |'
        $lines += '| `-Type` | 否 | 普通改动类型：`feat` / `fix` / `docs` / `chore` / `refactor` / `test` / `perf`，默认 `feat` |'
        $lines += '| `-Summary` | 是 | 这次改了什么；只能一行，不能含竖线字符，不能含带盘符的绝对路径 |'
        $lines += '| `-Why` | 是 | 为什么改；只能一行，不能含带盘符的绝对路径 |'
        $lines += '| `-Verified` | 是 | 怎么验证的；只能一行，不能含带盘符的绝对路径 |'
        $lines += '| `-Release` | 否 | 发版本，需同时给 `-Version`；只能用于 authored / assets 单元（`docs` 和 vendored 不能发版） |'
        $lines += '| `-Version` | 随 -Release | 版本号，如 `0.2.0` 或 `1.3.7-beta`；`coop` 要求 `crates\coop-dll\src\ui.rs` 里的 `MOD_VERSION` 已等于它 |'
        $lines += '| `-DryRun` | 否 | 只打印会做什么，不改文件、不提交、不打 tag |'
        $lines += ''
        $lines += '## 它按顺序做什么'
        $lines += ''
        $lines += '1. 校验参数和单元（Summary / Why / Verified 必须非空、单行、不能含带盘符的绝对路径，Summary 不能含竖线字符）'
        $lines += '2. 发版时：校验 `MOD_VERSION`（仅 coop）、tag 不能已存在、CHANGELOG 不能已有该版本小节；写 `<单元>/CHANGELOG.md` 顶部小节并更新 `plugins.lock.json` 的 version'
        $lines += '3. `git add -A` 把工作区所有未被忽略的改动（含本轮新建文件）放进暂存区，暂存区为空则报 nothing to commit 中止'
        $lines += '4. 跑 `check-all.ps1` 门禁（暂存后的新文件也会被扫到；失败自动还原第 2 步写的 CHANGELOG / plugins.lock.json、`git reset -q` 取消暂存并中止）'
        $lines += '5. `git commit`（仅本地）'
        $lines += '6. 跑 `make-recent.ps1` 刷新最近变更块和变更索引 → 有变化就 `git commit --amend --no-edit` 折进同一个提交 → 再跑 `make-recent.ps1 -Check` 复查'
        $lines += '7. 发版时 `git tag -a` 打本地注释 tag（coop 用 `v<版本>`，其他用 `<单元>/v<版本>`）'
        $lines += ''
        $lines += '## 提交信息长什么样'
        $lines += ''
        $lines += '- 普通：`<Type>(<范围>): <Summary>`；范围：`-Unit docs` 写成 `container`，其他就是单元 id'
        $lines += '- 发版：`release(<单元>): v<版本> - <Summary>`'
        $lines += '- 正文：空行后一行 `Why: ...`，再一行 `Verified: ...`'
        $lines += ''
        $lines += '## 注意'
        $lines += ''
        $lines += '- 它会把工作区里所有未被 `.gitignore` 忽略的改动一起提交，跑前先 `git status` 确认只有这一轮的改动。'
        $lines += '- 本机约定：land 通过 `工具\wmi-run.ps1` 跑（WMI 隐藏窗口，原因见 `docs\沙箱回收站.md`）；WMI 返回 0 只代表启动成功，要核对日志、`git log -1`、`git status`。'
        $lines += '- 只做本地提交和本地 tag，不会 push；结尾会打印 push 命令，推不推你自己定。'
        $lines += ''
        $lines += '## 当前单元（来自 plugins.lock.json）'
        $lines += ''
        $lines += '| 单元 | 类型 | 版本 | 目录 | 可发版 |'
        $lines += '| --- | --- | --- | --- | --- |'
        foreach ($lu in @($lockObj.units)) {
            $k = [string]$lu.kind
            $rel = if ($k -eq 'authored' -or $k -eq 'assets') { '是' } else { '否' }
            $ver = if ($lu.version) { [string]$lu.version } else { '—' }
            $lines += ('| `' + $lu.id + '` | ' + $k + ' | ' + $ver + ' | `' + $lu.path + '` | ' + $rel + ' |')
        }
        $docPath = Join-Path $root 'land说明.md'
        [IO.File]::WriteAllText($docPath, (($lines -join "`n") + "`n"), $utf8NoBom)
    } catch { }
}

$absRx = [regex]'(?<![A-Za-z0-9+._%-])[A-Za-z]:[\\/]'
foreach ($pair in @(@('Summary', $Summary), @('Why', $Why), @('Verified', $Verified))) {
    $name = $pair[0]
    $val = [string]$pair[1]
    if ($val.Trim() -eq '') { throw "$name must not be empty" }
    if ($val.Contains("`n") -or $val.Contains("`r")) { throw "$name must be a single line" }
    $m = $absRx.Match($val)
    if ($m.Success) {
        $tok = ($val.Substring($m.Index) -split '\s+')[0]
        if ($tok.Length -gt 60) { $tok = $tok.Substring(0, 60) }
        throw "$name must not contain a drive-letter absolute path ('$tok'); use a relative path or placeholder"
    }
}
$Summary = $Summary.Trim()
$Why = $Why.Trim()
$Verified = $Verified.Trim()
if ($Summary.Contains('|')) { throw 'Summary must not contain a pipe character' }

$lockPath = Join-Path $root 'plugins.lock.json'
$lockText = Read-Text $lockPath
$lock = $lockText | ConvertFrom-Json
Write-LandDoc $lock

$u = $null
if ($Unit -ne 'docs') {
    $hits = @($lock.units | Where-Object { $_.id -eq $Unit })
    if ($hits.Count -eq 0) {
        $valid = @('docs') + @($lock.units | Where-Object { $_.kind -eq 'authored' -or $_.kind -eq 'assets' } | ForEach-Object { $_.id })
        throw ("unknown unit '{0}'; expected one of: {1}" -f $Unit, ($valid -join ', '))
    }
    $u = $hits[0]
}
if ($Unit -eq 'docs' -and $Release) {
    throw 'unit docs cannot be released; use a releaseable unit id'
}
if ($Release -and $u.kind -ne 'authored' -and $u.kind -ne 'assets') {
    throw ("unit '{0}' has kind '{1}'; vendored/docs units keep their own changelog" -f $Unit, $u.kind)
}
$scope = if ($Unit -eq 'docs') { 'container' } else { $Unit }

$changelogPath = $null
$changelogText = $null
$changelogRel = ''
$heading = ''
$tag = ''
$newChangelogText = $null
$newLockText = $null

if ($Release) {
    if ($Version -eq '') { throw 'Version is required with -Release' }
    if ($Version -notmatch '^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.]*)?$') {
        throw "invalid version '$Version' (expected e.g. 0.2.0 or 1.3.7-beta)"
    }
    $unitDir = Join-Path $root $u.path
    $changelogPath = Join-Path $unitDir 'CHANGELOG.md'
    if (-not (Test-Path -LiteralPath $changelogPath)) {
        throw "missing changelog: $($u.path)\CHANGELOG.md"
    }
    $changelogText = Read-Text $changelogPath
    $changelogRel = $u.path + '/CHANGELOG.md'

    if ($Unit -eq 'coop') {
        $uiPath = Join-Path $unitDir 'crates\coop-dll\src\ui.rs'
        $uiText = Read-Text $uiPath
        $vm = [regex]::Match($uiText, 'MOD_VERSION:\s*&str\s*=\s*"([^"]+)"')
        if (-not $vm.Success) { throw 'cannot read MOD_VERSION from crates\coop-dll\src\ui.rs' }
        if ($vm.Groups[1].Value -ne $Version) {
            throw ("MOD_VERSION is {0}, passed Version is {1}; bump MOD_VERSION first" -f $vm.Groups[1].Value, $Version)
        }
    }

    $tag = if ($Unit -eq 'coop') { 'v' + $Version } else { $Unit + '/v' + $Version }
    & git -C $root rev-parse --verify --quiet ("refs/tags/" + $tag) *> $null
    if ($LASTEXITCODE -eq 0) { throw "tag already exists: $tag" }

    $sectionPattern = '(?m)^##\s+v' + [regex]::Escape($Version) + '(?=\s|[\(\uFF08]|$)'
    if ($changelogText -match $sectionPattern) {
        throw "CHANGELOG already has a v$Version section: $changelogRel"
    }

    $today = Get-Date -Format 'yyyy-MM-dd'
    $open = [char]0xFF08
    $close = [char]0xFF09
    $heading = "## v$Version$open$today$close"

    $nl = if ($changelogText.Contains("`r`n")) { "`r`n" } else { "`n" }
    $lines = @($changelogText -split "`r?`n")
    $idx = 0
    if ($lines.Count -gt 0 -and $lines[0] -match '^#\s') {
        $idx = 1
        while ($idx -lt $lines.Count -and $lines[$idx].Trim() -eq '') { $idx++ }
    }
    $head = if ($idx -gt 0) { @($lines[0..($idx - 1)]) } else { @() }
    $tail = if ($idx -lt $lines.Count) { @($lines[$idx..($lines.Count - 1)]) } else { @() }
    $newChangelogText = (@($head + @($heading, '', ('- ' + $Summary), '') + $tail) -join $nl)

    $lockNl = if ($lockText.Contains("`r`n")) { "`r`n" } else { "`n" }
    $lockLines = @($lockText -split "`r?`n")
    $inBlock = $false
    $versionUpdated = $false
    for ($i = 0; $i -lt $lockLines.Count; $i++) {
        $line = $lockLines[$i]
        if (-not $inBlock -and $line -match ('^\s*"id"\s*:\s*"' + [regex]::Escape($Unit) + '"\s*,?\s*$')) {
            $inBlock = $true
            continue
        }
        if ($inBlock) {
            if ($line -match '^(\s*"version"\s*:\s*")[^"]*("(?:,)?\s*)$') {
                $lockLines[$i] = $Matches[1] + $Version + $Matches[2]
                $versionUpdated = $true
                break
            }
            if ($line -match '^\s*\}\s*,?\s*$') { break }
        }
    }
    if (-not $versionUpdated) { throw "unit '$Unit' has no version field in plugins.lock.json" }
    $newLockText = ($lockLines -join $lockNl)
}

if ($Release) {
    $subject = "release($Unit): v$Version - $Summary"
} else {
    $subject = "$Type($scope): $Summary"
}
$commitMsg = $subject + "`n`n" + "Why: $Why" + "`n" + "Verified: $Verified"

if ($DryRun) {
    Write-Host ("dry run: unit={0} subject={1}" -f $Unit, $subject)
    if ($Release) {
        Write-Host ("  changelog: {0} -> {1}" -f $changelogRel, $heading)
        Write-Host ("  lock: {0} version -> {1}" -f $Unit, $Version)
        Write-Host ("  tag: {0}" -f $tag)
    }
    Write-Host 'dry run: no files changed, no commit, no tag'
    exit 0
}

if ($Release) {
    Write-Text $changelogPath $newChangelogText
    Write-Text $lockPath $newLockText
}

& git -C $root add -A | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'git add failed' }
$staged = @(& git -C $root diff --cached --name-only 2>$null)
if ($staged.Count -eq 0) {
    if ($Release) {
        Write-Text $changelogPath $changelogText
        Write-Text $lockPath $lockText
        & git -C $root reset -q | Out-Null
    }
    throw 'nothing to commit'
}
try {
    Invoke-Gate 'before commit'
} catch {
    if ($Release) {
        Write-Text $changelogPath $changelogText
        Write-Text $lockPath $lockText
    }
    & git -C $root reset -q | Out-Null
    throw
}

& git -C $root commit -m $commitMsg | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'git commit failed (commit hook or config?)' }

& (Join-Path $root 'make-recent.ps1') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'make-recent.ps1 failed after commit' }
$derived = @('交接文档.md', 'docs/变更索引.md', 'docs/handover')
$derivedDirty = @(& git -C $root status --porcelain -- $derived 2>$null)
if ($derivedDirty.Count -gt 0) {
    & git -C $root add -- $derived | Out-Null
    & git -C $root commit --amend --no-edit | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'failed to fold recent block and change index into the commit' }
}
& (Join-Path $root 'make-recent.ps1') -Check | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'make-recent.ps1 -Check failed after amend' }

if ($Release) {
    & git -C $root tag -a $tag -m $tag
    if ($LASTEXITCODE -ne 0) { throw "git tag failed: $tag (commit exists; tag missing)" }
    Write-Host ("landed {0} v{1}; local commit + tag {2} (not pushed)" -f $Unit, $Version, $tag)
    Write-Host ("push when ready: git -C `"$root`" push origin main --tags")
} else {
    Write-Host ("landed {0} ({1}); local commit only (not pushed)" -f $Unit, $subject)
    Write-Host ("push when ready: git -C `"$root`" push origin main")
}