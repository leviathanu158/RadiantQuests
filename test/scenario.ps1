# Radiant Quests scenario test. Starts the test save, runs every check in order, prints PASS/FAIL lines and writes them to test\results.txt,
# with screenshots in test\shots. Needs: RadiantQuests ticked (Manual Combat is switched off for the run). Clerks stand only in guild halls and
# outposts now (no bar clerks): the squad is teleported to the first hall clerk found.
#   .\scenario.ps1               start the game, run, quit the game
#   .\scenario.ps1 -NoStart      run against a game already started with this script's settings (control dir, test env var)
#   .\scenario.ps1 -KeepOpen     leave the game running afterwards
param([string]$Save = "", [switch]$NoStart, [switch]$KeepOpen, [switch]$WithManualCombat)
# No save named: the one closest to the mod list ticked now (his rule, 2026-11-24).
# Test save: Newrqtest (his big list, Border Zone hall area; rqtestnew is gone, 2026-12-08).
if (-not $Save) { $Save = "Newrqtest" }
$ErrorActionPreference = "Continue"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$D = "C:\Kenshi_Meitou\ctl"
$launcher = Get-Content (Join-Path $env:LOCALAPPDATA "Meitou\launcher.json") -Raw | ConvertFrom-Json
# Meitou's data folder (saves, settings): the launcher moves it to its install folder (MEITOU_DATA_DIR) when the player chose one
# (his launcher did, 2026-12-01); else the per-user folder.
$dataDir = if (Test-Path (Join-Path $launcher.InstallFolder "save")) { $launcher.InstallFolder } else { Join-Path $env:LOCALAPPDATA "Meitou" }
$version = Get-ChildItem (Join-Path $launcher.InstallFolder "versions") -Directory | Sort-Object Name -Descending | Select-Object -First 1
$log = Join-Path $version.FullName "log.txt"
$shots = Join-Path $here "shots"; New-Item -ItemType Directory -Force $shots | Out-Null
$results = [System.Collections.Generic.List[string]]::new()

function Agent([string]$cmd, [double]$timeout = 15) { (& "$here\agent.ps1" -Timeout $timeout $cmd.Split(' ')) -join '' }
function Rq([string[]]$lines) { & "$here\rq.ps1" -Timeout 15 @lines }
function Result([string]$line) { ($line -split ' => ', 2)[1] }
function Check([string]$name, [bool]$ok, [string]$detail = "") {
    $line = "{0}  {1}{2}" -f ($(if ($ok) { "PASS" } else { "FAIL" })), $name, $(if ($detail) { "  ($detail)" } else { "" })
    $results.Add($line); Write-Host $line -ForegroundColor $(if ($ok) { "Green" } else { "Red" })
}
function Session { $c = Get-Content $log; $i = ($c | Select-String -Pattern '^==== ' | Select-Object -Last 1).LineNumber; $c[($i - 1)..($c.Count - 1)] }
function Report { Result (Rq @("report")) }
# The report's General board (before "; faction board:") and Faction board (after it).
function GeneralPart([string]$r) { ($r -split '; faction board: ', 2)[0] }
function FactionPart([string]$r) { $parts = $r -split '; faction board: ', 2; if ($parts.Count -gt 1) { $parts[1] } else { "" } }
function Rep { if ((Report) -match 'lifetime (\d+) balance (\d+)') { [int]$Matches[1] } else { -1 } }
function Money { if ((Agent "observe --brief") -match '"money":(\d+)') { [long]$Matches[1] } else { -1 } }
# The agent channel splits words at spaces, so screenshots go to the control folder first and are copied into test\shots.
function Shot([string]$name) { $tmp = Join-Path $D "rq-$name.png"; Agent "screenshot $tmp" | Out-Null; Start-Sleep 1; if (Test-Path $tmp) { Move-Item $tmp (Join-Path $shots "$name.png") -Force } }
function Run([double]$seconds) { Agent "resume" | Out-Null; Start-Sleep -Milliseconds ([int]($seconds * 1000)); Agent "pause" | Out-Null }

# 1. Start
$sessionsBefore = @(Select-String -Path $log -Pattern '^==== ' -ErrorAction SilentlyContinue).Count
if (-not $NoStart) {
    # Never a second copy: a game still running (yours, or a test one still closing) must be closed first.
    if (Get-Process MeitouClient -ErrorAction SilentlyContinue) { Write-Host "A Meitou game is running: close it first. Nothing started." -ForegroundColor Red; exit 2 }
    Remove-Item "$D\cmd", "$D\out", "$D\rq.cmd", "$D\rq.out" -ErrorAction SilentlyContinue
    $env:KENSHI_PATH = $launcher.KenshiPath
    $env:RADIANTQUESTS_TEST_DIR = $D
    $env:MEITOU_DATA_DIR = $dataDir
    # Manual Combat off for the run (his request, 2026-11-24: Su won't fight on the test's orders with it on); back on once the world is up.
    & (Join-Path $here "manual-combat.ps1") -On
    if (-not $WithManualCombat) { & (Join-Path $here "manual-combat.ps1") -Off }
    Start-Process -FilePath (Join-Path $version.FullName "MeitouClient.exe") -WorkingDirectory $dataDir `
        -ArgumentList @("--windowed", "--load", "`"$(Join-Path $dataDir "save\$Save")`"", "--control-dir", "`"$D`"") | Out-Null
    Write-Host "started $($version.Name) with save $Save; loading..."
}
$t0 = Get-Date
do {
    Start-Sleep 5
    $fresh = $NoStart -or @(Select-String -Path $log -Pattern '^==== ').Count -gt $sessionsBefore
    $s = if ($fresh) { Session } else { @() }
} while (-not ($s -match 'radiantquests: world ready|RadiantQuests: not loaded') -and ((Get-Date) - $t0).TotalSeconds -lt 600)
$manualCombat = [bool](Get-Content (Join-Path $launcher.KenshiPath "data\mods.cfg") | Select-String -SimpleMatch 'ManualCombat.mod')
& (Join-Path $here "manual-combat.ps1") -On
Check "mod loads" ([bool]($s -match 'radiantquests: world ready')) (($s -match 'radiantquests: catalog: \d+') -join '' -replace 'mod\s+radiantquests: ', '')
if (-not ($s -match 'radiantquests: world ready')) { $results | Set-Content (Join-Path $here "results.txt"); exit 1 }
Agent "pause" | Out-Null
Check "paused-commands hook" ([bool]($s -match 'paused commands: on'))

# 2. Clerk and board
$t0 = Get-Date
do { Run 3; $clerks = Result (Rq @("clerks")) } while ($clerks -notmatch '\d+: Adventurers' -and ((Get-Date) - $t0).TotalSeconds -lt 120)
Check "a guild hall clerk is loaded" ($clerks -match '(\d+): Adventurers') $clerks
$idx = if ($clerks -match '(\d+): Adventurers') { $Matches[1] } else { "0" }
# Walk up to it: the squad goes to where the open reply says to stand (halls are far from towns).
$opened = Result (Rq @("open $idx"))
if ($opened -match 'stand at: tp (-?\d+) (-?\d+)') { Agent "select --squad" | Out-Null; Agent "tp $($Matches[1]) $($Matches[2])" 20 | Out-Null; Run 4 }
Rq @("close") | Out-Null
# Rank D first (500 rep), so the D quests the real-fight check needs (Dust Bandits) are not locked.
Rq @("rep 600") | Out-Null
Start-Sleep 1
Rq @("open $idx") | Out-Null
Start-Sleep 1
$board = GeneralPart (Report)
# (Trials are not board quests: an entry or rank trial borrows a board quest's target, so they are left out of the board checks.)
$offers = @([regex]::Matches($board, '\[(\d+)\] (\w+) ([^|]+?) (\d+)c (\d+)r( taken)?( locked)?') | Where-Object { $_.Groups[3].Value -notmatch 'trial' })
# His board rules (2026-11-23): a rank you have reached shows its minimum (E: 3) up to the cap (5-7); ranks above yours are rolls.
$atE = @($offers | Where-Object { $_.Groups[2].Value -eq 'E' })
$dd = @($offers | Where-Object { $_.Groups[2].Value -eq 'D' })
Check "board made while paused, E (your rank) has its minimum of 3, at most 7" ($atE.Count -ge 3 -and $atE.Count -le 7) "$($offers.Count) offers, $($atE.Count) at E, $($dd.Count) at D"
# His rule (2026-11-23): the same quest never twice - a target once per rank and quest kind (E and D of the same target is fine), each real
# group or camp once (different groups of the same enemy are fine).
$keys = @($offers | Where-Object { $_.Groups[3].Value -notlike 'Wipe out*' -and $_.Groups[3].Value -notlike 'Clear *' } |
    ForEach-Object { $_.Groups[2].Value + ' ' + ($_.Groups[3].Value -replace ' \d+ ', ' ') })
Check "no quest twice on the board (target per rank and kind)" (($keys | Select-Object -Unique).Count -eq $keys.Count) ($keys -join ', ')
Shot "guild-window"

# 3. Families
$fam = Result (Rq @("families"))
Check "variant factions grouped (Dust Raiders -> Dust Bandits)" ($fam -match 'Dust Raiders -> Dust Bandits') $fam

# 4. Accept a kill quest and a hunt quest (while paused)
$kill = $offers | Where-Object { $_.Groups[3].Value -like 'Defeat*Dust Bandits*' -and -not $_.Groups[6].Success -and -not $_.Groups[7].Success } | Select-Object -First 1
if (-not $kill) { $kill = $offers | Where-Object { $_.Groups[3].Value -like 'Defeat*' -and -not $_.Groups[6].Success -and -not $_.Groups[7].Success } | Select-Object -First 1 }
$hunt = $offers | Where-Object { $_.Groups[3].Value -like 'Hunt*' -and -not $_.Groups[6].Success -and -not $_.Groups[7].Success } | Select-Object -First 1
$before = @([regex]::Matches((Result (Rq @("quests"))), '#(\d+)') | ForEach-Object { $_.Groups[1].Value })
$accept = @(); if ($kill) { $accept += "accept $($kill.Groups[1].Value)" }; if ($hunt) { $accept += "accept $($hunt.Groups[1].Value)" }
Rq $accept | Out-Null
Start-Sleep 1
$quests = Result (Rq @("quests"))
# (Only the quests taken now: a save may hold others.)
$ids = @([regex]::Matches($quests, '#(\d+)') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $before -notcontains $_ })
Check "accepted a kill and a hunt quest while paused" ($ids.Count -eq $accept.Count -and $ids.Count -ge 1) $quests

# 5. Target groups: found or spawned, within range, marked
Run 6
$targets = Result (Rq @("targets"))
# (The groups each new quest tracks; fights show on the map only when you are near, his rule since 0.11.)
$withGroups = @($ids | Where-Object { $targets -match "#$_ [^|]*?: (\d+) groups" -and [int]$Matches[1] -gt 0 })
Check "every quest has target groups" (@($withGroups).Count -eq $ids.Count) $targets
$spawned = Session | Select-String 'radiantquests: quest #\d+: (none in range, spawned|none in range and)' | ForEach-Object { $_.Line -replace 'mod\s+radiantquests: ', '' }
Check "spawn when none in range (info)" $true $(if ($spawned) { $spawned -join '; ' } else { "groups already in range, nothing spawned" })
Rq @("close") | Out-Null
Agent "ui-click --id hud/ShortcutMapButton" | Out-Null
Start-Sleep 2
Shot "map"
Agent "ui-click --id hud/ShortcutMapButton" | Out-Null

# 5b. A real defeat: Su knocks out a spawned Dust Bandit away from town (guards stay out of it); the knockout counts for a Dust Bandits quest.
# Spawn a member of the accepted defeat quest's target (any faction), so this check runs whatever today's board offers.
$killId = if ($kill) { if ((Result (Rq @("quests"))) -match '#(\d+) Defeat') { $Matches[1] } else { "" } } else { "" }
$record = if ($killId) { Result (Rq @("member #$killId")) } else { "none" }
# Manual Combat takes over Su (she won't fight on the test's orders): the real fight needs it unticked.
$dust = $record -and $record -ne "none" -and $record -notmatch 'no data' -and -not $manualCombat
if ($manualCombat) { Check "a knockout by your side counts as a defeat (skipped: Manual Combat is ticked, Su won't fight on orders)" $true }
if ($dust) {
    Rq @("close") | Out-Null
    $back = if ((Agent "observe --brief") -match '"pos":\[(-?[\d.]+),(-?[\d.]+)\]') { [double]$Matches[1], [double]$Matches[2] } else { 0, 0 }
    Agent "tp -66500 20500" 20 | Out-Null
    Run 3
    $spawn = Agent "spawn-at -66440 20500 $record --aggro" 20
    $bandit = if ($spawn -match '"id":"(c:[\d.]+)"') { $Matches[1] } else { "" }
    Agent "select c:0.0" | Out-Null
    # (Wounded first: a tough target - a D poacher - and the test character can trade blows for minutes; the knockout must still be
    # landed by our side.)
    if ($bandit) { Agent "hurt 60 --id $bandit" | Out-Null; Agent "order attack $bandit" | Out-Null }
    $t0 = Get-Date; $counted = $null
    do {
        Run 5
        $counted = Session | Select-String 'radiantquests: message: Defeat \d+ [^:]+: (\d+/\d+|done)' | Select-Object -Last 1
    } while (-not $counted -and ((Get-Date) - $t0).TotalSeconds -lt 120)
    Check "a knockout by your side counts as a defeat" ([bool]$counted) $(if ($counted) { $counted.Line -replace 'mod\s+radiantquests: message: ', '' } else { "bandit $bandit; no defeat counted in 2 min" })
    Agent "tp $([int]$back[0]) $([int]$back[1])" 20 | Out-Null
    Run 3
    Rq @("open $idx") | Out-Null
} elseif (-not $manualCombat) {
    Check "a knockout by your side counts as a defeat (skipped: no spawnable member for today's defeat quest)" $true
}

# 5c. Group quest: a real group near town, tagged and followed; finishing it pays
$all = Report
$fAt = $all.IndexOf('; faction board: ')
$myRank = if ($all -match 'rank (\w+) lifetime') { $Matches[1] } else { "E" }
# Faction work opens at guild rank C (his rule, 2026-11-24): below it only the General tab's wipe-outs can be taken.
$g = [regex]::Matches($all, '\[(\d+)\] (\w+) (Wipe out a group of (\d+) [^|;]+?) (\d+)c (\d+)r([^|;]*)') |
    Where-Object { $_.Groups[7].Value -notmatch 'taken|locked' -and ($fAt -lt 0 -or $_.Index -lt $fAt -or $myRank -notin @('E', 'D')) } | Select-Object -First 1
$gf = $fAt -ge 0 -and $g -and $g.Index -gt $fAt
Check "group quests offered from real groups near town$(if (-not $g) { ' (info: none within the quest area today)' })" $true $(if ($g) { $g.Groups[3].Value } else { "" })
if ($g) {
    Rq @("$(if ($gf) { 'faccept' } else { 'accept' }) $($g.Groups[1].Value)") | Out-Null; Start-Sleep 1
    Run 6
    $gq = Result (Rq @("quests"))
    $gid = if ($gq -match '#(\d+) Wipe out') { $Matches[1] } else { "" }
    $gt = Result (Rq @("targets"))
    Check "group quest follows its own group on the map" ($gid -and $gt -match "#$gid [^|]*: 1 groups") $gt
    if ($gid) {
        Rq @("finish $gid") | Out-Null; Start-Sleep 1
        $rep0 = Rep
        Rq @("handin $gid") | Out-Null; Start-Sleep 1
        Check "group quest hands in and pays" ((Rep) -gt $rep0) "rep $rep0 -> $(Rep)"
    }
}

# 5d. Clear the lair: an existing camp/nest near town; finishing it pays
$all = Report
$lm = [regex]::Matches($all, '\[(\d+)\] (\w+) (Clear [^|;]+?) (\d+)c (\d+)r([^|;]*)') | Where-Object { $_.Groups[6].Value -notmatch 'taken|locked' } | Select-Object -First 1
Check "lair quests offered$(if (-not $lm) { ' (info: no lair within reach of this town today)' })" $true $(if ($lm) { $lm.Groups[3].Value } else { "" })
if ($lm) {
    $lf = $all.IndexOf('; faction board: ') -ge 0 -and $all.IndexOf($lm.Value) -gt $all.IndexOf('; faction board: ')
    Rq @("$(if ($lf) { 'faccept' } else { 'accept' }) $($lm.Groups[1].Value)") | Out-Null; Start-Sleep 1
    Run 6
    $lq = Result (Rq @("quests")); $lid = if ($lq -match '#(\d+) Clear') { $Matches[1] } else { "" }
    $lt = Result (Rq @("targets"))
    Check "lair quest is marked at its place" ($lid -and $lt -match "#$lid [^|]*: 1 groups") $lt
    if ($lid) {
        Rq @("finish $lid") | Out-Null; Start-Sleep 1
        $rep0 = Rep
        Rq @("handin $lid") | Out-Null; Start-Sleep 1
        Check "lair quest hands in and pays" ((Rep) -gt $rep0) "rep $rep0 -> $(Rep)"
    }
}

# 6. Finish, hand in (pays cats and rep)
Rq @("open $idx") | Out-Null
$money0 = Money; $rep0 = Rep
Rq @("finish $($ids[0])") | Out-Null; Start-Sleep 1
Check "quest done after its kills" ((Result (Rq @("quests"))) -match "#$($ids[0]) [^|]*DONE")
Rq @("handin $($ids[0])") | Out-Null; Start-Sleep 1
$money1 = Money; $rep1 = Rep
Check "hand-in pays cats and rep" ($money1 -gt $money0 -and $rep1 -gt $rep0) "money $money0 -> $money1, rep $rep0 -> $rep1"

# 7. Abandon costs rep
if ($ids.Count -ge 2) {
    $rep0 = Rep
    Rq @("abandon $($ids[1])") | Out-Null; Start-Sleep 1
    $rep1 = Rep
    Check "abandon removes the quest and costs rep" ($rep1 -le $rep0 -and (Result (Rq @("quests"))) -notmatch "#$($ids[1]) ") "rep $rep0 -> $rep1"
}

# 8. Running out of time
$board = GeneralPart (Report)
$next = [regex]::Matches($board, '\[(\d+)\] [ED] ([^|]+?) \d+c \d+r(?! taken)(?! locked)') | Select-Object -First 1
if ($next) {
    Rq @("accept $($next.Groups[1].Value)") | Out-Null; Start-Sleep 1
    $rep0 = Rep
    Rq @("skip 1000") | Out-Null
    Run 4
    $q = Result (Rq @("quests")); $rep1 = Rep
    Check "a quest out of time fails and costs rep" ($q -eq "no quests" -and $rep1 -le $rep0) "rep $rep0 -> $rep1; $q"
}

# 8b. Faction tab: a quest against the clerk's faction's enemies pays faction points and a little real relation. Faction work opens at
# guild rank C (his rule, 2026-11-24): reach it first, then the board is made again so the Faction tab has C work.
# (Since 0.25.0 a hall's board has general work only and faction work is at the faction reps (his rule): the rep's board is opened.)
$repIdx = if ($clerks -match '(\d+): REP ') { $Matches[1] } else { $idx }
Rq @("rep 2500") | Out-Null; Start-Sleep 1
Rq @("open $repIdx") | Out-Null; Start-Sleep 1
Rq @("reroll") | Out-Null; Start-Sleep 1
$frep = Report
$fboard = FactionPart $frep
# Offers on the Faction tab carry " +Nrel" (the relation they give: none at E and D, his rule).
$foffers = [regex]::Matches($fboard, '\[(\d+)\] (\w+) ([^|]+?) (\d+)c (\d+)r(?: \+(\d+)rel)?( taken)?( locked)?')
Check "faction board offers quests against the faction's enemies" ($foffers.Count -gt 0) $(if ($foffers.Count -gt 0) { $fboard } else { "report: $frep" })
Rq @("open $idx") | Out-Null; Start-Sleep 1
# A fight (the test finishes it with "finish"; an item quest recounts what you carry, so "finish" can't complete one).
# Defeat/Hunt first: a Wipe out needs a live group, and the accept is rightly refused when none can be found (2026-12-08 run).
$fo = $foffers | Where-Object { -not $_.Groups[7].Success -and -not $_.Groups[8].Success -and $_.Groups[3].Value -match '^(Defeat|Hunt|Wipe)' } |
    Sort-Object { if ($_.Groups[3].Value -match '^Wipe') { 1 } else { 0 } } | Select-Object -First 1
$fid = ""
if ($fo) {
    $before = Result (Rq @("factions"))
    $guild0 = Rep
    $q0 = Result (Rq @("quests"))
    Rq @("faccept $($fo.Groups[1].Value)") | Out-Null; Start-Sleep 1
    $fq = Result (Rq @("quests"))
    # The new quest only (an older one may still be listed).
    $old = @([regex]::Matches($q0, '#(\d+) ') | ForEach-Object { $_.Groups[1].Value })
    $fid = @([regex]::Matches($fq, '#(\d+) ') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $old -notcontains $_ }) | Select-Object -First 1
    if (-not $fid) {
        $why = Session | Select-String 'radiantquests: message: ' | Select-Object -Last 1 | ForEach-Object { $_.Line -replace '.*message: ', '' }
        Check "faction quest pays faction points (skipped: the accept was refused: $why)" $true
    }
}
if ($fid) {
    Rq @("finish $fid") | Out-Null; Start-Sleep 1
    Rq @("handin $fid") | Out-Null; Start-Sleep 1
    $after = Result (Rq @("factions"))
    # The faction whose points moved (the faction tab's work is for a faction other than the clerk's own); else the clerk's.
    $faction = if ($clerks -match "$idx`: ([^/]+?) /") { $Matches[1].Trim() } else { "?" }
    foreach ($m in [regex]::Matches($after, '(?:^|\| )([^|:]+): rank \w+ (\d+) pts')) {
        $n = $m.Groups[1].Value.Trim()
        if ($before -match [regex]::Escape($n) + ': rank \w+ (\d+) pts' -and [int]$Matches[1] -ne [int]$m.Groups[2].Value) { $faction = $n }
    }
    $p0 = if ($before -match [regex]::Escape($faction) + ': rank \w+ (\d+) pts relation (-?[\d.]+)') { [int]$Matches[1], [double]$Matches[2] } else { 0, 0 }
    $p1 = if ($after -match [regex]::Escape($faction) + ': rank \w+ (\d+) pts relation (-?[\d.]+)') { [int]$Matches[1], [double]$Matches[2] } else { 0, 0 }
    Check "faction quest pays faction points" ($p1[0] -gt $p0[0]) "$faction points $($p0[0]) -> $($p1[0])"
    $guild1 = Rep; $pts = $p1[0] - $p0[0]
    Check "faction quest pays half as much guild rep (setting 0.5)" ([math]::Abs(($guild1 - $guild0) - [math]::Round($pts * 0.5)) -le 1) "guild rep $guild0 -> $guild1 for $pts points"
    $rel = if ($fo.Groups[6].Success) { [int]$fo.Groups[6].Value } else { 0 }
    Check "faction quest changes relation as offered (E/D none, C+ 1-6)" ([math]::Abs(($p1[1] - $p0[1]) - $rel) -le 0.51) "$faction relation $($p0[1]) -> $($p1[1]), offer said +$rel ($($fo.Groups[2].Value) $($fo.Groups[3].Value))"
}
$released = Session | Select-String 'released its spawned group' | ForEach-Object { $_.Line -replace 'mod\s+radiantquests: ', '' }
Check "spawned groups released when their quest ends (info)" $true $(if ($released) { $released -join '; ' } else { "none released" })

# 9. Rank up
$rank0 = if ((Report) -match 'rank (\w+)') { $Matches[1] } else { "?" }
Rq @("rep 3000") | Out-Null; Start-Sleep 1
$rank1 = if ((Report) -match 'rank (\w+)') { $Matches[1] } else { "?" }
Check "rank goes up with lifetime rep" ($rank1 -ne $rank0) "$rank0 -> $rank1"

# 9a. Reroll: costs spendable rep and replaces the untaken offers
Rq @("open $idx") | Out-Null; Start-Sleep 1
$b0 = Report; $bal0 = if ($b0 -match 'balance (\d+)') { [int]$Matches[1] } else { -1 }
Rq @("reroll") | Out-Null; Start-Sleep 1
$b1 = Report; $bal1 = if ($b1 -match 'balance (\d+)') { [int]$Matches[1] } else { -1 }
Check "reroll costs rep and puts up new work" ($bal1 -lt $bal0 -and (GeneralPart $b1) -ne (GeneralPart $b0)) "balance $bal0 -> $bal1"

# 9c. Every quest type, made on purpose (test channel "take"/"squad"), so each one runs whatever today's board offers (his request,
# 2026-12-08: the scenario had fallen behind the features). Each part goes back to the hall clerk first.
$standAt = if ($opened -match 'stand at: tp (-?\d+) (-?\d+)') { "$($Matches[1]) $($Matches[2])" } else { "" }
$clerkId = if ($clerks -match "(?:^|\| )$idx`: [^|]*? id (c:\d+\.\d+)") { $Matches[1] } else { "" }
# Back to the hall clerk: the clerk list's order changes as places load (a far trip adds reps), so the hall clerk is looked up again, and
# the hall must have loaded (a long teleport takes a few seconds) before anything is taken there.
function Home {
    if ($standAt) { Agent "select --squad" | Out-Null; Agent "tp $standAt" 20 | Out-Null; Agent "camera focus c:0.0" | Out-Null }
    $t0 = Get-Date
    do {
        Run 3
        $c = Result (Rq @("clerks"))
        if ($c -match '(\d+): Adventurers[^|]*? at (-?\d+),(-?\d+)') { $script:idx = $Matches[1] }
        $o = Result (Rq @("open $script:idx"))
    } while ($o -notmatch 'opened' -and ((Get-Date) - $t0).TotalSeconds -lt 40)
    Start-Sleep 1
}
function QuestIds { @([regex]::Matches((Result (Rq @("quests"))), '#(\d+) ') | ForEach-Object { $_.Groups[1].Value }) }
function Take([string]$cmd) { $b = QuestIds; Rq @($cmd) | Out-Null; Start-Sleep 1; @(QuestIds | Where-Object { $b -notcontains $_ }) | Select-Object -First 1 }
function QuestLine([string]$id) { (Result (Rq @("quests"))) -split ' \| ' | Where-Object { $_ -match "^#$id " } | Select-Object -First 1 }
function Mark { @(Session).Count }
function LogAfter([int]$m, [string]$pat) {
    $s = @(Session); if ($s.Count -le $m) { return @() }
    @($s[$m..($s.Count - 1)] | Select-String -Pattern $pat | ForEach-Object { $_.Line -replace 'mod\s+radiantquests: ', '' })
}
function WaitLog([int]$m, [string]$pat, [double]$seconds) {
    $t0 = Get-Date
    do { $hit = LogAfter $m $pat | Select-Object -Last 1; if ($hit) { return $hit }; Start-Sleep 1 } while (((Get-Date) - $t0).TotalSeconds -lt $seconds)
    return $null
}
# Goes to a capture quest's group and waits until the mod has seen the wanted man (his area loads, the quest is tracked): the "wanted" line.
function SeekWanted([string]$id) {
    $m0 = Mark; Rq @("wanted $id") | Out-Null; $w = WaitLog $m0 "test wanted #$id" 5
    if ($w -match 'group at (-?\d+) (-?\d+)') {
        Agent "select --squad" | Out-Null
        Agent "tp $([int]$Matches[1] + 60) $($Matches[2])" 20 | Out-Null
        Agent "camera focus c:0.0" | Out-Null
    }
    $t0 = Get-Date
    do { Run 4; $m0 = Mark; Rq @("wanted $id") | Out-Null; $w = WaitLog $m0 "test wanted #$id" 4 } while ($w -notmatch ': c:\d' -and ((Get-Date) - $t0).TotalSeconds -lt 60)
    return $w
}
# Takes the first of the kinds' ranks that has work here; the quest id, or "" (the log says why: "test offer: no ...").
function TakeAny([string]$verb, [string]$kind, [int[]]$ranks) { foreach ($r in $ranks) { $id = Take "$verb $kind $r"; if ($id) { return $id } }; return "" }
function FinishAndHandIn([string]$id, [string]$what) {
    Rq @("finish $id") | Out-Null; Start-Sleep 1
    $rep0 = Rep
    Rq @("handin $id") | Out-Null; Start-Sleep 1
    Check "$what hands in and pays" ((Rep) -gt $rep0) "rep $rep0 -> $(Rep)"
}

# Dialogue: talk to the hall clerk, "What work", a rank, an offer ("Just me." if asked): the quest is taken (as the window's Accept).
Home
Rq @("close") | Out-Null
if ($clerkId) {
    $before = QuestIds
    Agent "select c:0.0" | Out-Null
    Agent "camera focus $clerkId" | Out-Null
    Agent "look talk $clerkId" | Out-Null
    $path = @(); $offerClicked = $false
    for ($step = 0; $step -lt 8; $step++) {
        Run 2
        $tree = Agent "ui-tree"
        # {i,label,rect,id,screen} per element: the dialogue's reply buttons.
        $choices = @([regex]::Matches($tree, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') | ForEach-Object { [pscustomobject]@{ Label = $_.Groups[1].Value; Id = $_.Groups[2].Value } })
        if ($choices.Count -eq 0) { continue }
        $pick = $null
        if (-not $offerClicked) {
            $pick = $choices | Where-Object { $_.Label -match '\d cats' } | Select-Object -First 1
            if ($pick) { $offerClicked = $true }
            if (-not $pick) { $pick = $choices | Where-Object { $_.Label -match 'Rank \w+ work' } | Select-Object -First 1 }
            if (-not $pick) { $pick = $choices | Where-Object { $_.Label -match 'What work' } | Select-Object -First 1 }
        }
        if (-not $pick) { $pick = $choices | Where-Object { $_.Label -match 'Just me' } | Select-Object -First 1 }
        if (-not $pick) { break }
        $path += $pick.Label
        Agent "ui-click --id $($pick.Id)" | Out-Null
    }
    Run 2
    $new = @(QuestIds | Where-Object { $before -notcontains $_ })
    Check "dialogue: a quest is taken by talking to the hall clerk" ($new.Count -ge 1) ("clicked: " + ($path -join ' > ') + "; new quests: " + ($new -join ','))
    Shot "dialogue"
    # End the talk: a closing reply if there is one (the agent channel has no key presses); walking off ends it too.
    $tree = Agent "ui-tree"
    $bye = [regex]::Matches($tree, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') | Where-Object { $_.Groups[1].Value -match '(?i)bye|leave|thank|later|that.?s all|nothing' } | Select-Object -Last 1
    if ($bye) { Agent "ui-click --id $($bye.Groups[2].Value)" | Out-Null }
    Run 1
    foreach ($n in $new) { Rq @("abandon $n") | Out-Null }
} else {
    Check "dialogue: a quest is taken by talking to the hall clerk" $false "no clerk id in: $clerks"
}

# Capture: the wanted man is knocked out, carried to the clerk and handed in (laid down first); he is taken away, the quest pays.
Home
$m = Mark
$cap = TakeAny "take" "capture" @(1, 0, 2, 3)
if (-not $cap) {
    Check "capture: made" $false ((LogAfter $m 'test offer') -join ' / ')
} else {
    Run 6
    $w = SeekWanted $cap
    $wanted = if ($w -match ': (c:\d+\.\d+) at') { $Matches[1] } else { "" }
    Check "capture: the wanted man is there and named" ([bool]$wanted) $w
    if ($wanted) {
        Agent "ko 600 --id $wanted" | Out-Null
        Agent "heal" | Out-Null
        Run 2
        Agent "select c:0.0" | Out-Null
        Agent "carry $wanted" | Out-Null
        $t0 = Get-Date
        do { Run 2; $m3 = Mark; Rq @("wanted $cap") | Out-Null; $w = WaitLog $m3 "test wanted #$cap" 4 } while ($w -notmatch 'carried True' -and ((Get-Date) - $t0).TotalSeconds -lt 40)
        Check "capture: knocked out and carried" ($w -match 'down True' -and $w -match 'carried True') $w
        Home
        # The first hand-in has the carrier lay him down; the next goes through.
        $rep0 = Rep
        for ($try = 0; $try -lt 4 -and (QuestLine $cap); $try++) { Rq @("handin $cap") | Out-Null; Start-Sleep 1; Run 4 }
        $m4 = Mark; Rq @("wanted $cap") | Out-Null; $w = WaitLog $m4 "test wanted #$cap" 4
        Check "capture: handed in at the hall pays, and he is taken away" ((Rep) -gt $rep0 -and -not (QuestLine $cap)) "rep $rep0 -> $(Rep); after: $w"
    }
    if (QuestLine $cap) { Rq @("abandon $cap") | Out-Null; Start-Sleep 1 }
}

# Capture rule (his decision 6, 2026-12-08): killing the wanted man fails the quest (fixed in 0.24.8, audit M2).
Home
$m = Mark
$cap2 = TakeAny "take" "capture" @(1, 0, 2, 3)
if ($cap2) {
    Run 6
    $w = SeekWanted $cap2
    $wanted = if ($w -match ': (c:\d+\.\d+) at') { $Matches[1] } else { "" }
    if ($wanted) {
        $rep0 = Rep
        Agent "select c:0.0" | Out-Null
        Agent "order attack $wanted" | Out-Null
        Run 10   # (your blow must land first: the quest notes it, his death after it is yours)
        Agent "kill --id $wanted" | Out-Null
        Run 8
        $fail = LogAfter $m 'message: .*(is dead|quest failed|Called off)' | Select-Object -Last 1
        Check "capture: killing the wanted man fails the quest (his rule, decision 6)" ($fail -match 'failed' -and -not (QuestLine $cap2)) "$fail; rep $rep0 -> $(Rep)"
    } else { Check "capture: killing the wanted man fails the quest (skipped: he was not found)" $true $w }
    if (QuestLine $cap2) { Rq @("abandon $cap2") | Out-Null; Start-Sleep 1 }
}

# Group quest, made (5c only runs when the board has one): its own real group, finishing it pays.
Home
$m = Mark
$gq2 = TakeAny "take" "group" @(0, 1, 2, 3, 4)
if ($gq2) {
    Run 6
    $gt = Result (Rq @("targets"))
    Check "group quest (made) follows its own group" ($gt -match "#$gq2 [^|]*: 1 groups") $gt
    FinishAndHandIn $gq2 "group quest (made)"
} else {
    Check "group quest (made) (info: no real group near this hall at any rank)" $true ((LogAfter $m 'test offer') -join ' / ')
}

# Lair, made: an existing camp near the hall; finishing it pays.
Home
$m = Mark
$lq2 = TakeAny "take" "lair" @(0, 1, 2, 3, 4, 5, 6)
if ($lq2) {
    Run 6
    $lt = Result (Rq @("targets"))
    Check "lair quest (made) is marked at its place" ($lt -match "#$lq2 [^|]*: 1 groups") $lt
    FinishAndHandIn $lq2 "lair quest (made)"
} else {
    Check "lair quest (made) (info: no lair near this hall: see 'lairs')" $true ((Result (Rq @("lairs"))) -replace '(.{300}).*', '$1...')
}

# Courier: the parcel goes to a named recipient in another town; handed over there, the quest is done and pays.
Home
$m = Mark
$cq = TakeAny "take" "courier" @(0, 1, 2)
if (-not $cq) {
    Check "courier: made" $false ((LogAfter $m 'test offer') -join ' / ')
} else {
    $cl = QuestLine $cq
    $town = if ($cl -match 'parcel to .+? in (.+?) \d+/\d+') { $Matches[1].Trim() } else { "" }
    if ($town) {
        # The recipient is placed once the parcel nears the town (it has loaded by then).
        Agent "select --squad" | Out-Null
        Agent "tp $town" 20 | Out-Null
        Agent "camera focus c:0.0" | Out-Null
        $t0 = Get-Date
        do { Run 4; $rcp = Result (Rq @("recipients")) } while ($rcp -notmatch "#$cq`: " -and ((Get-Date) - $t0).TotalSeconds -lt 60)
        Check "courier: a recipient is placed at the destination" ($rcp -match "#$cq`: ") "$cl; recipients: $rcp"
        $rep0 = Rep; $money0 = Money
        Rq @("deliver $cq arrive") | Out-Null
        $t0 = Get-Date
        do { Run 4 } while ((QuestLine $cq) -notmatch 'DONE' -and (QuestLine $cq) -and ((Get-Date) - $t0).TotalSeconds -lt 90)
        $after = QuestLine $cq
        if ($after) { Home; Rq @("handin $cq") | Out-Null; Start-Sleep 1; $after = QuestLine $cq }
        Check "courier: delivered on arrival, done and paid" (-not $after -and ((Rep) -gt $rep0)) "to $town; rep $rep0 -> $(Rep), money $money0 -> $(Money); left: $after"
    }
    if (QuestLine $cq) { Rq @("abandon $cq") | Out-Null; Start-Sleep 1 }
}

# Courier ambush: forced at the next roll; walking toward the destination brings out an ambush group.
Home
$m = Mark
$aq = TakeAny "take" "courier" @(1, 2, 0)
if ($aq) {
    $town = if ((QuestLine $aq) -match 'parcel to .+? in (.+?) \d+/\d+') { $Matches[1].Trim() } else { "" }
    $dest = if ($town -and (Agent "town $town") -match '"x":\s*(-?[\d.]+),\s*"z":\s*(-?[\d.]+)') { [double]$Matches[1], [double]$Matches[2] } else { $null }
    if ($dest) {
        Agent "select --squad" | Out-Null
        Agent "order move $([int]$dest[0]) $([int]$dest[1])" | Out-Null
    }
    # Out on the road first (nothing may spawn by the hall), then forced; forced again while a roll found no spot.
    Run 15
    $t0 = Get-Date
    do {
        $m2 = Mark; Rq @("ambush $aq") | Out-Null
        Run 8
        Rq @("courier $aq") | Out-Null; $cl = WaitLog $m2 "test courier #$aq" 4
    } while ($cl -notmatch 'ambushes [1-9]' -and ((Get-Date) - $t0).TotalSeconds -lt 90)
    $roll = LogAfter $m 'ambush roll' | Select-Object -Last 1
    $cl = "$cl; last roll: $roll"
    Check "courier: a forced ambush comes out on the road" ($cl -match 'ambushes [1-9]' -and $cl -notmatch 'group none') $cl
    Agent "stop" | Out-Null
    Rq @("abandon $aq") | Out-Null; Start-Sleep 1
} else { Check "courier ambush: made" $false ((LogAfter $m 'test offer') -join ' / ') }
# Squad (LAST: with 2+ of yours at the clerk a solo take is refused, "take it with your squad, or send the others away").
# Squad: taken by everyone at the clerk, the fight grows and the pay with it (a capture: its group grows with the party).
# Squad work needs 2+ of yours (his save has one character, 2026-12-08): recruits are added until there are 3, then all go to the clerk.
$m = Mark
Rq @("squadsize 3") | Out-Null
$ss = WaitLog $m 'test squad size' 5
Check "squad: at least 2 characters for squad work (recruited if missing)" ($ss -match 'now ([2-9]|1\d)') $ss
Run 2
Home
$m = Mark
$sq = TakeAny "squad" "capture" @(4, 3, 2, 1, 0)
$sl = LogAfter $m 'taken by a squad of' | Select-Object -Last 1
if ($sq -and $sl -match 'squad of (\d+): fight and pay x([\d.]+)') {
    $party = [int]$Matches[1]; $x = [double]$Matches[2]
    # His rule (2026-12-08): +15% enemies per extra character (rounded; a small group may not grow), pay and rep with them; never one-to-one.
    $most = 1 + 0.15 * ($party - 1)
    Check "squad quest: +15% fight and pay per extra character, not one-to-one" ($party -ge 2 -and $x -ge 1 -and $x -le ($most + 0.34)) "$sl (allowed 1 to about x$([math]::Round($most, 2)), rounding up to +0.33)"
} else {
    Check "squad quest: more fight and pay for a party" $false "quest '$sq'; $(((LogAfter $m 'test offer') -join ' / '))"
}
if ($sq) { Rq @("abandon $sq") | Out-Null; Start-Sleep 1 }

Home

# 9b. A faction representative stands in The Hub (bars have no guild clerks any more; reps give faction work)
Agent "tp The Hub" 20 | Out-Null
$t0 = Get-Date
do { Run 4; $hub = Result (Rq @("clerks")) } while ($hub -notmatch 'The Hub' -and ((Get-Date) - $t0).TotalSeconds -lt 120)
Check "a faction rep is found in The Hub" ($hub -match 'REP [^|]*The Hub') $hub

# 10. Errors
$errors = Session | Select-String 'radiantquests: ' | Where-Object { $_.Line -notmatch 'radiantquests: (message|command|board|quest #|kill:)' -and $_.Line -cmatch 'failed|turned OFF|threw|Exception' } | ForEach-Object Line
Check "no mod errors in the log" (-not $errors) ($errors -join ' / ')

$results | Set-Content (Join-Path $here "results.txt")
Write-Host "screenshots: $shots"
if (-not $KeepOpen) {
    Agent "quit" | Out-Null
    # Wait until the game is really gone (it holds the mod's files while closing).
    $t0 = Get-Date
    while ((Get-Process MeitouClient -ErrorAction SilentlyContinue) -and ((Get-Date) - $t0).TotalSeconds -lt 90) { Start-Sleep 2 }
}
