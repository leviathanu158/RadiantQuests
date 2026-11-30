# Radiant Quests item and store test (2026-11-29, his "thorough bug test"): item quests end to end (supply, gear, find: take, get the goods,
# pick them in the hand-in, hand in), the store (stock, buy, reserve, crate, maps, a day more, rumours for rep), save and load, and the
# variety survey of the clerk's town. Prints PASS/FAIL lines. Starts rqtestnew unless -NoStart.
#   .\items.ps1            .\items.ps1 -NoStart -KeepOpen
param([string]$Save = "rqtestnew", [switch]$NoStart, [switch]$KeepOpen, [int]$Days = 20)
$ErrorActionPreference = "Continue"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$launcher = Get-Content (Join-Path $env:LOCALAPPDATA "Meitou\launcher.json") -Raw | ConvertFrom-Json
$version = Get-ChildItem (Join-Path $launcher.InstallFolder "versions") -Directory | Sort-Object Name -Descending | Select-Object -First 1
$log = Join-Path $version.FullName "log.txt"
$results = [System.Collections.Generic.List[string]]::new()
function Agent([string]$cmd, [double]$timeout = 15) { (& "$here\agent.ps1" -Timeout $timeout $cmd.Split(' ')) -join '' }
function Rq([string[]]$lines) { & "$here\rq.ps1" -Timeout 15 @lines }
function Result([string]$line) { ($line -split ' => ', 2)[1] }
function Check([string]$name, [bool]$ok, [string]$detail = "") {
    $line = "{0}  {1}{2}" -f ($(if ($ok) { "PASS" } else { "FAIL" })), $name, $(if ($detail) { "  ($detail)" } else { "" })
    $results.Add($line); Write-Host $line -ForegroundColor $(if ($ok) { "Green" } else { "Red" })
}
function Session { $c = Get-Content $log; $i = ($c | Select-String -Pattern '^==== ' | Select-Object -Last 1).LineNumber; $c[($i - 1)..($c.Count - 1)] }
function Step([int]$ticks = 30) { Agent "step $ticks" 30 | Out-Null }
function Report { Result (Rq @("report")) }
function Quests { ((Report) -split '; board')[0] }
function Messages([int]$n = 8) { Session | Select-String -Pattern 'radiantquests: message: ' | Select-Object -Last $n | ForEach-Object { $_.Line -replace '^.*message: ', '' } }
function LastQuestId { if ((Quests) -match '.*#(\d+) ') { [int]$Matches[1] } else { -1 } }
# Takes a quest and waits until it shows (commands land a tick or more later): its id, or -1.
function TakeQuest([string]$cmd) {
    $before = @([regex]::Matches((Quests), '#(\d+) ') | ForEach-Object { $_.Groups[1].Value })
    Rq @($cmd) | Out-Null
    for ($i = 0; $i -lt 10; $i++) {
        Step
        $now = @([regex]::Matches((Quests), '#(\d+) ') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $before -notcontains $_ })
        if ($now.Count -gt 0) { return [int]$now[-1] }
    }
    return -1
}
# Waits for a store view (the store's stock is rolled when opened).
function StoreShow { for ($i = 0; $i -lt 10; $i++) { Step; $r = Result (Rq @("store show")); if ($r -notmatch 'no store view') { return $r } }; return "" }
function Balance { if ((Report) -match 'balance (\d+)') { [long]$Matches[1] } else { -1 } }

if (-not $NoStart) {
    & "$here\quick.ps1" -Save $Save -KeepOpen "open 0" | Select-String "started|DID NOT" | ForEach-Object { $_.Line }
}
$open = Rq @("open 0")
if ((Result $open) -match 'tp (-?\d+) (-?\d+)') { Agent "tp $($Matches[1]) $($Matches[2])" 30 | Out-Null }
Rq @("rep 7000") | Out-Null; Step
Check "rank up for the tests" ((Report) -match 'rank (A|S|SS) ') (((Report) -split ';')[0])

# Item quests: take, get the goods (test gift), pick them all in the hand-in, hand in.
foreach ($kind in @("supply", "gear", "find")) {
    $id = TakeQuest "take $kind 3"
    $q = Quests
    if ($q -notmatch "#$id [A-Z]+ (Bring|Find)") { Check "${kind}: taken" $false (Messages 2 -join ' / '); continue }
    Check "${kind}: taken" $true (($q -split '\| ' | Where-Object { $_ -match "#$id " }) -join '')
    Rq @("giveq $id 99") | Out-Null; Step
    Rq @("pick $id") | Out-Null; Step
    $picks = Result (Rq @("picks"))
    $keys = [regex]::Matches($picks, '\[(\d+)\]') | ForEach-Object { $_.Groups[1].Value }
    Check "${kind}: pick list" ($keys.Count -gt 0) $picks.Substring(0, [Math]::Min(200, $picks.Length))
    Rq @("give $id $($keys -join ' ')") | Out-Null; Step 60
    $done = (Messages 4) -match 'Quest done'
    Check "${kind}: handed in" ([bool]$done) ((Messages 3) -join ' / ')
}

# The store.
Rq @("store open") | Out-Null; Step
$st = StoreShow
Check "store: stock" ($st -match '\[0\]') $st.Substring(0, [Math]::Min(240, $st.Length))
$b0 = Balance
$free = if ($st -match '\[(\d+)\] [^|]*?\d+r( afar)?( \||$| \|\|)') { $Matches[1] } else { "0" }
$free = ([regex]::Matches($st, '\[(\d+)\] ([^|]+)') | Where-Object { $_.Groups[2].Value -notmatch 'SOLD|reserved' } | Select-Object -First 1).Groups[1].Value
Rq @("store buy $free") | Out-Null; Step
Check "store: buy takes rep" ((Balance) -lt $b0) "rep $b0 -> $(Balance); $((Messages 1) -join '')"
$res = ([regex]::Matches($st, '\[(\d+)\] ([^|]+)') | Where-Object { $_.Groups[2].Value -notmatch 'SOLD|reserved' -and $_.Groups[1].Value -ne $free } | Select-Object -First 1).Groups[1].Value
Rq @("store reserve $res") | Out-Null; Step
Check "store: reserve" ((Result (Rq @("store show"))) -match 'reserved\(') ((Messages 1) -join '')
$b1 = Balance
Rq @("store crate 3") | Out-Null; Step
Check "store: crate" ((Messages 1) -match 'Guild crate') "rep $b1 -> $(Balance); $((Messages 1) -join '')"
$hid = TakeQuest "take hunt 3"
Rq @("store extend $hid") | Out-Null; Step
Check "store: a day more" ((Messages 1) -match 'One day more') ((Messages 1) -join '')
Rq @("store map ruin") | Out-Null; Step
Check "store: ruins map" ((Messages 1) -match 'map') ((Messages 1) -join '')
$sid = TakeQuest "take supply 2"
Rq @("store rumour $sid") | Out-Null; Step
Check "store: rumour for rep" ((Messages 2) -match 'rep\.|told you all') ((Messages 1) -join '')

# Save and load keep the guild.
$before = Report
Agent "quicksave rqitems" 60 | Out-Null; Start-Sleep 5
Agent "quickload rqitems" 120 | Out-Null
$t0 = Get-Date
do { Start-Sleep 5 } while (-not ((Session) -match 'radiantquests: world ready') -and ((Get-Date) - $t0).TotalSeconds -lt 300)
# (The clerks are found again a few seconds after a load.)
for ($i = 0; $i -lt 20 -and ((Result (Rq @("open 0"))) -notmatch 'opened'); $i++) { Agent "resume" | Out-Null; Start-Sleep 2; Agent "pause" | Out-Null }
$after = Report
$qb = ([regex]::Matches($before, '#\d+')).Count; $qa = ([regex]::Matches($after, '#\d+')).Count
Check "save/load: quests kept" ($qa -ge 1 -and ($after -match 'lifetime (\d+)') -and ($before -match "lifetime $($Matches[1])")) "before $qb ids, after $qa ids"
Rq @("store open") | Out-Null
Check "save/load: store kept" ((StoreShow) -match 'SOLD') ""

# Variety survey of this town.
Rq @("variety $Days") | Out-Null; Step 60; Start-Sleep 3
Session | Select-String -Pattern 'radiantquests: variety' | ForEach-Object { $_.Line -replace '^.*radiantquests: ', '' }

# Errors.
$errs = Session | Select-String -Pattern 'radiantquests: .*(failed|skipped|exception|turned off|Exception)'
Check "no mod errors" ($errs.Count -eq 0) (($errs | Select-Object -First 5 | ForEach-Object { $_.Line -replace '^.*radiantquests: ', '' }) -join ' / ')
$results | Set-Content (Join-Path $here "results-items.txt")
if (-not $KeepOpen) { Agent "quit" | Out-Null }
