# Release one unit: write its CHANGELOG top section, update plugins.lock.json,
# run check-all.ps1, commit locally, refresh docs\变更索引.md, and create a local tag.
# Never pushes.
#
# Usage:
#   pwsh -NoProfile -File .\release.ps1 -Unit hpnumbers -Version 0.2.0 -Summary "修复……"
#   pwsh -NoProfile -File .\release.ps1 -Unit coop -Version 1.3.6.2 -Summary "……" -DryRun
#
# Tag naming: coop keeps v<version>; other units use <id>/v<version>.
# Only authored/assets units can be released; vendored units keep upstream history.

param(
    [Parameter(Mandatory = $true)][string]$Unit,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Summary,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Read-Text([string]$path) { return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) }
function Write-Text([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, $utf8NoBom) }

$lockPath = Join-Path $root 'plugins.lock.json'
$lockText = Read-Text $lockPath
$lock = $lockText | ConvertFrom-Json
$matchesUnit = @($lock.units | Where-Object { $_.id -eq $Unit })
if ($matchesUnit.Count -eq 0) { throw "unknown unit id: $Unit (see plugins.lock.json)" }
$u = $matchesUnit[0]

if ($u.kind -ne 'authored' -and $u.kind -ne 'assets') {
    throw "unit '$Unit' has kind '$($u.kind)'; vendored/upstream units keep their own changelog"
}
if ($Version -notmatch '^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.]*)?$') {
    throw "invalid version '$Version' (expected e.g. 0.2.0 or 1.3.7-beta)"
}
$Summary = $Summary.Trim()
if ($Summary -eq '') { throw 'Summary must not be empty' }
if ($Summary.Contains("`n") -or $Summary.Contains("`r")) { throw 'Summary must be a single line' }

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

if ($DryRun) {
    Write-Host ("dry run: {0} v{1} -> tag {2}" -f $Unit, $Version, $tag)
    Write-Host ("changelog: " + $changelogRel)
    Write-Host $heading
    Write-Host ("- " + $Summary)
    Write-Host 'plugins.lock.json version would be updated; no files changed, no commit, no tag'
    exit 0
}

Write-Text $changelogPath $newChangelogText
Write-Text $lockPath $newLockText

try {
    & (Join-Path $root 'check-all.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'check-all.ps1 failed after changelog/lock update; changes rolled back' }
} catch {
    Write-Text $changelogPath $changelogText
    Write-Text $lockPath $lockText
    throw
}

& git -C $root add -- $changelogRel 'plugins.lock.json' | Out-Null
$commitMsg = "docs(release): $Unit v$Version - $Summary" + "`n`n" +
    "Why: record the $Unit v$Version release note and pin its version in plugins.lock.json.`n" +
    "Verified: check-all.ps1 all green; release.ps1 -DryRun reviewed."
& git -C $root commit -m $commitMsg -- $changelogRel 'plugins.lock.json' | Out-Null
if ($LASTEXITCODE -ne 0) {
    & git -C $root reset -q HEAD -- $changelogRel 'plugins.lock.json' 2>$null
    Write-Text $changelogPath $changelogText
    Write-Text $lockPath $lockText
    throw 'git commit failed; changelog/lock changes rolled back'
}

$indexRel = 'docs/变更索引.md'
& (Join-Path $root 'make-recent.ps1') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'make-recent.ps1 failed after release commit' }
$indexDirty = @(& git -C $root status --porcelain -- $indexRel 2>$null)
if ($indexDirty.Count -gt 0) {
    & git -C $root add -- $indexRel | Out-Null
    & git -C $root commit --amend --no-edit | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'failed to fold docs\变更索引.md into the release commit' }
}

& git -C $root tag -a $tag -m $tag
if ($LASTEXITCODE -ne 0) { throw "git tag failed: $tag (release commit exists, tag missing)" }

Write-Host ("released {0} v{1} (local commit + tag {2}; not pushed)" -f $Unit, $Version, $tag)
Write-Host ("push when ready: git -C `"$root`" push origin main --tags")