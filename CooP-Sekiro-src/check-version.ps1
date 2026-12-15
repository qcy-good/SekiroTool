param(
    [string]$Root = (Split-Path -Parent $PSCommandPath)
)

$ErrorActionPreference = 'Stop'
$ui = Join-Path $Root 'crates\coop-dll\src\ui.rs'
$raw = Get-Content -LiteralPath $ui -Raw
$m = [regex]::Match($raw, 'pub const MOD_VERSION:\s*&str\s*=\s*"([^"]+)"')
if (-not $m.Success) {
    throw "MOD_VERSION not found in $ui"
}
$version = $m.Groups[1].Value
Write-Output "MOD_VERSION = $version"

$guides = @(
    (Join-Path $Root 'ship-public\HOW-TO-PLAY.txt'),
    (Join-Path $Root 'ship\OHJE.txt')
)
$bad = 0
foreach ($path in $guides) {
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Output "MISSING guide: $path"
        $bad++
        continue
    }
    $first = Get-Content -LiteralPath $path -TotalCount 1
    $gm = [regex]::Match($first, 'COOP SEKIRO\s+([^\s]+)')
    if (-not $gm.Success) {
        Write-Output "NO VERSION in first line: $path"
        $bad++
    } elseif ($gm.Groups[1].Value -ne $version) {
        Write-Output "MISMATCH: $path says $($gm.Groups[1].Value), ui.rs says $version"
        $bad++
    } else {
        Write-Output "OK guide: $path ($version)"
    }
}

if ($bad -gt 0) {
    throw "version check failed: $bad problem(s)"
}
Write-Output 'version check OK'
