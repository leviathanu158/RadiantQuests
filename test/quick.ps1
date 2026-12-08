# Radiant Quests quick feature test: start the test save, wait for the mod, walk the squad to the first guild hall clerk and open it, run only the given test-channel commands,
# print their answers and the mod's errors, then quit. For checking one new feature; scenario.ps1 is the full run.
#   .\quick.ps1 "report" "lairs"
#   .\quick.ps1 -KeepOpen "report"
#   .\quick.ps1 -NoStart "report"     (a game already started by this script or scenario.ps1)
[CmdletBinding(PositionalBinding = $false)]
param([string]$Save = "", [switch]$NoStart, [switch]$KeepOpen, [switch]$NoManualCombat, [double]$WaitFirst = 0, [Parameter(ValueFromRemainingArguments = $true)][string[]]$Commands)
$ErrorActionPreference = "Continue"
# Test save: Newrqtest (his big list, Border Zone hall area; rqtestnew is gone, 2026-12-08).
if (-not $Save) { $Save = "Newrqtest" }
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$D = "C:\Kenshi_Meitou\ctl"
$launcher = Get-Content (Join-Path $env:LOCALAPPDATA "Meitou\launcher.json") -Raw | ConvertFrom-Json
# Meitou's data folder (saves, settings): the launcher moves it to its install folder (MEITOU_DATA_DIR) when the player chose one
# (his launcher did, 2026-12-01); else the per-user folder.
$dataDir = if (Test-Path (Join-Path $launcher.InstallFolder "save")) { $launcher.InstallFolder } else { Join-Path $env:LOCALAPPDATA "Meitou" }
$version = Get-ChildItem (Join-Path $launcher.InstallFolder "versions") -Directory | Sort-Object Name -Descending | Select-Object -First 1
$log = Join-Path $version.FullName "log.txt"
function Agent([string]$cmd, [double]$timeout = 15) { (& "$here\agent.ps1" -Timeout $timeout $cmd.Split(' ')) -join '' }
function Rq([string[]]$lines) { & "$here\rq.ps1" -Timeout 15 @lines }
function Session { $c = Get-Content $log; $i = ($c | Select-String -Pattern '^==== ' | Select-Object -Last 1).LineNumber; $c[($i - 1)..($c.Count - 1)] }
function Run([double]$seconds) { Agent "resume" | Out-Null; Start-Sleep -Milliseconds ([int]($seconds * 1000)); Agent "pause" | Out-Null }

$sessionsBefore = if (-not (Test-Path $log)) { 0 } else { @(Select-String -Path $log -Pattern '^==== ' -ErrorAction SilentlyContinue).Count }
if (-not $NoStart) {
    if (Get-Process MeitouClient -ErrorAction SilentlyContinue) { Write-Host "A Meitou game is running: close it first. Nothing started."; exit 2 }
    # Manual Combat off only for the game start (Meitou reads the mod list when it starts); a copy left by a crashed run is put back first.
    & "$here\manual-combat.ps1" -On
    if ($NoManualCombat) { & "$here\manual-combat.ps1" -Off }
    Remove-Item "$D\cmd", "$D\out", "$D\rq.cmd", "$D\rq.out" -ErrorAction SilentlyContinue
    $env:KENSHI_PATH = $launcher.KenshiPath
    $env:RADIANTQUESTS_TEST_DIR = $D
    $env:MEITOU_DATA_DIR = $dataDir
    Start-Process -FilePath (Join-Path $version.FullName "MeitouClient.exe") -WorkingDirectory $dataDir `
        -ArgumentList @("--windowed", "--load", "`"$(Join-Path $dataDir "save\$Save")`"", "--control-dir", "`"$D`"") | Out-Null
    Write-Host "started $($version.Name) with save $Save"
}
$t0 = Get-Date
do {
    Start-Sleep 5
    $fresh = $NoStart -or @(Select-String -Path $log -Pattern '^==== ').Count -gt $sessionsBefore
    $s = if ($fresh) { Session } else { @() }
} while (-not ($s -match 'radiantquests: world ready|RadiantQuests: not loaded') -and ((Get-Date) - $t0).TotalSeconds -lt 600)
$s -match 'radiantquests: (catalog|ready|world ready|paused)' | ForEach-Object { $_ -replace '^.*radiantquests: ', 'mod: ' }
if (-not ($s -match "radiantquests: world ready")) { & "$here\manual-combat.ps1" -On; Write-Host "MOD DID NOT START"; $s -match 'radiantquests|RadiantQuests' | Select-Object -Last 10; exit 1 }
# The world finishes loading (agent "loaded" event) well after the mod's "world ready" line.
$t0 = Get-Date
while (-not ((Test-Path "$D\out") -and (Select-String -Path "$D\out" -Pattern '"event":"loaded"' -Quiet)) -and ((Get-Date) - $t0).TotalSeconds -lt 600) { Start-Sleep 3 }
Agent "pause" | Out-Null
# The game has read the mod list by now: Manual Combat goes back on in the file (his game next time starts with it as before).
if (-not $NoStart) { & "$here\manual-combat.ps1" -On }

$t0 = Get-Date
# Any loaded hall clerk will do (the save may be anywhere).
do { Run 3; $clerks = (Rq @("clerks")) -join '' } while ($clerks -notmatch '\d+: ' -and ((Get-Date) - $t0).TotalSeconds -lt 120)
# Clerks stand only in guild halls now: the first hall clerk, and the squad is teleported to it (halls are far from towns).
$idx = if ($clerks -match '(\d+): Adventurers') { $Matches[1] } else { "0" }
$opened = (Rq @("open $idx")) -join ''
if ($opened -match 'stand at: tp (-?\d+) (-?\d+)') { Agent "select --squad" | Out-Null; Agent "tp $($Matches[1]) $($Matches[2])" 20 | Out-Null; Run 4 }
if ($WaitFirst -gt 0) { Run $WaitFirst }
Rq @("open $idx")
if ($Commands) { Rq $Commands }

"--- mod errors and turned-off areas this session:"
(Session) -match 'radiantquests.*(failed|turned OFF|skipped|error)' | Select-Object -Last 10
if (-not $KeepOpen) { Agent "quit" | Out-Null; $t0 = Get-Date; while ((Get-Process MeitouClient -ErrorAction SilentlyContinue) -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep 2 } }
