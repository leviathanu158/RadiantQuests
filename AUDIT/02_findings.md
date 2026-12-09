# Radiant Quests: audit findings (2026-12-07, version 0.24.5, Meitou 0.27.1)

Read-only audit; no code was changed. Five reviewers each read one area in full against the Meitou 0.27.1 source. I then re-checked the
most serious claims by hand: those are marked **[checked]**.

**Confidence:**
- **VERIFIED**: the path was traced in the code.
- **LIKELY**: traced, but it depends on a game behaviour nobody has tested.
- **SUSPECTED**: plausible, not proven.

Line numbers are as of commit abdb763.

## Progress

**0.24.6 (2026-12-08): plan steps 1-3 done** (they needed no decisions; his go: "Go ahead and continue"). Line numbers below are
from before these fixes.
- Step 1, save safety: C1 (a save that can't be read is kept byte for byte and written back on every save; a notice tells the player;
  the list mends run before the migration; a format number, and data from a newer mod version is treated the same way), C2 (a missing
  deadline means none; NaN/Infinity read and written safely). This follows the first option of decision 2; it can change if he picks
  the other.
- Step 2, containment: H4 (each quest tracked in its own try/catch, a quest that fails 3 times is left alone with a notice; Publish,
  Ready, the hit/death/trade observers, Catalog.Build and the late hall pass are wrapped), H3/M28 (per-part log throttle with the full
  exception; Guard logs the stack too; a Towns area split off from Groups; while Groups is off quests are neither paid nor expired, with a notice),
  M23 (each window drawn in its own try/catch; a failing one closes, the rest stay).
- Step 3, money and rewards: H1 (hall store, crates, rewards and hand-ins use the hall's own reach; a failed give refunds the rep), H8
  (Hand in button shows for a partial goods delivery), M4 (a defeat never lowers a deadline, so a bought day stays), M16 (only live
  reservations count), M17 ("took it" only when a quest was really made), M18 (one pay calculation for the window, the dialogue and the
  payout), M24 (items that match but can't go are red in the inventory, hover says why), M27 (cancelling the pick window closes the
  sim's list).
- Tested: scenario 22/22 PASS on Newrqtest (faction pay skipped that day), mod-check PASS. The UI parts (red cells, dialogue pay) are
  his to check by eye.

**0.24.8 (2026-12-08): plan step 4 done** (his go: "Start step 4").
- M1: the quest id is used up before a type sets the quest up; a refused set-up is released by the type's own End (tags, spawns,
  items) and logged "not taken ... released". The dialogue's "took it" checks for the quest itself (not the id counter).
- M2: your blow on the wanted man is noted (Quest.WantedHit); his death within the defeat window (2 min) after it FAILS the quest
  (his decision 6). M3: jailed soon after your side carried him (Quest.WantedCarried) = turned in by you (fails); jailed by others =
  called off, no penalty.
- H6: the courier's last failsafe (no recipient, no keeper) latches done once the parcel reached the town. M10: a courier whose
  destination turned hostile to you is called off.
- H7: SiteInfo.TownId and OwnerOf read the version in place now (Replacement), so takeovers/replacements show. A quest saved on a camp
  that was already replaced is called off once (correct: it is another camp now).
- M5: a real group that lost people since the board was made is fitted to who still stands (count and pay). M14: a real herd that
  can't be tagged brings in only what the quest asks for.
- M9: quest items are also found in containers (fixtures, machine storage), after the ground: marked, never "lost".
- M11: faction work whose faction left the game is called off; if its town is no longer the faction's, any rep of it takes the hand-in.
  M12: if the guild itself turns hostile to you, its general work is called off (no penalty, notice). M13: a quest of a kind removed in
  an update is called off once, its groups and items released.
- M15: a quest's own camp (Clear, Recover) and its own people are not counted as extra danger.
- Next: step 5 (boards: H9, M6, M7, M8). All 8 decisions are answered (below).

**0.24.9 (2026-12-08): plan step 5 done.** Tested: feature.ps1 -Parts boards (all PASS), lair, group; mod-check PASS.
- H9: a hall's board makes only General work, a faction rep's board only that faction's work (no 60/40 split onto a hidden tab).
  His rule (2026-12-08): a rep ALSO gives the general kinds (pests, outlaws, item work) as its own faction work, always (before: only
  when it had nothing at your rank), so faction standing grows without a war; never a job a hall board shows that period (KeyOf).
- M6: Meitou's pinned platoons (a town's or camp's own people) are no "real groups": not offered, not followed by kill quests, not
  extra danger (the camp counts as a camp). A nest's roaming animals stay huntable.
- M7: a camp with a running Clear/raid quest is not offered again, and a second take is refused.
- M8: a cleared camp pays your share (defeated by you / roster) unless you did most of it (3 in 4); none of yours: called off.
**0.25.1 (2026-12-08): plan step 6 done, apart from what needs a check or a bigger job (below).**
- H5a: kept outposts are in the spacing check (a re-picked hall keeps OutpostGap from them).
- H5b: hall numbers are never used again (the picks file keeps the next free number; the old bare-list file is still read).
- H5d: the save carries what each town list position was (placement's TOWN record @ x,z); a load maps every saved position (quests,
  boards, offers, stores, occupations, defenders, shopless towns) to where that town is now (-1 when gone). Saving only reads.
- H5e (his call): the picks stay inside the mod folder; build.ps1 keeps them on install. A Workshop update may still reset them.
- H5f: the stamp has the mod's version and the heightmap file.
- M30: a setup whose building records are missing is never placed. M32 (part): a region not on the player's map gets no hall.
- M33: the outposts no longer keep the Waystation's "default resident" (data file remade).
- M35: no hall map when no hall or outpost stands.
- H5c CHECKED, NOT A PROBLEM (2026-12-08, his OK, on a copy "rqh5ctest" of Newrqtest): the copy was saved at the Border Zone outpost
  (its zone then held 16001/16002), the outpost was forced to be picked again as #31 on the same spot, and the copy loaded: only
  31001 and 31002 stand there (agent "world --near"); Meitou does not bring back saved building states whose ids left the level.
  With numbers never reused (H5b) a moved hall leaves nothing behind. His picks were restored after (#16 again, all 30 kept).
- NOT DONE: M31 (merge other
  mods' level layers by id, as Meitou does) and M32's runtime spot fallback are bigger jobs that matter only with map overhaul mods.
- Tested: game start keeps all 30 halls with their numbers, picks file survived the install (new format, next 31), hall map made, no
  errors; offline preview: 30 halls and outposts as before. mod-check PASS.

**0.25.2 (2026-12-08): plan step 7 done** (his decision 1: kill counting unchanged; spawned groups must always be cleaned up).
- The capture hand-in's "taken away" now works: removal is refused where hand-ins run, so the group is queued (GuildState.RemoveNow,
  hashed) and removed at the next cleanup (every 10 s) whoever is near. Tested: gone from the world right after ("no entity").
- L18: a brought-in group given back to the game (one of yours carries a member) also loses the mod's hold.
- A group the game made, still tagged for a quest the guild no longer has, is given back (not while the save's guild data is unreadable).
- Checked, fine: every brought-in group carries its quest's tag and is removed once its quest ends or gives it up (3.5 game h after its
  last fight, out of your sight); failed accepts release theirs (M1); removed quest types release theirs (M13).
- Tested: feature.ps1 -Parts capture,capturekill all PASS. mod-check PASS.

**0.25.3-0.25.4 (2026-12-08): plan step 8 done.** M20 official paused step (IPausedCommand/Handler, Harmony patch gone); M21 reply
source pure (menu-row talks end in the frame hook); M22 interface state reset per world; M25 Abandon, New quests and reward picks need a
second click that shows the cost; M26 side windows kept and opened beside the guild window, the hand-in window above the inventory,
Esc not possible for mods (his call: the x buttons are enough; the guild window's x closes everything cleanly); L9-L14 fixed. Built
against Meitou 0.27.1-nightly.20261208.2; game start with the windows opened: no errors; mod-check PASS. The look: his to check.

**Step 9 (2026-12-08): skipped by his decision 7** (no multiplayer work). The one single-player part (M36: a blow landed just before a
save, the target falling after the load, is not counted as yours) is built in 0.25.5 (GuildState.Hits by lasting id and game hour,
matched back for a minute after a load). His call: keep it, no long test ("if what's implemented should work, leave it"); saving the
blow was seen in a save file, the reload match was not seen. mod-check PASS. Next: step 10 (cleanup).

**0.25.6-0.25.7 (2026-12-08): plan step 10 done.** M34 gameVersion ">=0.27.0" (his call; it compiles back to 0.24.5). M29 the mod's own
per-mod tags (Platoon.ModTags, ItemInstance.TagOf/SetTag) instead of the shared ModTag; old saves' shared tags of ours still count and
are moved over when touched. L23 the data tools use build.ps1's $wantVersion (test\meitou-version.ps1). L20 unused code removed (a
timer field, two WorldAccess helpers, a no-op, two variables); kept on purpose: a dialogue record id's name (ids never reused), an item
kind (enum values may be saved), the Keep/Share helpers (they name the rule). L22: the reused field names stay (renaming changes the
save). L21 (copied Meitou formulas) left as it is. Tested: feature.ps1 capture, courier, group all PASS; mod-check PASS.
THE AUDIT PLAN IS COMPLETE (steps 1-10), apart from what is listed as not done in each step.

- NEW finding (not fixed): boards are kept one per place (Board.Site); two factions' reps in one town would share one board and its
  giver. Rare (reps are each faction's nearest town), noted for later. (some of step 4 and 5 can go ahead without them).

---

## Critical (save corruption, lost progress)

**C1. An unreadable save silently wipes all guild progress.** `GuildSystem.cs:1838-1878` **[checked]**
- What: if the saved guild state can't be read (a field changed type in an update, a newer save on an older build, a corrupt entry),
  `Read` starts a fresh state and writes one log line.
- Why it matters: the next save overwrites the real data, so rep, ranks and quests are gone for good. `NextId` restarts at 1, so new
  quests reuse tags that may still be on world groups. The orphan sweep may also strip tagged quest items from the player.
- Also: `MigrateProgression` runs before the `?? []` null fix-ups, so one missing list can throw and trigger this whole path.
- Confidence: VERIFIED.
- Fix:
  - keep the raw bytes and write them back unchanged until the player decides;
  - show a visible notice;
  - run the null fix-ups first;
  - add a state version number.

**C2. NaN or Infinity anywhere in the state may make saving fail.** `GuildSystem.cs:1834`
- What: the JSON options don't allow named float values. Separately, a renamed field loads as its default: `Deadline` 0 would fail every
  quest at once.
- Confidence: SUSPECTED (no NaN source found yet).
- Fix: allow named float literals or clamp with `double.IsFinite` before saving, and default `Deadline` to `double.MaxValue`.

---

## High (broken features, lost rewards, major robustness or compatibility risks)

**H1. Hall store: rep is spent but nothing is given.** `GuildSystem.Store.cs:233-241, 297-305` **[checked]**
- What: a hall accepts any of your characters within 900 of the clerk, but the bought item (or crate) goes to your nearest character
  within 300. If nobody is that close, the rep is spent, the item is marked sold, and `Give`'s failure is ignored.
- Same mismatch in hand-ins: `TakeCarried` uses 300.
- Confidence: VERIFIED.
- Fix: one reach throughout; give to the nearest within the hall reach; refund if `Give` fails.

**H2. One defeat counts for every matching quest.** `GuildSystem.Defeats.cs:153-175` **[checked]**
- What: there is no stop after the first match, and Hunt/Defeat count kills anywhere in the world. "Hunt 3 Goat" (E) plus "Hunt 6 Goat"
  (D), or the same quest taken from two towns, or Defeat + Wipe-out + Camp of the same faction, are all paid from the same kills.
- Confidence: VERIFIED. **Needs your decision** (see Decisions).

**H3. One failure in an unrelated calculation can pay out or cancel camp quests.** `WorldAccess.cs:51-61, 436-476`;
`LairQuest.cs:131-137` **[checked]**
- What: the "Groups" area guards both the basic site and group reads and the raid defender maths, which parses modded data. One throw
  switches the whole area off for the session. `Site()` then returns null, and a camp quest you've already struck **finishes and pays**
  ("wiped out"); others are called off. Group tracking and surveys go empty too.
- Confidence: path VERIFIED; trigger LIKELY.
- Fix:
  - split the areas;
  - catch per call where modded data is parsed;
  - give callers an "unknown" state, so an area being off never reads as "gone".

**H4. Engine phases that aren't contained.** `GuildSystem.cs:1297-1318` (Track), `:401, 436-444` (Ready), `:1765-1823` (Publish),
`GuildSystem.Defeats.cs:29-49, 90-101` (observers)
- Track: one quest whose Track throws (for example a saved quest pointing at removed data) aborts tracking of every quest, every pass.
  Confidence: VERIFIED.
- Publish and Ready aren't wrapped. Meitou stops a mod system for the world on a throw. A concrete trigger: `Quest.Describe` throws on
  an empty target name (`Quests.cs:417`), and a modded faction can have an empty name. Confidence: LIKELY.
- The combat and death observers aren't wrapped. A throw disables the observer, and defeats stop counting silently. Confidence: LIKELY.
- `Catalog.Build` isn't wrapped (`RadiantQuestsMod.cs:38`): a throw on odd modded data stops the whole mod from starting. Confidence:
  VERIFIED.
- The shared failure-log throttle hides a second, different error within the same minute. Confidence: VERIFIED.
- Fix:
  - a try/catch per quest, with a call-off and notice after repeated failures;
  - wrap Publish, Ready, the observers and Catalog;
  - throttle the log per part.

**H5. Halls are not as stable as "sticky" promises.** `Halls\HallPlacer.cs`, `HallLevelFiles.cs`, `HallsPhase.cs`, `build.ps1`

| Problem | Where | Confidence | Fix |
|---|---|---|---|
| (a) A re-picked hall can land on a kept outpost's spot: kept outposts join the spacing check only after the hall loop. | :146, :213, :369 **[checked]** | VERIFIED | add kept outposts to the spacing check |
| (b) Freed hall numbers are reused. A new hall takes the dropped hall's town id and handle, so an existing save's town state, residents and the guild's per-site data attach to a different place. | :215-224 | LIKELY | never reuse numbers (keep a counter with the picks) |
| (c) Saves keep a moved or dropped hall's buildings: saved zone data overlays the level by id. | Meitou save overlay | LIKELY | no number reuse; clean orphaned `-RadiantQuests-INGAME` buildings at world ready |
| (d) Quests, boards and stores store town **list positions** (`Site`, `faction@site`). Halls changing shift those positions, for this mod's towns and every later mod's. | Quests.cs:146, 171 **[checked]** | LIKELY | save the town's instance id; map it on load |
| (e) The sticky picks live in the mod folder and are deleted by every install and probably every Workshop update. The picks are also shared across saves: a save made under one mod list gets the halls of the last list played. | build.ps1:119-121 | VERIFIED (install) / LIKELY (Workshop) | store the picks outside the mod folder (**decision**) |
| (f) The stamp leaves out the mod's own version and the heightmap file: a code change without a manual rules bump keeps stale halls. | HallsPhase.cs:97-120 | VERIFIED | add the mod version and heightmap to the stamp |

**H6. The courier's last failsafe can't be completed.** `ItemQuests.cs:563, 759-771`
- What: with no named recipient and no barman at the destination (barman dead, town hostile), `Have` is 1 only while the parcel is near
  the destination. It's recomputed every pass, so walking to a hall resets it, the hand-in says "Not done yet", and the quest times out
  with a penalty.
- Confidence: VERIFIED.
- Fix: latch the state, or let any hall take it when there is no keeper.

**H7. A camp replaced by another version is never detected.** `WorldAccess.cs:33, 437, 443`
- What: `SiteInfo.TownId` reads the placement's original record. Meitou keeps that id after a takeover or replacement.
- Why it matters: "the camp changed hands" checks never fire (Lair, Raid, Recover), and a camp with no residents left can stay
  "not loaded" forever until the quest fails.
- Confidence: id fixed VERIFIED (by the reviewer in Meitou's source); stuck quests LIKELY.
- Fix: use the live version id (as `VersionAt` already does).

**H8. Partial goods delivery can't be reached.** `GuildUi.cs:908` **[checked]**
- What: the Hand in button is enabled only when the quest is Done, which for goods means you already carry everything. The pick window
  and the design promise part delivery ("it counts, and the quest can't fail after it").
- Confidence: VERIFIED.
- Fix: enable it for goods when you carry something not yet delivered.

**H9. Boards build a tab nobody can see, and quests vanish into it.** `GuildSystem.Boards.cs:119-135`
- What: every board fills both a General and a Faction tab and splits overlapping quests 60/40 between them. Since halls-only, halls
  show only General and town reps only Faction. About 40% of shared General quests vanish at halls, and about 60% of Faction quests in
  towns. The "always one at your rank" fallback can land on the hidden tab. Board cost doubles.
- Confidence: VERIFIED.
- Fix: halls build General only; reps build Faction only.

---

## Medium

### Quest logic

1. **A failed accept leaves its spawned group, and the next quest inherits it.** `GuildSystem.cs:715, 778-790`;
   `KillQuests.cs:155-177`; trials retry up to 6 times.
   - The group keeps tag `radiantquests:{NextId}`, then the next quest gets that id: wrong markers, retries and cleanup.
   - VERIFIED path; LIKELY to happen.
   - Fix: take the id first; on failure end the type and release the tagged groups.
2. **Killing the capture target is never a failure.** `CaptureQuest.cs:105, 149, 156`
   - "Was it us" calls `Counts`, which is always false for captures, so it's always a free call-off.
   - VERIFIED.
   - Fix: check the hit log for his id.
3. **Capture "turned in for the bounty" also fires when others arrest him** (the giver's guards, slavers). `CaptureQuest.cs:134`
   - The quest fails with a penalty.
   - LIKELY.
   - Fix: fail only when your side claimed the bounty.
4. **A defeat cuts a bought extra day.** `GuildSystem.Defeats.cs:171`
   - The deadline is clamped to now + 72 h.
   - VERIFIED.
   - Fix: never lower the deadline.
5. **A Wipe-out of a real group keeps the board's count.** `KillQuests.cs:446-448, 525-536`
   - A group that lost members before you took it pays only a share.
   - VERIFIED.
   - Fix: refit Need when tagging.
6. **Town and camp residents count as roaming "real groups"** (pinned, nest platoons). `WorldAccess.cs:87-127`
   - Hunt, Defeat and Wipe-out can target a camp's own residents, overlapping Lair quests, and danger counts a camp against itself.
   - LIKELY.
   - Fix: carry Pinned/Wild in GroupInfo and skip them.
7. **Two quests on the same camp are possible** (two towns' boards), and one clearing pays both. `LairQuest.cs:37-56`
   - VERIFIED.
8. **A camp pays in full after one blow if others clear it.** `LairQuest.cs:121-122`
   - Inconsistent with Wipe-out, which pays your share.
   - VERIFIED.
9. **Quest items stored in containers count as lost** (chest, jail confiscation). `WorldAccess.cs:694-711`
   - Recover fails at 3× penalty; a courier parcel the same way.
   - LIKELY.
   - Fix: search fixtures too.
10. **A courier to a town that turned hostile is never called off.** `ItemQuests.cs:511-566`
    - VERIFIED.
11. **Faction work is stranded when its town is lost or the faction leaves the load order.** `GuildSystem.cs:809-818, 1247`
    - A finished faction quest with no rep left can't be handed in; abandoning costs rep.
    - VERIFIED / LIKELY.
    - Fix: allow any rep of that faction; call off when the giver is unknown.
12. **General quests fail silently if the player becomes hostile to the guild** (hall clerks vanish). `GuildSystem.cs:522, 1247`
    - VERIFIED.
    - Fix: notice, and call off or pause the deadlines.
13. **Quests of a type removed in an update expire with a fail penalty.** `GuildSystem.cs:1299, 820, 1255`
    - VERIFIED.
    - Fix: call off once, no penalty, log.
14. **The real-group fallback spawns the whole herd** ("Hunt 10 of 28" spawns 28). `KillQuests.cs:152`
    - VERIFIED.
    - Fix: spawn `q.Need`.
15. **A Recover offer counts its own camp as danger** (+25% and a possible rank raise). `GuildSystem.Boards.cs:342-345`
    - VERIFIED.

### Store, dialogue, interface

16. **One old reservation in a store you never revisit blocks all future reservations.** `GuildSystem.Store.cs:197, 253, 468`
    - VERIFIED.
17. **The secretary says "Then it's yours" when the accept actually failed.** `GuildSystem.Talk.cs:100, 214`
    - VERIFIED.
18. **Dialogue offer buttons show raw pay, not the paid amount** (multipliers, below-rank cut). `GuildSystem.Talk.cs:221`
    - VERIFIED.
19. **Accept carries only a slot number.** After a board refresh or reroll the same slot takes a different offer. `Quests.cs:757`
    - VERIFIED (narrow window).
20. **Paused commands bypass Meitou's official API** (Harmony postfix after the input phase has closed; no paused publish).
    `PausedCommands.cs:20-34`
    - Meitou now has `IPausedCommand` / `IPausedCommandHandler`.
    - VERIFIED.
21. **The dialogue reply source has side effects and decides by real time** (`Leave`, open window, send command, `TickCount64`).
    `GuildUi.cs:493-535`
    - This breaks Meitou's documented contract.
    - VERIFIED (contract); misfire SUSPECTED.
    - Fix: do it in the frame hook.
22. **Static UI and view state survives a load or new game.** `GuildSystem.cs:102`; `GuildUi.cs:20-48, 426-427`
    - The old tracker shows briefly; old character ids can match other NPCs inside the 5-minute windows.
    - VERIFIED / LIKELY.
23. **One try/catch around the whole overlay:** any error blanks every window, the tracker and toasts, every frame.
    `GuildUi.cs:579-626`
    - VERIFIED structure.
    - Fix: one per window; close the failing one.
24. **Items that don't count are never explained** (worn, stolen, too cheap): the red marks and reasons are dead code.
    `GuildUi.cs:1091, 313-315`
    - VERIFIED.
25. **One-click irreversible actions with no confirmation or cost shown:** Abandon (also on finished quests), reroll, reward pick,
    giving up a trial.
    - VERIFIED.
26. **Window handling.**
    - Store, pick, party and reward windows open centred over the guild window, and their positions aren't kept.
    - The pick window draws under the inventory.
    - Esc doesn't close guild windows.
    - VERIFIED / LIKELY.
27. **Closing the pick window doesn't tell the sim**, so it keeps rebuilding the hand-in view (full publish every paused frame).
    `GuildUi.cs:180, 305-309`
    - VERIFIED.

### Robustness and compatibility

28. **Guard catches everything** (including the mod's own bugs) and logs once, without a stack trace, always blaming "this Meitou
    changed". `WorldAccess.cs:51-61`
    - Unsafe fallbacks:
      - `YoursNearPoint` → true launches raids from anywhere;
      - `SpotProblem` → null spawns with no ground check;
      - `GroupProblem` → null.
    - `s_off` is static, so it outlives the world.
    - VERIFIED.
29. **Shared `ModTag` on platoons and items:** another mod (for example Guild & Quests, now allowed beside it) can overwrite the tag.
    `WorldAccess.cs` many lines
    - Meitou offers per-mod tags.
    - VERIFIED.
30. **Halls don't check at runtime that their buildings still exist** (a building overhaul removes or reshapes them), and footprints are
    baked offline. `HallPlacer.Try`
    - VERIFIED.
31. **Other mods' level layers are added, not merged:** cleared or moved towns and buildings still block spots, so map overhauls lose
    spots. `HallPlacer.cs:95-134`
    - VERIFIED.
32. **No runtime fallback when a region's base-map spots all fail** (total map overhaul): regions silently get no hall. A missing region
    id passes the weather and nest check.
    - VERIFIED.
33. **Outposts keep the Waystation's `default resident` (44421-rebirth.mod).** `GuildHall.cs:119, 138-141`
    - VERIFIED in data; effect unknown.
34. **`meitou.json` `gameVersion >=0.22.2` is untrue:** the code binds to much newer APIs, and the "old Meitou" spawn fallback can never
    run. `WorldAccess.cs:231-297`
    - VERIFIED.
35. **The hall map is sold even if no hall was placed, and the late pass isn't wrapped:** a throw there refuses the mod. `HallMap.cs`
    - VERIFIED.

### Determinism (single player is fine; matters for the multiplayer goal)

36. **Saved and hashed state don't line up.**
    - `_hits`, `_siteSeen` and dialogue fields are hashed but not saved.
    - `_markers` and `_recipients` change outcomes but are neither.
    - Board offer fields `Kind`, `Score`, `Relation`, `Stray`, `Dangerous` and `RecipientTemplate` are saved but not hashed.
    - A target hit just before a save that dies after the load is not counted, or is counted "lost to others".
    - VERIFIED.
37. **Settings read live in the sim instead of the per-tick copy:** Trials (decides rank), CourierWeight, RealFightWeight, ItemFallback,
    StoreDays, StoreStrayChance, FightMarkersAlways. Old saves also migrate with default rank thresholds.
    - VERIFIED.
38. **Platform-dependent maths in sim decisions** (`Math.Pow`, `Sin`, `Cos`, `Exp`, `Log`). Meitou's own rule is correctly rounded maths
    (CoreMathSharp).
    - VERIFIED that the calls are made; impact SUSPECTED.
39. **History-dependent halls:** two machines with the same mod list can have different halls, if their pick histories differ.
    - VERIFIED.
40. **Test commands are applied by the sim with no gate** (about 165 lines in the engine's input switch). Only the UI gates them.
    - VERIFIED.

---

## Low / polish

| # | Finding | Where |
|---|---|---|
| L1 | Courier delivered on arrival is still processed in the same pass (double End in a rare timing case). | GuildSystem.cs:1302-1317 |
| L2 | Crate save-scum: the crate dice don't depend on the crate's rank. | Store.cs:284-287 |
| L3 | Your pets or pack animals biting a target cut an "Alone" contract to 50%. | Defeats.cs:33-71 |
| L4 | Fight rumour lowercases a wanted man's name. | Rumours.cs:307 |
| L5 | Rank trials toggled off then on can demote. | GuildSystem.cs:1340-1353 |
| L6 | `_storeClerk` never cleared, so the store view is rebuilt on every publish. | GuildSystem.cs:195 |
| L7 | Per-publish and per-track scans: `RepTownsFor` sorts all sites, `YoursNearPoint` scans the whole character table per marker, `FindTagged`/`RemoveOrphans` sweep all inventories every pass. | various |
| L8 | Survey counts a mixed group whole for each race/faction it has (bandits' dogs count as bandits). | Survey.cs:43-58 |
| L9 | Journal empty text sends players to "a bartender". | GuildUi.cs:1292 |
| L10 | A rep's refusal toast shows twice. | GuildUi.cs:550 |
| L11 | Hand in enabled for general quests at a faction rep (the sim refuses). | GuildUi.cs:892 |
| L12 | G while the guild window is open toggles a hidden journal. | GuildUi.cs:406 |
| L13 | UI windows timed by real clock (5-min walk, 10-min markers). | GuildUi.cs |
| L14 | Party picker toggles by list index, which can hit the wrong character if someone walks in or out. | GuildUi.cs:255-265 |
| L15 | Silent `catch {}` in ItemPictures, ItemTooltips and GuildUi.Frame (no log). | |
| L16 | Debug key default F10 collides with Meitou's debug menu (left unbound). | RadiantQuestsMod.cs:76 |
| L17 | Lasting ids are given inside combat and death observers (outside the documented phases). | WorldAccess.cs:394-398 |
| L18 | Despawn gives back a group without releasing a hold the mod took. | WorldAccess.cs:205-209 |
| L19 | Raid: staged allies who die before you arrive aren't replaced; stale header comment; static `s_last` keeps an old world alive. | RaidQuest.cs |
| L20 | Dead code: bought-rumour map Hint, TownAskHours, store-tab branches, `_findRep`, `RankLockedLine`, `GroupHolder`, `SendTo`, `ItemKind.Blueprint`, `Keep`/`Usable`/`Share` no-ops, unused data-tool helpers; 7 probe modes in the data tool. | various |
| L21 | Copied Meitou formulas (bar defenders, roaming pools, shop chances) that will drift; three defender counts that disagree. | WorldAccess.cs:1415-1474 |
| L22 | Misplaced or duplicated doc summaries, stale comments, two methods named `Frame`, reused fields with other meanings (`PlatoonKey` as site index, `Recipient` as wanted name, ...). | various |
| L23 | `make-data.ps1` picks the newest Meitou by name while `build.ps1` uses `$wantVersion`. | |
| L24 | Float sin/cos in hall placement may differ across CPUs. | HallRules.cs |

---

## Design and player experience (separate priority)

**D-High**
1. **Kill counting is both too loose and stackable.** Kills anywhere count for Hunt/Defeat, and one kill feeds every matching quest
   (H2). In a harsh sandbox the guild should pay for the job it posted: count kills in the quest area, and each kill for one quest only.
   That also makes rumours and markers matter. (**Decision.**)
2. **The dialogue and the window duplicate each other.**
   - At the hall secretary, "What work do you have?" sits next to the injected "I'm looking for guild work".
   - The right-click row skips the dialogue entirely.
   - The dialogue has no hand-in, rewards or abandon, so the window is still required.

   This matches his feedback #1 and #2 (already planned): finish the dialogue flow, then drop the injected duplicate line at halls.
3. **Clarity gaps that feel like bugs:**
   - silent store failures (H1);
   - items that don't count with no reason (M24);
   - stranded quests with no explanation (M11, M12, H6);
   - accept failures that still use up the offer with only a toast;
   - the journal pointing to bartenders.

**D-Medium**

4. **Findability.** Halls sit 600-1500 off roads and 3000+ from towns, and are revealed only by exploring or the bought map. Ideas:
   - reveal the nearest hall at the start, or have any town's barman point you to the nearest one;
   - name halls by region ("Guild Hall of Shun").
5. **Hall looks.** Only Traders has walls; the other styles are camps with every house facing one way (his feedback #8; already
   planned).
6. **Partial delivery as insurance.** Handing in 1 unit makes a quest unable to fail and pays its share on abandon. Generous; confirm it's
   wanted (once H8 makes it reachable).
7. **"StartsWar" is a label plus a bonus only.** The text "makes X hostile" is misleading: the war comes from your own attack. Suggest
   "attacking them will turn X against you".
8. **Trials can be rerolled for free** (give up, retake). Consider a short cooldown for rank trials.
9. **Pay versus effort.**
   - Squad pay scales linearly while difficulty scales roughly with the square, so big squads are underpaid at the top.
   - Recover pay ignores the item's worth.
   - Courier pay is tabled.
10. **The quartermaster sells the Waystation's trade stock** (construction goods, crops), which is odd for an adventurers' guild.
    Guild-themed stock (bandages, food, basic arms, armour) would fit better.

**D-Ideas (missed opportunities that fit Kenshi)**
- escort a caravan or person;
- rescue a prisoner (cage and carry already exist);
- defend a town or outpost from a raid;
- scout a ruin;
- real Kenshi bounties as a board;
- quest chains (Recover leads to Clear the camp).

---

## Things that are good (keep; don't "fix" by accident)

- **One world gateway.** `WorldAccess` is the only code touching the world; the UI only reads an immutable view and sends commands, and
  the sim re-checks every command.
- **Data-driven catalogs.** No vanilla faction, race or item ID is hardcoded at runtime. Overrides skip missing ids, and broken or test
  spawn groups are kept out with review notes.
- **Determinism basics.** Seeded `Dice` everywhere; sorted iteration; boards saved, so no reload-rolling.
- **The defeat model.** A blow on someone standing, a 2-minute window, after the accept time, each person counted once per quest, and
  others' kills counted only on evidence.
- **Spawn hygiene.** First-spawn checks, strikes per template, retries at a new spot, cleanup only out of sight, captives given back,
  orphan parcel sweep.
- **One difficulty scale for every quest type,** with non-overlapping rank pay and Easy/Medium/Hard bands; the new animal calibration.
- **Data phase.** It never throws and always logs; it writes only changed files (keeps Meitou's navmesh cache valid); and the offline
  tool and the game share the same placement rules.
- **Faction records.** Own record ids only, with offline copies from the base game only, so other mods' edits to Tech Hunters or the
  Waystation don't leak into the guild.
- **The hall map.** Modelled on an existing map, sold where maps are sold, and it adds a reference instead of replacing lists.
- **Engine hooks.** Every reflected or patched Meitou name matched 0.27.1, and every hook has a logged fallback.
- **The test channel** is off for players and can't be switched on by accident.
- **Partial deliveries** are settled fairly, and trials cost nothing to fail.

---

## Recommended plan (each step testable on its own)

1. **Save safety (C1, C2).**
   - Never lose guild data on a failed read: keep the raw data, give a notice, add a state version, run the null fix-ups first.
   - Safe float handling and Deadline default.
   - *Test:* load a deliberately broken sidecar.
2. **Containment (H4, H3, M28, M23).**
   - Per-quest try/catch in Track; wrap Publish, Ready, the observers, Catalog.Build and the late pass.
   - Per-part log throttle.
   - Split Guard areas and add an "unknown" result so an area being off never pays or cancels quests.
   - Per-window UI try/catch.
   - *Test:* inject a throw per part.
3. **Money and reward bugs (H1, H8, M4, M16, M17, M18, M24, M27).**
   - Store reach and refund; partial delivery button.
   - Deadline never lowered; reservation leak.
   - Dialogue "took it" and pay shown; reasons for items that don't count; close the hand-in view.
4. **Stuck and unfair quest states (H6, H7, M1-M3, M5, M9-M15).**
   - Courier failsafe latch; live town version ids.
   - Failed-accept cleanup and id; capture rules; wipe-out refit.
   - Items in containers.
   - Hostile destination or guild; stranded faction work; removed quest types.
   - Herd fallback size; Recover self-danger.
5. **Boards (H9, M6, M7, M8).** One tab per site; skip pinned/camp residents; one quest per camp; camp pay by your share.
6. **Hall stability (H5, M30-M33, M35).**
   - No number reuse; kept outposts in the spacing check.
   - Picks outside the mod folder; site ids by instance id with a save migration.
   - Stamp with the mod version; check building targets at runtime; merge layers by id.
   - Outpost default resident; map only when halls exist.
   - **Save-affecting: needs your OK.**
7. **Kill counting (H2, D1).** Per your decision (area-bound; one quest per kill).
8. **Interface polish (M20-M22, M25, M26, L9-L14).**
   - Official paused-command API; dialogue source made pure; reset statics per world.
   - Confirmations with cost; window placement and Esc; journal text.
9. **Determinism hygiene (M36-M40)** for the multiplayer goal: settings through the copy, saved = hashed, test commands gated, correctly
   rounded maths. Optional now.
10. **Cleanup (L20-L23, M34).** Dead code; move the probe modes out of the data tool; honest `gameVersion` floor; per-mod tags (M29).

Your own pending feature list (hand-ins by dialogue, remembered squad, guild bounties, new hall/outpost layouts, bartender fallback reps)
fits after step 4. Several of those touch the same code as steps 3-6.

## Decisions needed from you

1. **Kill counting (H2):** count kills only inside the quest's area? Count each kill for one quest only (the oldest), or allow
   overlapping quests to share kills?
2. **Failed save read (C1):** keep the unreadable data untouched and run without saving guild progress until you decide? Or back it up to
   a file and start fresh with a big warning?
3. **Sticky hall picks (H5e):** store them per Meitou install (outside the mod folder, survives updates; shared by all saves)? Or inside
   each save (each save keeps its own halls; harder, since level files are written before a save loads)?
4. **Town ids (H5d):** switching saved quests/boards/stores from list positions to town ids changes the save format. It will be migrated,
   but it's a one-way change. OK?
5. **Partial delivery as insurance (D6):** keep it as is?
6. **Capture:** should killing the wanted man fail the quest (as the file header says) or stay a free call-off?
7. **Determinism work for multiplayer (step 9):** now, or later?
8. **The duplicated "I'm looking for guild work" line at halls:** remove it once the dialogue covers hand-ins?

**His answers (2026-12-08):**
1. Kills MAY count for more than one quest, and anywhere: no change to counting. What matters: spawned groups are always deleted by
   the deletion rules (check that part of H2/step 7 instead).
2. Keep option A (as built in 0.24.6): unreadable guild data stays untouched in the save, with a warning.
3. Hall picks go OUTSIDE the mod folder and are rechecked when the mod list changes (halls must be able to change with the mods).
   BUT a picks file left behind after the mod is deleted is not acceptable. Solution to find (see the handover).
4. OK: switch to town ids with a migration; older mod versions needn't read the new format.
5. Partial delivery: keep as is.
6. Capture: killing the wanted man FAILS the quest.
7. Multiplayer determinism: don't worry about it (step 9 dropped, except what costs nothing).
8. Remove the duplicate "I'm looking for guild work" line once the dialogue can do hand-ins.
Also (his concern): the scenario test no longer covers enough: dialogue take/hand-in, capture hand-in at the cage master, a bounty on
a player character, group (squad) quests' raised pay and difficulty, couriers and ambushes, clearing lairs, etc.
