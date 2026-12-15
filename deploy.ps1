# Deploy built artifacts from this repo to this machine's me3 bundle.
# Every machine has its own game path, so deployment targets live in an untracked
# <repo>/deploy.local.json (or are passed on the command line):
#   {"me3Dir": "C:\\path\\to\\<me3 bundle dir>"}
#   optional per-unit overrides: {"targets": {"coop": "D:\\...\\natives\\coop dir"}}
# If me3Dir is set, each unit lands at its usual place under it:
#   coop        -> natives\<coop mod>\sekiro_coop.dll
#   numbers     -> natives\<hp mod>\NumbersMod.dll
#   fpsunlock   -> natives\FPS<unlock>mod\SekiroFPSUnlock.dll
#   savemanager -> <me3 root>\<save manager>.exe
#   launcher    -> <me3 root>\<launcher>.exe
# Usage:
#   pwsh -NoProfile -File .\deploy.ps1                 # all units that have a built output
#   pwsh -NoProfile -File .\deploy.ps1 -Unit coop      # one unit
#   pwsh -NoProfile -File .\deploy.ps1 -DryRun         # print what would be copied
param(
    [string[]]$Unit = @('all'),
    [string]$DeployDir = '',
    [string]$Me3Dir = '',
    [switch]$Force,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# Chinese directory/file names from code points so this script stays pure ASCII
# (Windows PowerShell 5.1 reads BOM-less scripts as ANSI).
$CN_SAVE     = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x5B58, 0x6863, 0x7BA1, 0x7406, 0x5668))
$CN_LAUNCHER = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x6A21, 0x7EC4, 0x542F, 0x52A8, 0x5668))
$CN_COOP     = [string]::Join('', [char[]]@(0x8054, 0x673A))
$CN_HP       = [string]::Join('', [char[]]@(0x8840, 0x91CF))
$CN_UNLOCK   = [string]::Join('', [char[]]@(0x89E3, 0x9501))

$units = [ordered]@{
    coop        = @{ Src = 'CooP-Sekiro-src\target\release\sekiro_coop.dll'; RelDir = 'natives\' + $CN_COOP + 'mod'; Name = 'sekiro_coop.dll' }
    numbers     = @{ Src = 'SekiroNumbersMod-src\build\NumbersMod.dll';      RelDir = 'natives\' + $CN_HP + 'mod';   Name = 'NumbersMod.dll' }
    fpsunlock   = @{ Src = 'FPSUnlock-src\build\d3dcompiler_43.dll';        RelDir = 'natives\FPS' + $CN_UNLOCK + 'mod'; Name = 'SekiroFPSUnlock.dll' }
    savemanager = @{ Src = $CN_SAVE + '\' + $CN_SAVE + '.exe';              RelDir = ''; Name = $CN_SAVE + '.exe' }
    launcher    = @{ Src = $CN_LAUNCHER + '\' + $CN_LAUNCHER + '.exe';      RelDir = ''; Name = $CN_LAUNCHER + '.exe' }
}
$allIds = @($units.Keys)

$wanted = @()
foreach ($arg in $Unit) {
    foreach ($part in ($arg -split ',')) {
        $p = $part.Trim()
        if ($p) { $wanted += $p }
    }
}
if ($wanted.Count -eq 0 -or ($wanted -contains 'all')) {
    $wanted = $allIds
} else {
    foreach ($w in $wanted) {
        if (-not $units.Contains($w)) {
            Write-Host ("unknown unit: {0}  (valid: all, {1})" -f $w, ($allIds -join ', '))
            exit 1
        }
    }
}
if ($DeployDir -and $wanted.Count -ne 1) {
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
$me3 = ''
if ($Me3Dir) { $me3 = $Me3Dir }
elseif ($cfg -and $cfg.PSObject.Properties['me3Dir'] -and $cfg.me3Dir) { $me3 = [string]$cfg.me3Dir }

$deployed = 0; $same = 0; $skipped = 0; $would = 0; $failed = 0
foreach ($id in $wanted) {
    $u = $units[$id]
    $src = Join-Path $root $u.Src
    if (-not (Test-Path -LiteralPath $src)) {
        Write-Host ("[{0}] skip: build output not found: {1}" -f $id, $u.Src)
        $skipped++
        continue
    }

    $td = ''
    if ($DeployDir) {
        $td = $DeployDir
    } else {
        if ($cfg -and $cfg.PSObject.Properties['targets'] -and $cfg.targets) {
            $pp = $cfg.targets.PSObject.Properties[$id]
            if ($pp -and $pp.Value) { $td = [string]$pp.Value }
        }
        if (-not $td -and $id -eq 'coop' -and $cfg -and $cfg.PSObject.Properties['deployDir'] -and $cfg.deployDir) {
            $td = [string]$cfg.deployDir
        }
        if (-not $td -and $me3) {
            if ($u.RelDir) { $td = Join-Path $me3 $u.RelDir } else { $td = $me3 }
        }
    }
    if (-not $td) {
        Write-Host ("[{0}] skip: no target (set me3Dir or targets.{0} in deploy.local.json)" -f $id)
        $skipped++
        continue
    }
    if (-not (Test-Path -LiteralPath $td)) {
        Write-Host ("[{0}] skip: target dir not found: {1}" -f $id, $td)
        $skipped++
        continue
    }

    $dst = Join-Path $td $u.Name
    $srcHash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
    $dstHash = ''
    if (Test-Path -LiteralPath $dst) { $dstHash = (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash }
    if ($srcHash -eq $dstHash) {
        Write-Host ("[{0}] up to date: {1}" -f $id, $dst)
        $same++
        continue
    }
    if ($DryRun) {
        Write-Host ("[{0}] would deploy: {1} -> {2}" -f $id, $src, $dst)
        $would++
        continue
    }
    if (-not $Force) {
        $running = @(Get-Process -Name sekiro -ErrorAction SilentlyContinue)
        if ($running.Count -gt 0) {
            Write-Host "sekiro is running; close the game first (or pass -Force)"
            exit 4
        }
    }
    Copy-Item -LiteralPath $src -Destination $dst -Force
    $newHash = (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash
    if ($newHash -ne $srcHash) {
        Write-Host ("[{0}] copy verification failed: {1}" -f $id, $dst)
        $failed++
        continue
    }
    Write-Host ("[{0}] deployed: {1} ({2} bytes, sha256 {3})" -f $id, $dst, (Get-Item -LiteralPath $dst).Length, $newHash)
    $deployed++
}
Write-Host ("summary: deployed={0} up-to-date={1} skipped={2} would-deploy={3} failed={4}" -f $deployed, $same, $skipped, $would, $failed)
if ($failed -gt 0) { exit 5 }
exit 0