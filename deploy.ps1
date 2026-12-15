# Deploy built artifacts from this repo to this machine's destinations.
# <repo>/deploy.local.json is a flat map: key = project name, value = target path
# (a folder, or a full file path ending in .dll / .exe). Example:
# {
#   "CooP-Sekiro-src":       "C:\\path\\to\\natives\\coop mod folder",
#   "SekiroHpNumbers":       "C:\\path\\to\\natives\\hp mod folder",
#   "FPSUnlock-src":         "C:\\path\\to\\natives\\fps mod folder",
#   "save manager project":  "C:\\path\\to\\me3 bundle",
#   "launcher project":      "C:\\path\\to\\me3 bundle"
# }
# Short aliases are accepted as keys and as -Unit values:
#   coop, hpnumbers, fpsunlock, savemanager, launcher
# Usage:
#   pwsh -NoProfile -File .\deploy.ps1                 # all units that have a built output
#   pwsh -NoProfile -File .\deploy.ps1 -Unit coop      # one unit
#   pwsh -NoProfile -File .\deploy.ps1 -DryRun         # print what would be copied
#   pwsh -NoProfile -File .\deploy.ps1 -Unit coop -DeployDir <folder or file>  # one-off target
param(
    [string[]]$Unit = @('all'),
    [string]$DeployDir = '',
    [switch]$Force,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# Chinese directory/file names from code points so this script stays pure ASCII
# (Windows PowerShell 5.1 reads BOM-less scripts as ANSI).
$CN_SAVE     = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x5B58, 0x6863, 0x7BA1, 0x7406, 0x5668))
$CN_LAUNCHER = [string]::Join('', [char[]]@(0x53EA, 0x72FC, 0x6A21, 0x7EC4, 0x542F, 0x52A8, 0x5668))

# id -> project (source dir name = default config key), build output, deployed file name
$units = [ordered]@{
    coop        = @{ Project = 'CooP-Sekiro-src';        Src = 'CooP-Sekiro-src\target\release\sekiro_coop.dll';        Name = 'sekiro_coop.dll' }
    hpnumbers   = @{ Project = 'SekiroHpNumbers';        Src = 'SekiroHpNumbers\build\SekiroHpNumbers.dll';             Name = 'SekiroHpNumbers.dll' }
    fpsunlock   = @{ Project = 'FPSUnlock-src';          Src = 'FPSUnlock-src\build\d3dcompiler_43.dll';                Name = 'SekiroFPSUnlock.dll' }
    savemanager = @{ Project = $CN_SAVE;                 Src = $CN_SAVE + '\' + $CN_SAVE + '.exe';                      Name = $CN_SAVE + '.exe' }
    launcher    = @{ Project = $CN_LAUNCHER;             Src = $CN_LAUNCHER + '\' + $CN_LAUNCHER + '.exe';              Name = $CN_LAUNCHER + '.exe' }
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
if ($wanted.Count -eq 0 -or ($wanted -contains 'all')) {
    $selected = $allIds
} else {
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

$deployed = 0; $same = 0; $skipped = 0; $would = 0; $failed = 0
foreach ($id in $selected) {
    $u = $units[$id]
    $src = Join-Path $root $u.Src
    if (-not (Test-Path -LiteralPath $src)) {
        Write-Host ("[{0}] skip: build output not found: {1}" -f $id, $u.Src)
        $skipped++
        continue
    }

    $target = ''
    if ($DeployDir) {
        $target = $DeployDir
    } elseif ($cfg) {
        foreach ($k in @($id, $u.Project)) {
            $pp = $cfg.PSObject.Properties[$k]
            if ($pp -and $pp.Value) { $target = [string]$pp.Value; break }
        }
    }
    if (-not $target) {
        Write-Host ("[{0}] skip: no deploy path in deploy.local.json (key: {1})" -f $id, $u.Project)
        $skipped++
        continue
    }
    $target = $target.Trim().Trim('"')

    $leaf = Split-Path $target -Leaf
    if ($leaf -match '\.(dll|exe)$') {
        $dst = $target
        $td = Split-Path $target -Parent
    } else {
        $td = $target
        $dst = Join-Path $td $u.Name
    }
    if (-not $td -or -not (Test-Path -LiteralPath $td)) {
        Write-Host ("[{0}] skip: target dir not found: {1}" -f $id, $td)
        $skipped++
        continue
    }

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