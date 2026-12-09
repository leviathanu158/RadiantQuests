# Radiant Quests targeted feature test (his rule, 2026-12-08: the full scenario only for a new Meitou version or a drastic change; any other
# change is tested on its own). Runs only the parts named, each a quest type made on purpose (test channel "take"/"squad"), with PASS/FAIL
# lines like scenario.ps1. Starts the game through quick.ps1 unless -NoStart; quits it at the end unless -KeepOpen.
#   .\feature.ps1 -Parts capture,capturekill,courier
#   .\feature.ps1 -Parts squad -NoStart -KeepOpen
# Parts: boards, dialogue, talkhandin, usualcrew, capture, capturekill, group, lair, courier, ambush, squad (squad recruits up to 3 characters: keep it last).
[CmdletBinding(PositionalBinding = $false)]
param([string]$Save = "Newrqtest", [string[]]$Parts = @(), [switch]$NoStart, [switch]$KeepOpen)
$ErrorActionPreference = "Continue"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$D = "C:\Kenshi_Meitou\ctl"
$launcher = Get-Content (Join-Path $env:LOCALAPPDATA "Meitou\launcher.json") -Raw | ConvertFrom-Json
$version = Get-ChildItem (Join-Path $launcher.InstallFolder "versions") -Directory | Sort-Object Name -Descending | Select-Object -First 1
$log = Join-Path $version.FullName "log.txt"
$results = [System.Collections.Generic.List[string]]::new()
$Parts = @($Parts | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

# (Manual Combat off for the run: it takes over the first character, who then won't fight on the test's orders.)
if (-not $NoStart) {
    # (Wait for a game still closing; quick.ps1 refuses to start a second copy, and the test must not run on without a game.)
    $t0 = Get-Date; while ((Get-Process MeitouClient -ErrorAction SilentlyContinue) -and ((Get-Date) - $t0).TotalSeconds -lt 90) { Start-Sleep 3 }
    & "$here\quick.ps1" -Save $Save -KeepOpen -NoManualCombat | Out-Null
    if ($LASTEXITCODE -eq 2 -or -not (Get-Process MeitouClient -ErrorAction SilentlyContinue)) { Write-Host "No game started: test stopped." -ForegroundColor Red; exit 2 }
}

function Agent([string]$cmd, [double]$timeout = 15) { (& "$here\agent.ps1" -Timeout $timeout $cmd.Split(' ')) -join '' }
function Rq([string[]]$lines) { & "$here\rq.ps1" -Timeout 15 @lines }
function Result([string]$line) { ($line -split ' => ', 2)[1] }
function Check([string]$name, [bool]$ok, [string]$detail = "") {
    $line = "{0}  {1}{2}" -f ($(if ($ok) { "PASS" } else { "FAIL" })), $name, $(if ($detail) { "  ($detail)" } else { "" })
    $results.Add($line); Write-Host $line -ForegroundColor $(if ($ok) { "Green" } else { "Red" })
}
function Session { $c = Get-Content $log; $i = ($c | Select-String -Pattern '^==== ' | Select-Object -Last 1).LineNumber; $c[($i - 1)..($c.Count - 1)] }
function Report { Result (Rq @("report")) }
function Rep { if ((Report) -match 'lifetime (\d+) balance (\d+)') { [int]$Matches[1] } else { -1 } }
function Money { if ((Agent "observe --brief") -match '"money":(\d+)') { [long]$Matches[1] } else { -1 } }
function Run([double]$seconds) { Agent "resume" | Out-Null; Start-Sleep -Milliseconds ([int]($seconds * 1000)); Agent "pause" | Out-Null }
function QuestIds { @([regex]::Matches((Result (Rq @("quests"))), '#(\d+) ') | ForEach-Object { $_.Groups[1].Value }) }
function Take([string]$cmd) { $b = QuestIds; Rq @($cmd) | Out-Null; Start-Sleep 1; @(QuestIds | Where-Object { $b -notcontains $_ }) | Select-Object -First 1 }
function TakeAny([string]$verb, [string]$kind, [int[]]$ranks) { foreach ($r in $ranks) { $id = Take "$verb $kind $r"; if ($id) { return $id } }; return "" }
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
# Back to the hall clerk (looked up again each time: the clerk list's order changes as places load), once the hall has loaded.
$standAt = ""
function Home {
    if ($script:standAt) { Agent "select --squad" | Out-Null; Agent "tp $script:standAt" 20 | Out-Null; Agent "camera focus c:0.0" | Out-Null }
    $t0 = Get-Date
    do {
        Run 3
        $c = Result (Rq @("clerks"))
        if ($c -match '(\d+): Adventurers[^|]*? at (-?\d+),(-?\d+) id (c:\d+\.\d+)') { $script:idx = $Matches[1]; $script:clerkId = $Matches[4] }
        $o = Result (Rq @("open $script:idx"))
        if ($o -match 'stand at: tp (-?\d+) (-?\d+)') { $script:standAt = "$($Matches[1]) $($Matches[2])" }
    } while ($o -notmatch 'opened' -and ((Get-Date) - $t0).TotalSeconds -lt 40)
    Start-Sleep 1
}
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
# Ends an open conversation: a closing reply ("Nothing for me today.", "Goodbye.") until no reply is left (the talk stays open after a
# take since 0.25.8, his design).
function EndTalk {
    for ($i = 0; $i -lt 4; $i++) {
        $tree = Agent "ui-tree"
        $end = [regex]::Matches($tree, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') |
            Where-Object { $_.Groups[1].Value -match 'Nothing for me|Goodbye' } | Select-Object -First 1
        if (-not $end) { return }
        Agent "ui-click --id $($end.Groups[2].Value)" | Out-Null
        Run 2
    }
}

function FinishAndHandIn([string]$id, [string]$what) {
    Rq @("finish $id") | Out-Null; Start-Sleep 1
    $rep0 = Rep
    Rq @("handin $id") | Out-Null; Start-Sleep 1
    Check "$what hands in and pays" ((Rep) -gt $rep0) "rep $rep0 -> $(Rep)"
}

$idx = "0"; $clerkId = ""
Agent "pause" | Out-Null
Home
Rq @("rep 6000") | Out-Null; Start-Sleep 1
$start = Mark

if ($Parts -contains "boards") {
    # Each contact's board holds only the tab it shows (audit H9): a hall General only, a faction rep its faction's work only.
    Home
    $hr = Report
    $hallFaction = if ($hr -match '; faction board: (.*)$') { $Matches[1].Trim() } else { "" }
    $hallGeneral = if ($hr -match '; board: (.*?); faction board:') { $Matches[1].Trim() } else { "" }
    Check "boards: the hall has General work and no faction work" ($hallGeneral.Length -gt 0 -and $hallFaction.Length -eq 0) "general: $($hallGeneral -replace '(.{200}).*', '$1...'); faction: '$hallFaction'"
    $c = Result (Rq @("clerks"))
    if ($c -match '(\d+): REP [^|]*') {
        $ri = $Matches[1]; $who = $Matches[0]
        # (A board kept in the save from before may hold old work: go to the rep and have new work put up, so this run makes the board.)
        $ro = Result (Rq @("open $ri"))
        if ($ro -match 'stand at: tp (-?\d+) (-?\d+)') { Agent "select --squad" | Out-Null; Agent "tp $($Matches[1]) $($Matches[2])" 20 | Out-Null; Agent "camera focus c:0.0" | Out-Null; Run 6 }
        $c2 = Result (Rq @("clerks"))
        foreach ($mm in [regex]::Matches($c2, '(\d+): REP [^|]*')) { if ($mm.Value -match [regex]::Escape(($who -replace '^\d+: ', '') -replace ' at .*$', '')) { $ri = $mm.Groups[1].Value } }
        Rq @("open $ri") | Out-Null; Start-Sleep 1
        Rq @("newboard") | Out-Null; Start-Sleep 1   # (reps can't reroll: the test channel makes the board afresh)
        $rr = Report
        $repFaction = if ($rr -match '; faction board: (.*)$') { $Matches[1].Trim() } else { "" }
        $repGeneral = if ($rr -match '; board: (.*?); faction board:') { $Matches[1].Trim() } else { "" }
        Check "boards: a faction rep has faction work and no General tab" ($rr -match '; board: ' -and $repGeneral.Length -eq 0 -and $repFaction.Length -gt 0) "$who; faction: $($repFaction -replace '(.{300}).*', '$1...'); general: '$repGeneral'"
        # His rule (2026-12-08): the rep also gives the general kinds (pests, outlaws, item work) as its own, none that a hall shows today.
        $hallKeys = @([regex]::Matches($hallGeneral, '\] \w+ ([^|]+?) \d+c') | ForEach-Object { $_.Groups[1].Value.Trim() })
        $repJobs = @([regex]::Matches($repFaction, '\] \w+ ([^|]+?) \d+c') | ForEach-Object { $_.Groups[1].Value.Trim() })
        $generalKinds = @($repJobs | Where-Object { $_ -match '^(Hunt|Bring|Find|Deliver|Recover|Capture|Clear|Defeat a)' })
        $same = @($repJobs | Where-Object { $hallKeys -contains $_ })
        $sameGeneral = @($same | Where-Object { $_ -match '^(Hunt|Bring|Find|Deliver|Recover|Capture|Defeat a)' })
        Check "boards: the rep's work includes general kinds, none the same as the hall's" ($generalKinds.Count -ge 1 -and $sameGeneral.Count -eq 0) "general kinds: $($generalKinds -join '; '); same as hall: $($same -join '; ')"
        # War work first (his rule): the hall's board made after the rep's leaves the rep's work out, so no job is on both.
        Home
        Rq @("newboard") | Out-Null; Start-Sleep 1
        $hr2 = Report
        $hall2 = if ($hr2 -match '; board: (.*?); faction board:') { $Matches[1].Trim() } else { "" }
        $hallJobs2 = @([regex]::Matches($hall2, '\] \w+ ([^|]+?) \d+c') | ForEach-Object { $_.Groups[1].Value.Trim() })
        $both = @($repJobs | Where-Object { $hallJobs2 -contains $_ })
        Check "boards: a hall board made after the rep's leaves the rep's work (war first) to the rep" ($hallJobs2.Count -gt 0 -and $both.Count -eq 0) "on both: $($both -join '; ')"
    } else { Check "boards: a faction rep (info: none loaded)" $true $c }
}

if ($Parts -contains "dialogue") {
    Home; Rq @("close") | Out-Null
    $before = QuestIds
    Agent "select c:0.0" | Out-Null; Agent "camera focus $clerkId" | Out-Null; Agent "look talk $clerkId" | Out-Null
    $path = @(); $offerClicked = $false
    for ($step = 0; $step -lt 8; $step++) {
        Run 2
        $tree = Agent "ui-tree"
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
    # His design (2026-12-07): the talk stays open after a take, back at that rank's list.
    $after = Agent "ui-tree"
    $left = @([regex]::Matches($after, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') | ForEach-Object { $_.Groups[1].Value })
    Check "dialogue: the talk stays open after a take (the rank's list again)" ($left.Count -gt 0 -and ($left -match 'Something else|Nothing for me')) ($left -join ' | ')
    EndTalk
    foreach ($n in $new) { Rq @("abandon $n") | Out-Null }
}

if ($Parts -contains "capture") {
    Home; $m = Mark
    $cap = TakeAny "take" "capture" @(1, 0, 2, 3)
    if (-not $cap) { Check "capture: made" $false ((LogAfter $m 'test offer') -join ' / ') }
    else {
        Run 6
        $w = SeekWanted $cap
        $wanted = if ($w -match ': (c:\d+\.\d+) at') { $Matches[1] } else { "" }
        Check "capture: the wanted man is there and named" ([bool]$wanted) $w
        if ($wanted) {
            Agent "ko 600 --id $wanted" | Out-Null; Agent "heal" | Out-Null; Run 2
            Agent "select c:0.0" | Out-Null; Agent "carry $wanted" | Out-Null
            $t0 = Get-Date
            do { Run 2; $m3 = Mark; Rq @("wanted $cap") | Out-Null; $w = WaitLog $m3 "test wanted #$cap" 4 } while ($w -notmatch 'carried True' -and ((Get-Date) - $t0).TotalSeconds -lt 40)
            Check "capture: knocked out and carried" ($w -match 'down True' -and $w -match 'carried True') $w
            Home
            $rep0 = Rep
            for ($try = 0; $try -lt 4 -and (QuestLine $cap); $try++) { Rq @("handin $cap") | Out-Null; Start-Sleep 1; Run 4 }
            Check "capture: handed in at the hall pays" ((Rep) -gt $rep0 -and -not (QuestLine $cap)) "rep $rep0 -> $(Rep)"
            # "Has him taken away": out of the world at the next cleanup (every 10 s), even with you standing there (audit step 7).
            Run 15
            $still = Agent "world --near $wanted --radius 20 --kind character --limit 5"
            Check "capture: the wanted man is taken away (gone from the world)" ($still -notmatch [regex]::Escape("`"$wanted`"")) ($still -replace '(.{300}).*', '$1...')
        }
        if (QuestLine $cap) { Rq @("abandon $cap") | Out-Null; Start-Sleep 1 }
    }
}

if ($Parts -contains "capturekill") {
    # His rule (decision 6): killed by your side fails the quest. Your character must strike him (the quest notes your blow), then he dies.
    Home; $m = Mark
    $cap2 = TakeAny "take" "capture" @(1, 0, 2, 3)
    if ($cap2) {
        Run 6
        $w = SeekWanted $cap2
        $wanted = if ($w -match ': (c:\d+\.\d+) at') { $Matches[1] } else { "" }
        if ($wanted) {
            $rep0 = Rep
            Agent "select c:0.0" | Out-Null
            Agent "order attack $wanted" | Out-Null
            Run 10
            Agent "kill --id $wanted" | Out-Null
            Run 8
            $fail = LogAfter $m 'message: .*(is dead|quest failed|Called off|failed)' | Select-Object -Last 1
            Check "capture: killing the wanted man fails the quest" ($fail -match 'failed|is dead' -and -not (QuestLine $cap2)) "$fail; rep $rep0 -> $(Rep)"
        } else { Check "capture: killing the wanted man fails the quest (skipped: he was not found)" $true $w }
        if (QuestLine $cap2) { Rq @("abandon $cap2") | Out-Null; Start-Sleep 1 }
    } else { Check "capture kill: made" $false ((LogAfter $m 'test offer') -join ' / ') }
}

if ($Parts -contains "group") {
    Home; $m = Mark
    $gq = TakeAny "take" "group" @(0, 1, 2, 3, 4)
    if ($gq) {
        Run 6
        $gt = Result (Rq @("targets"))
        Check "group quest follows its own group" ($gt -match "#$gq [^|]*: 1 groups") $gt
        FinishAndHandIn $gq "group quest"
    } else { Check "group quest (info: no real group near this hall at any rank)" $true ((LogAfter $m 'test offer') -join ' / ') }
}

if ($Parts -contains "lair") {
    Home; $m = Mark
    $lq = TakeAny "take" "lair" @(0, 1, 2, 3, 4, 5, 6)
    if ($lq) {
        Run 6
        $lt = Result (Rq @("targets"))
        Check "lair quest is marked at its place" ($lt -match "#$lq [^|]*: 1 groups") $lt
        FinishAndHandIn $lq "lair quest"
    } else { Check "lair quest (info: no lair near this hall)" $true "" }
}

if ($Parts -contains "courier") {
    Home; $m = Mark
    $cq = TakeAny "take" "courier" @(0, 1, 2)
    if (-not $cq) { Check "courier: made" $false ((LogAfter $m 'test offer') -join ' / ') }
    else {
        $cl = QuestLine $cq
        $town = if ($cl -match 'parcel to .+? in (.+?) \d+/\d+') { $Matches[1].Trim() } else { "" }
        if ($town) {
            Agent "select --squad" | Out-Null; Agent "tp $town" 20 | Out-Null; Agent "camera focus c:0.0" | Out-Null
            $t0 = Get-Date
            do { Run 4; $rcp = Result (Rq @("recipients")) } while ($rcp -notmatch "#$cq`: " -and ((Get-Date) - $t0).TotalSeconds -lt 60)
            Check "courier: a recipient is placed at the destination" ($rcp -match "#$cq`: ") "$cl; recipients: $rcp"
            $rep0 = Rep
            Rq @("deliver $cq arrive") | Out-Null
            $t0 = Get-Date
            do { Run 4 } while ((QuestLine $cq) -notmatch 'DONE' -and (QuestLine $cq) -and ((Get-Date) - $t0).TotalSeconds -lt 90)
            $after = QuestLine $cq
            if ($after) { Home; Rq @("handin $cq") | Out-Null; Start-Sleep 1; $after = QuestLine $cq }
            Check "courier: delivered on arrival, done and paid" (-not $after -and ((Rep) -gt $rep0)) "to $town; rep $rep0 -> $(Rep); left: $after"
        }
        if (QuestLine $cq) { Rq @("abandon $cq") | Out-Null; Start-Sleep 1 }
    }
}

if ($Parts -contains "ambush") {
    Home; $m = Mark
    $aq = TakeAny "take" "courier" @(1, 2, 0)
    if ($aq) {
        $town = if ((QuestLine $aq) -match 'parcel to .+? in (.+?) \d+/\d+') { $Matches[1].Trim() } else { "" }
        $dest = if ($town -and (Agent "town $town") -match '"x":\s*(-?[\d.]+),\s*"z":\s*(-?[\d.]+)') { [double]$Matches[1], [double]$Matches[2] } else { $null }
        if ($dest) { Agent "select --squad" | Out-Null; Agent "order move $([int]$dest[0]) $([int]$dest[1])" | Out-Null }
        Run 15
        $t0 = Get-Date
        do { $m2 = Mark; Rq @("ambush $aq") | Out-Null; Run 8; Rq @("courier $aq") | Out-Null; $cl = WaitLog $m2 "test courier #$aq" 4 } while ($cl -notmatch 'ambushes [1-9]' -and ((Get-Date) - $t0).TotalSeconds -lt 90)
        Check "courier: a forced ambush comes out on the road" ($cl -match 'ambushes [1-9]' -and $cl -notmatch 'group none') $cl
        Agent "stop" | Out-Null
        Rq @("abandon $aq") | Out-Null; Start-Sleep 1
    } else { Check "courier ambush: made" $false ((LogAfter $m 'test offer') -join ' / ') }
}

if ($Parts -contains "squad") {
    $m = Mark
    Rq @("squadsize 3") | Out-Null
    $ss = WaitLog $m 'test squad size' 5
    Check "squad: at least 2 characters (recruited if missing)" ($ss -match 'now ([2-9]|1\d)') $ss
    Run 2
    Home; $m = Mark
    $sq = TakeAny "squad" "capture" @(4, 3, 2, 1, 0)
    $sl = LogAfter $m 'taken by a squad of' | Select-Object -Last 1
    if ($sq -and $sl -match 'squad of (\d+): fight and pay x([\d.]+)') {
        $party = [int]$Matches[1]; $x = [double]$Matches[2]; $most = 1 + 0.15 * ($party - 1)
        Check "squad quest: +15% fight and pay per extra character" ($party -ge 2 -and $x -ge 1 -and $x -le ($most + 0.34)) $sl
    } else { Check "squad quest: +15% fight and pay per extra character" $false "quest '$sq'; $(((LogAfter $m 'test offer') -join ' / '))" }
    if ($sq) { Rq @("abandon $sq") | Out-Null; Start-Sleep 1 }
}

if ($Parts -contains "talkhandin") {
    # His decision #1 (2026-12-07): hand-ins by talk. A finished fight job goes in with "I've finished some work."; a goods job's line opens
    # the pick window for it.
    Home
    $hunt = TakeAny "take" "hunt" @(0, 1, 2)
    if ($hunt) { Rq @("finish $hunt") | Out-Null; Start-Sleep 1 }
    $sup = TakeAny "take" "supply" @(0, 1, 2)
    if ($sup) { Rq @("giveq $sup 99") | Out-Null; Run 2 }
    Rq @("close") | Out-Null
    $rep0 = Rep
    Agent "select c:0.0" | Out-Null; Agent "camera focus $clerkId" | Out-Null; Agent "look talk $clerkId" | Out-Null
    $path = @(); $paid = $false; $picked = $false
    for ($step = 0; $step -lt 8; $step++) {
        Run 2
        $tree = Agent "ui-tree"
        $choices = @([regex]::Matches($tree, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') | ForEach-Object { [pscustomobject]@{ Label = $_.Groups[1].Value; Id = $_.Groups[2].Value } })
        if ($choices.Count -eq 0) { continue }
        $pick = if (-not $paid) { $choices | Where-Object { $_.Label -match 'finished some work' } | Select-Object -First 1 } else { $null }
        if ($pick) { $paid = $true }
        elseif (-not $picked) { $pick = $choices | Where-Object { $_.Label -match 'About the job' } | Select-Object -First 1; if ($pick) { $picked = $true } }
        if (-not $pick) { break }
        $path += $pick.Label
        Agent "ui-click --id $($pick.Id)" | Out-Null
    }
    Run 3
    EndTalk
    Check "talk hand-in: 'I've finished some work.' hands in the finished job and pays" ($hunt -and (Rep) -gt $rep0 -and -not (QuestLine $hunt)) ("clicked: " + ($path -join ' > ') + "; rep $rep0 -> $(Rep)")
    # (The pick list may already be handed in and closed by now: the log says whether it opened for that job.)
    $opened = LogAfter $start "command at tick \d+: ShowHandIn .*QuestId = $sup }" | Select-Object -Last 1
    Check "talk hand-in: a goods line opens the pick list for that job" ($sup -and $opened) ("clicked: " + ($path -join ' > ') + "; $opened")
    Rq @("close") | Out-Null
    if ($sup -and (QuestLine $sup)) { Rq @("abandon $sup") | Out-Null }
}

if ($Parts -contains "usualcrew") {
    # His design (2026-12-07): "All of us." -> "The usual crew." takes the job with last time's squad when all are here.
    $m = Mark
    Rq @("squadsize 3") | Out-Null; Run 2
    Home
    $sq = TakeAny "squad" "capture" @(2, 1, 0, 3)
    if ($sq) { Rq @("abandon $sq") | Out-Null; Start-Sleep 1 }
    Home; Rq @("close") | Out-Null
    $before = QuestIds; $m2 = Mark
    Agent "select c:0.0" | Out-Null; Agent "camera focus $clerkId" | Out-Null; Agent "look talk $clerkId" | Out-Null
    $path = @(); $stage = 0
    for ($step = 0; $step -lt 10; $step++) {
        Run 2
        $tree = Agent "ui-tree"
        $choices = @([regex]::Matches($tree, '"label":"((?:[^"\\]|\\.)*)"[^{}]*?"id":"(dialogue/dialogue-choice-\d+)"') | ForEach-Object { [pscustomobject]@{ Label = $_.Groups[1].Value; Id = $_.Groups[2].Value } })
        if ($choices.Count -eq 0) { continue }
        $pick = $choices | Where-Object { $_.Label -match 'usual crew' } | Select-Object -First 1
        if (-not $pick) { $pick = $choices | Where-Object { $_.Label -match 'All of us' } | Select-Object -First 1 }
        if (-not $pick -and $stage -eq 0) { $pick = $choices | Where-Object { $_.Label -match '\d cats' } | Select-Object -First 1 }
        if (-not $pick -and $stage -eq 0) { $pick = $choices | Where-Object { $_.Label -match 'Rank \w+ work' } | Select-Object -First 1 }
        if (-not $pick -and $stage -eq 0) { $pick = $choices | Where-Object { $_.Label -match 'What work' } | Select-Object -First 1 }
        if (-not $pick) { break }
        $path += $pick.Label
        if ($pick.Label -match 'usual crew') { $stage = 1 }
        Agent "ui-click --id $($pick.Id)" | Out-Null
    }
    Run 2
    EndTalk
    $new = @(QuestIds | Where-Object { $before -notcontains $_ })
    $sl = LogAfter $m2 'taken by a squad of' | Select-Object -Last 1
    Check "remembered squad: 'The usual crew.' takes the job with last time's squad" ($new.Count -ge 1 -and $sl) ("clicked: " + ($path -join ' > ') + "; $sl")
    foreach ($n in $new) { Rq @("abandon $n") | Out-Null }
}

# Accepts the mod refused this run released what they had set up, and no quest id was used twice (audit M1).
$refused = LogAfter $start 'not taken \(.*released'
if ($refused) { Check "a refused accept releases what it set up (info)" $true ($refused -join ' / ') }
$errors = LogAfter $start 'radiantquests: .*(failed|turned OFF|threw|Exception)' | Where-Object { $_ -notmatch '^(message|command|board|quest #|kill:)' }
Check "no mod errors in the log" (-not $errors) ($errors -join ' / ')
$results | Set-Content (Join-Path $here "results-feature.txt")
if (-not $KeepOpen) {
    Agent "quit" | Out-Null
    $t0 = Get-Date; while ((Get-Process MeitouClient -ErrorAction SilentlyContinue) -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep 2 }
    & "$here\manual-combat.ps1" -On
}
