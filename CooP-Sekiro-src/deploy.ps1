# Deploy the built sekiro_coop.dll to this machine's me3 natives folder.
# Every machine has its own game path, so the target is resolved in this order:
#   1. -DeployDir <dir>              (this invocation only)
#   2. $env:SEKIRO_DEPLOY_DIR        (per-user environment variable)
#   3. <repo>/deploy.local.json      (untracked; {"deployDir": "D:\\path\\to\\folder"})
# The folder must already contain sekiro_coop.dll (the folder that the me3 profile
# loads). Only the DLL is copied; nothing else is touched.
param(
    [string]$DeployDir = '',
    [string]$Dll = '',
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$coopRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $coopRoot

if (-not $Dll) { $Dll = Join-Path $coopRoot 'target\release\sekiro_coop.dll' }
if (-not (Test-Path -LiteralPath $Dll)) {
    Write-Host "built DLL not found: $Dll"
    Write-Host "run build.cmd (or build-dist.cmd) first"
    exit 1
}

if (-not $DeployDir) { $DeployDir = $env:SEKIRO_DEPLOY_DIR }
if (-not $DeployDir) {
    $cfgPath = Join-Path $repoRoot 'deploy.local.json'
    if (Test-Path -LiteralPath $cfgPath) {
        try {
            $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($cfg.deployDir) { $DeployDir = [string]$cfg.deployDir }
        } catch {
            Write-Host "invalid deploy.local.json: $($_.Exception.Message)"
            exit 2
        }
    }
}
if (-not $DeployDir) {
    Write-Host "deploy dir not configured."
    Write-Host "set one of: -DeployDir <dir> | env SEKIRO_DEPLOY_DIR | <repo>/deploy.local.json"
    Write-Host 'deploy.local.json example: {"deployDir":"D:\\path\\to\\natives\\coop-folder"}'
    exit 2
}
if (-not (Test-Path -LiteralPath $DeployDir)) {
    Write-Host "deploy dir does not exist: $DeployDir"
    exit 3
}
$target = Join-Path $DeployDir 'sekiro_coop.dll'
if (-not (Test-Path -LiteralPath $target)) {
    Write-Host "no existing sekiro_coop.dll in deploy dir: $DeployDir"
    Write-Host "pass the folder that directly holds sekiro_coop.dll"
    exit 3
}
if (-not $Force) {
    $running = @(Get-Process -Name sekiro -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        Write-Host "sekiro is running; close the game first (or pass -Force)"
        exit 4
    }
}
$srcHash = (Get-FileHash -LiteralPath $Dll -Algorithm SHA256).Hash
$dstHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
if ($srcHash -eq $dstHash) {
    Write-Host "already up to date: $target"
    Write-Host "sha256 $srcHash"
    exit 0
}
Copy-Item -LiteralPath $Dll -Destination $target -Force
$newHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
if ($newHash -ne $srcHash) {
    Write-Host "copy verification failed: $target"
    exit 5
}
Write-Host "deployed: $target"
Write-Host "size    : $((Get-Item -LiteralPath $target).Length)"
Write-Host "sha256  : $newHash"