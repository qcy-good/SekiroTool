# Deploy built artifacts from this repo to this machine's destinations.
# <repo>/deploy.local.json is a flat map: key = project name, value = target path
# (a folder, or a full file path ending in .dll / .exe). Example:
# {
#   "CooP-Sekiro-src":       "C:\\path\\to\\natives\\coop mod folder",
#   "SekiroHpNumbers":       "C:\\path\\to\\natives\\hp mod folder",
#   "FPSUnlock-src":         "C:\\path\\to\\natives\\fps mod folder",
#   "modorganizer project":  "C:\\path\\to\\me3 bundle",
#   "boss double project":   "C:\\path\\to\\me3 bundle\\packages\\boss double"
# }
# Short aliases are accepted as keys and as -Unit values:
#   coop, hpnumbers, fpsunlock, modorganizer, bossdouble
# Every run also refreshes the human-readable move guide at <repo>\deploy说明.md.
# The guide always lists ALL units: units picked for this run show what this run did
# (已搬运 / 已是最新 rows carry the time; 已是最新 uses the last deploy time from local
# deploy.state.json), the rest are only probed read-only (no copy).
# Usage:
#   pwsh -NoProfile -File .\deploy.ps1                 # all units that have a built output + refresh guide
#   pwsh -NoProfile -File .\deploy.ps1 -Unit coop      # one unit + refresh guide
#   pwsh -NoProfile -File .\deploy.ps1 -DryRun         # print what would be copied + refresh guide
#   pwsh -NoProfile -File .\deploy.ps1 -Guide          # only refresh the move guide, copy nothing
#   pwsh -NoProfile -File .\deploy.ps1 -Unit coop -DeployDir <folder or file>  # one-off target
param(
    [string[]]$Unit = @('all'),
    [string]$DeployDir = '',
    [switch]$Force,
    [switch]$DryRun,
    [switch]$Guide
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# Chinese folder name kept as code points (same value either way; file is UTF-8 with BOM for PS 5.1).
$CN_BOSSDOUBLE = ([string]::Join('', [char[]]@(0x5168))) + 'Boss' + ([string]::Join('', [char[]]@(0x5168, 0x7CBE, 0x82F1, 0x53CC, 0x500D)))

# id -> project (source dir name = default config key), build output, deployed file name
# Dir = $true means Src is a folder synced into the target folder itself.
# Blocker = the process(es) that actually hold THIS unit's target file(s) while running:
# the game loads the native mods; the mod organizer is only locked against updating its
# own exe. A unit is blocked by its own Blocker and by a target file that is really in
# use right now, never by another unit's process (2026-12-19: having SekiroModOrganizer
# open blocked deploying sekiro_coop.dll, which it never touches).
$units = [ordered]@{
    coop        = @{ Project = 'CooP-Sekiro-src';        Src = 'CooP-Sekiro-src\target\release\sekiro_coop.dll';        Name = 'sekiro_coop.dll';        Blocker = @('sekiro') }
    hpnumbers   = @{ Project = 'SekiroHpNumbers';        Src = 'SekiroHpNumbers\build\SekiroHpNumbers.dll';             Name = 'SekiroHpNumbers.dll';    Blocker = @('sekiro') }
    fpsunlock   = @{ Project = 'FPSUnlock-src';          Src = 'FPSUnlock-src\build\d3dcompiler_43.dll';                Name = 'SekiroFPSUnlock.dll';    Blocker = @('sekiro') }
    modorganizer = @{ Project = 'SekiroModOrganizer';   Src = 'SekiroModOrganizer\SekiroModOrganizer.exe';             Name = 'SekiroModOrganizer.exe'; Blocker = @('SekiroModOrganizer') }
    bossdouble  = @{ Project = $CN_BOSSDOUBLE;           Src = $CN_BOSSDOUBLE;                                          Name = $CN_BOSSDOUBLE; Dir = $true; Blocker = @() }
}
$allIds = @($units.Keys)

$wanted = @()
foreach ($arg in $Unit) {
    foreach ($part in ($arg -split ',')) {
        $p = $part.Trim()
        if ($p) { $wanted += $p }
    }
}
$selected = @()
$scopeLabel = 'all'
if ($wanted.Count -eq 0 -or ($wanted -contains 'all')) {
    $selected = $allIds
} else {
    $scopeLabel = ''
    foreach ($w in $wanted) {
        $hit = ''
        if ($units.Contains($w)) {
            $hit = $w
        } else {
            foreach ($id in $allIds) {
                if ($units[$id].Project -eq $w) { $hit = $id; break }
            }
        }
        if (-not $hit) {
            $names = @()
            foreach ($id in $allIds) { $names += ($id + ' / ' + $units[$id].Project) }
            Write-Host ("unknown unit: {0}  (valid: all, {1})" -f $w, ($names -join ', '))
            exit 1
        }
        if ($selected -notcontains $hit) { $selected += $hit }
    }
    $scopeLabel = $selected -join ', '
}
if ($DeployDir -and $selected.Count -ne 1) {
    Write-Host "-DeployDir only works with a single -Unit"
    exit 1
}

$cfg = $null
$cfgPath = Join-Path $root 'deploy.local.json'
if (Test-Path -LiteralPath $cfgPath) {
    try {
        $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        Write-Host ("invalid deploy.local.json: " + $_.Exception.Message)
        exit 2
    }
}

# Last successful deploy time per unit, local only (deploy.state.json, not tracked).
$statePath = Join-Path $root 'deploy.state.json'
$deployState = @{}
if (Test-Path -LiteralPath $statePath) {
    try {
        $stateObj = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($sp in $stateObj.PSObject.Properties) {
            if ($sp.Value) { $deployState[$sp.Name] = [string]$sp.Value }
        }
    } catch {
        Write-Host ("invalid deploy.state.json (ignored): " + $_.Exception.Message)
    }
}
$stateDirty = $false
function LastDeployTag([string]$Id, [string]$Path) {
    if ($deployState.ContainsKey($Id)) { return ('上次搬运 ' + $deployState[$Id]) }
    # No recorded deploy yet: fall back to the target's own modification time.
    if ($Path -and (Test-Path -LiteralPath $Path)) {
        $item = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
        if ($item) {
            if ($item.PSIsContainer) {
                $latest = Get-ChildItem -LiteralPath $Path -Recurse -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
                if ($latest) { return ('上次搬运 ' + $latest.LastWriteTime.ToString($stampFmt)) }
            } else {
                return ('上次搬运 ' + $item.LastWriteTime.ToString($stampFmt))
            }
        }
    }
    return '上次搬运时间未知'
}
function Get-DeployTarget {
    param([string]$Id, $UnitDef, [switch]$NoOverride)
    if ($DeployDir -and -not $NoOverride) { return $DeployDir.Trim().Trim('"') }
    if ($cfg) {
        foreach ($k in @($Id, $UnitDef.Project)) {
            $pp = $cfg.PSObject.Properties[$k]
            if ($pp -and $pp.Value) { return ([string]$pp.Value).Trim().Trim('"') }
        }
    }
    return ''
}

# A unit's own Blocker processes (see $units) currently running.
function Get-BlockerNames {
    param($UnitDef)
    $found = @()
    foreach ($n in @($UnitDef.Blocker)) {
        if ($n -and @(Get-Process -Name $n -ErrorAction SilentlyContinue).Count -gt 0) { $found += $n }
    }
    return $found
}

# Target files that cannot be opened for writing right now (held by the game or any other process).
function Get-LockedTargets {
    param([string[]]$Targets)
    $locked = @()
    foreach ($f in @($Targets)) {
        if (-not $f -or -not (Test-Path -LiteralPath $f -PathType Leaf)) { continue }
        try {
            $fs = [System.IO.File]::Open($f, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
            $fs.Close()
            $fs.Dispose()
        } catch {
            $locked += (Split-Path $f -Leaf)
        }
    }
    return $locked
}

# Why this unit cannot be deployed right now: null = go ahead. Skips with -Force.
function Get-DeployBlock {
    param($UnitDef, [string[]]$Targets)
    $procs = @(Get-BlockerNames $UnitDef)
    $locked = @(Get-LockedTargets $Targets)
    if ($procs.Count -eq 0 -and $locked.Count -eq 0) { return $null }
    $parts = @()
    $statuses = @()
    if ($procs.Count -gt 0) {
        $t = $procs -join ' / '
        $parts += ('close ' + $t + ' first')
        $statuses += ('请先关闭：' + $t)
    }
    if ($locked.Count -gt 0) {
        $t = $locked -join ', '
        $parts += ('target file in use: ' + $t)
        $statuses += ('目标文件被占用：' + $t)
    }
    return [pscustomobject]@{
        Status = ('未搬运（' + ($statuses -join '；') + '）')
        Log = (($parts -join '; ') + ' (or pass -Force)')
    }
}

$guideRows = @()
$deployed = 0; $same = 0; $skipped = 0; $would = 0; $failed = 0
$stampFmt = 'yyyy-MM-dd HH:mm:ss'
try {
# Always walk ALL units so deploy说明.md shows the full picture even for -Unit <id>.
# Units not selected this run are only probed read-only (status / hash compare, no copy).
foreach ($id in $allIds) {
    $inScope = ($selected -contains $id)
    $readonly = $DryRun -or $Guide -or (-not $inScope)
    $u = $units[$id]
    $src = Join-Path $root $u.Src
    $fromText = $u.Src
    if ($u.Dir) { $fromText = $fromText.TrimEnd('\') + '\（整个目录）' }
    $toText = '—'
    $target = Get-DeployTarget $id $u -NoOverride:(-not $inScope)
    $missingKeyText = '—（deploy.local.json 缺少 key：' + $u.Project + '）'

    if (-not (Test-Path -LiteralPath $src)) {
        if ($target) {
            if ($u.Dir) {
                $toText = $target
            } else {
                $leafTmp = Split-Path $target -Leaf
                if ($leafTmp -match '\.(dll|exe)$') { $toText = $target }
                else { $toText = Join-Path $target $u.Name }
            }
        } else {
            $toText = $missingKeyText
        }
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '缺少产物（先构建）' }
        if ($inScope) { Write-Host ("[{0}] skip: build output not found: {1}" -f $id, $u.Src); $skipped++ }
        continue
    }
    if (-not $target) {
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $missingKeyText; Status = '未配置目标' }
        if ($inScope) { Write-Host ("[{0}] skip: no deploy path in deploy.local.json (key: {1})" -f $id, $u.Project); $skipped++ }
        continue
    }
    $target = $target.Trim().Trim('"')

    if ($u.Dir) {
        $toText = $target
        $td = Split-Path $target -Parent
        if (-not $td -or -not (Test-Path -LiteralPath $td)) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '目标父目录不存在' }
            if ($inScope) { Write-Host ("[{0}] skip: target parent dir not found: {1}" -f $id, $td); $skipped++ }
            continue
        }
        if (Test-Path -LiteralPath $target -PathType Leaf) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '目标是个文件，不是目录' }
            if ($inScope) { Write-Host ("[{0}] skip: target is a file, expected folder: {1}" -f $id, $target); $skipped++ }
            continue
        }
        $srcFiles = @(Get-ChildItem -LiteralPath $src -Recurse -File -Force)
        $changed = @()
        foreach ($f in $srcFiles) {
            $rel = $f.FullName.Substring($src.Length).TrimStart([char[]]@('\', '/'))
            $dstFile = Join-Path $target $rel
            $sameFile = $false
            if (Test-Path -LiteralPath $dstFile -PathType Leaf) {
                $df = Get-Item -LiteralPath $dstFile
                if ($df.Length -eq $f.Length) {
                    $sh = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
                    # A target held open exclusively cannot even be read: treat it as changed and let the blocker check report it.
                    $dh = ''
                    try { $dh = (Get-FileHash -LiteralPath $dstFile -Algorithm SHA256).Hash } catch { $dh = '' }
                    if ($sh -eq $dh) { $sameFile = $true }
                }
            }
            if (-not $sameFile) {
                $changed += [pscustomobject]@{ Rel = $rel; Src = $f.FullName; Dst = $dstFile }
            }
        }
        if ($changed.Count -eq 0) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = ('已是最新（' + (LastDeployTag $id $target) + '）') }
            if ($inScope) { Write-Host ("[{0}] up to date: {1}" -f $id, $target); $same++ }
            continue
        }
        if ($readonly) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = ("待搬运（{0}/{1} 个文件需更新）" -f $changed.Count, $srcFiles.Count) }
            if ($inScope) { Write-Host ("[{0}] would deploy: {1} -> {2} ({3}/{4} file(s) would update)" -f $id, $src, $target, $changed.Count, $srcFiles.Count); $would++ }
            continue
        }
        if (-not $Force) {
            $block = Get-DeployBlock $u @($changed | ForEach-Object { $_.Dst })
            if ($block) {
                $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = $block.Status }
                Write-Host ("[{0}] blocked: {1}" -f $id, $block.Log)
                $failed++
                continue
            }
        }
        if (-not (Test-Path -LiteralPath $target)) {
            New-Item -ItemType Directory -Path $target -Force | Out-Null
        }
        $copyOk = $true
        $copyFailStatus = ''
        foreach ($c in $changed) {
            $parent = Split-Path $c.Dst -Parent
            if ($parent -and -not (Test-Path -LiteralPath $parent)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            try {
                Copy-Item -LiteralPath $c.Src -Destination $c.Dst -Force
            } catch {
                $errMsg = ($_.Exception.Message -replace "[\r\n]+", ' ')
                Write-Host ("[{0}] copy failed: {1}: {2}" -f $id, $c.Dst, $errMsg)
                $copyOk = $false
                $copyFailStatus = ('搬运失败（' + $c.Rel + ' 被占用或无法写入）')
                break
            }
            $sh = (Get-FileHash -LiteralPath $c.Src -Algorithm SHA256).Hash
            $dh = (Get-FileHash -LiteralPath $c.Dst -Algorithm SHA256).Hash
            if ($sh -ne $dh) {
                Write-Host ("[{0}] copy verification failed: {1}" -f $id, $c.Dst)
                $copyOk = $false
                $copyFailStatus = '搬运失败（复制后哈希不一致）'
                break
            }
        }
        if (-not $copyOk) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = $copyFailStatus }
            $failed++
            continue
        }
        $stamp = Get-Date -Format $stampFmt
        $deployState[$id] = $stamp; $stateDirty = $true
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = ("已搬运（更新 {0}/{1} 个文件；{2}）" -f $changed.Count, $srcFiles.Count, $stamp) }
        Write-Host ("[{0}] deployed: {1} ({2} file(s), {3} updated)" -f $id, $target, $srcFiles.Count, $changed.Count)
        $deployed++
        continue
    }

    $leaf = Split-Path $target -Leaf
    if ($leaf -match '\.(dll|exe)$') {
        $dst = $target
        $td = Split-Path $target -Parent
    } else {
        $td = $target
        $dst = Join-Path $td $u.Name
    }
    $toText = $dst
    if (-not $td -or -not (Test-Path -LiteralPath $td)) {
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '目标目录不存在' }
        if ($inScope) { Write-Host ("[{0}] skip: target dir not found: {1}" -f $id, $td); $skipped++ }
        continue
    }

    $srcHash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
    $dstHash = ''
    $dstUnreadable = $false
    if (Test-Path -LiteralPath $dst) {
        # A target held open exclusively cannot even be read: leave the hash empty so the
        # blocker check below reports it as in use instead of aborting the whole script.
        try { $dstHash = (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash } catch { $dstUnreadable = $true }
    }
    if ($srcHash -eq $dstHash) {
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = ('已是最新（' + (LastDeployTag $id $dst) + '）') }
        if ($inScope) { Write-Host ("[{0}] up to date: {1}" -f $id, $dst); $same++ }
        continue
    }
    $pendingStatus = if ($dstUnreadable) { '待搬运（目标文件被占用）' } elseif (-not $dstHash) { '待搬运（目标文件不存在）' } else { '待搬运（目标哈希不同）' }
    if ($readonly) {
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = $pendingStatus }
        if ($inScope) { Write-Host ("[{0}] would deploy: {1} -> {2}" -f $id, $src, $dst); $would++ }
        continue
    }
    if (-not $Force) {
        $block = Get-DeployBlock $u @($dst)
        if ($block) {
            $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = $block.Status }
            Write-Host ("[{0}] blocked: {1}" -f $id, $block.Log)
            $failed++
            continue
        }
    }
    try {
        Copy-Item -LiteralPath $src -Destination $dst -Force
    } catch {
        $errMsg = ($_.Exception.Message -replace "[\r\n]+", ' ')
        Write-Host ("[{0}] copy failed: {1}: {2}" -f $id, $dst, $errMsg)
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '搬运失败（文件被占用或无法写入）' }
        $failed++
        continue
    }
    $newHash = (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash
    if ($newHash -ne $srcHash) {
        $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = '搬运失败（复制后哈希不一致）' }
        Write-Host ("[{0}] copy verification failed: {1}" -f $id, $dst)
        $failed++
        continue
    }
    $stamp = Get-Date -Format $stampFmt
    $deployState[$id] = $stamp; $stateDirty = $true
    $guideRows += [pscustomobject]@{ Id = $id; From = $fromText; To = $toText; Status = ('已搬运（{0}）' -f $stamp) }
    Write-Host ("[{0}] deployed: {1} ({2} bytes, sha256 {3})" -f $id, $dst, (Get-Item -LiteralPath $dst).Length, $newHash)
    $deployed++
}
} catch {
    $errMsg = ($_.Exception.Message -replace "[\r\n]+", ' ')
    Write-Host ("deploy aborted: " + $errMsg)
    $failed++
    $guideRows += [pscustomobject]@{ Id = '(aborted)'; From = '—'; To = '—'; Status = ('脚本异常中止：' + $errMsg) }
} finally {
$guideLines = @()
$guideLines += '# deploy说明（deploy.ps1 自动生成，勿手改）'
$guideLines += ''
$guideLines += ('- 生成时间：' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$guideLines += ('- 仓库根：`' + $root + '`')
$guideLines += ('- 本次范围：' + $scopeLabel)
if ($Guide) {
    $guideLines += '- 本次模式：只生成说明，未复制任何文件（-Guide）'
} elseif ($DryRun) {
    $guideLines += '- 本次模式：只看不搬，未复制任何文件（-DryRun）'
}
$guideLines += ''
$guideLines += '## 从哪搬到哪'
$guideLines += ''
$guideLines += '| 单元 | 从哪搬（源） | 搬到哪（目标） | 状态 |'
$guideLines += '| --- | --- | --- | --- |'
foreach ($r in $guideRows) {
    $guideLines += ('| `' + $r.Id + '` | `' + $r.From + '` | `' + $r.To + '` | ' + $r.Status + ' |')
}
$guideLines += ''
$guideLines += '## 怎么搬'
$guideLines += ''
$guideLines += '1. 自动搬：先关掉正在占用目标文件的程序（搬游戏模组时是只狼；更新管理器时是 SekiroModOrganizer 自身），再在仓库根运行下面的命令（按上表复制并核对 SHA256）：'
$guideLines += ''
$guideLines += '   ```powershell'
$guideLines += '   pwsh -NoProfile -File .\deploy.ps1'
$guideLines += '   # 只搬一个单元（id 或项目名都行）'
$guideLines += '   pwsh -NoProfile -File .\deploy.ps1 -Unit coop'
$guideLines += '   # 只看会搬什么，不动文件'
$guideLines += '   pwsh -NoProfile -File .\deploy.ps1 -DryRun'
$guideLines += '   ```'
$guideLines += ''
$guideLines += '2. 手动搬：按上表「从哪搬」复制到「搬到哪」；目录型单元同步整个目录，只补/覆盖，不删目标里多出的文件。'
$guideLines += '3. 目标路径来自仓库根的 `deploy.local.json`（未跟踪，不进 git）；某行显示「未配置目标」时，在 `deploy.local.json` 里补对应 key。'
$guideLines += '4. 每次运行 `deploy.ps1` 都会重新生成本文件，表格始终列出全部单元：本次选中的按实际操作显示，未选中的只读核对状态、不搬运；`已搬运` 和 `已是最新` 后面都带时间（`已是最新` 的是上次搬运时间，记在本机 `deploy.state.json`，不进 git，没记录时取目标文件修改时间）；只想刷新说明不搬文件，加 `-Guide`。'
$guideLines += ''
$guidePath = Join-Path $root 'deploy说明.md'
try {
    [System.IO.File]::WriteAllText($guidePath, (($guideLines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("guide: {0}" -f $guidePath)
} catch {
    Write-Host ("failed to write guide: " + $_.Exception.Message)
    $failed++
}
if ($stateDirty) {
    try {
        $orderedState = [ordered]@{}
        foreach ($sid in $allIds) { if ($deployState.ContainsKey($sid)) { $orderedState[$sid] = $deployState[$sid] } }
        [System.IO.File]::WriteAllText($statePath, (($orderedState | ConvertTo-Json) + "`n"), (New-Object System.Text.UTF8Encoding($false)))
    } catch {
        Write-Host ("failed to write deploy.state.json: " + $_.Exception.Message)
        $failed++
    }
}
}
Write-Host ("summary: deployed={0} up-to-date={1} skipped={2} would-deploy={3} failed={4}" -f $deployed, $same, $skipped, $would, $failed)
if ($failed -gt 0) { exit 5 }
exit 0