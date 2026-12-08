# Radiant Quests: architecture (audit 2026-12-07, version 0.24.5, Meitou 0.27.1)

This is a read-only map of the code as it is, built from five parallel reviews of every source file, with the key claims re-checked by
hand. Section 6 lists every external dependency. Findings are in `02_findings.md`.

## 1. The big picture

```
 OFFLINE (developer machine)                 GAME START (player machine)                    PLAY (every tick, sim thread)
 test\MakeData  --writes-->  data\RadiantQuests.mod      Meitou loads .mod                  GuildSystem (ITickSystem)
                             data\halls.json             EditData   -> HallsPhase:            Inputs   <- GuildCommands (UI, dialogue)
                                                           place halls, WRITE level files     Schedule -> scan clerks, expire, defeats,
                                                           into <mod>\leveldata               track quests, raid allies, publish view
                                                         EditLateData -> HallMap:           SlowWorld -> spawn checks, cleanup
                                                           add map item to vendor lists     Save/Read -> GuildState as JSON (sidecar)
                                                         Initialize: settings, overrides,   Hash      -> IStateHashed
                                                           Catalog, ItemCatalog, dialogue
                                                           codes, UI, Harmony patches      GuildUi (UI thread): reads GuildView,
                                                                                            sends commands only
```

- **One engine, one world gateway.** `GuildSystem` (split across 10 partial files) owns all rules. `WorldAccess` is the only code that
  reads or changes Meitou's world. The UI never touches the world.
- **Data-driven.** `Catalog` and `ItemCatalog` read the player's merged load order once at start: targets, factions, animals, camps,
  items, prices, regions. No vanilla faction, race or item ID is hardcoded in the runtime code; base-game IDs appear only in the offline
  data tool and the hall building list.
- **Deterministic design.** Seeded `Dice` everywhere, ordered iteration, state saved and hashed. There are gaps; see findings.

## 2. Systems and their responsibilities

| System | Files | Responsibility |
|---|---|---|
| Mod entry | RadiantQuestsMod.cs | Initialize order: settings, overrides, Catalog (unguarded), ItemCatalog (guarded), dialogue codes 47301-47317, UI, keys, Harmony patches. Toast queue, Quiet/Held message holding. |
| Settings | GuildSettings.cs | Settings page; `SettingsCopy` is the per-tick copy the sim should read (some reads bypass it). |
| Engine core | GuildSystem.cs | Tick phases, commands, clerk and rep scan, accept, hand-in, finish, fail, abandon, expire, track loop, publish `GuildView`, save/read/hash. |
| Boards | GuildSystem.Boards.cs | One board per site per refresh period (saved). Survey, then every quest type's candidates per rank, danger raise, General/Faction split, pay, war and travel bonuses. |
| Defeats | GuildSystem.Defeats.cs | Combat-hit and death observers record blows on standing targets; a defeat counts when your side hit them within 2 minutes; `Count` applies it to quests. |
| Hand-in | GuildSystem.HandIn.cs | Goods pick window: what counts, partial delivery, settle partial deliveries on fail/abandon. |
| Progression | GuildSystem.Progression.cs | Membership, entry and rank trials, rank rewards, migration of old saves. |
| Store | GuildSystem.Store.cs | Rep store per "faction@site": rolled stock, reservations, crates, maps, paid rumours, quest extensions. |
| Rumours | GuildSystem.Rumours.cs | Where targets/goods are: clerk rumours (bought levels), townsfolk answers, heading, places put on the map, stock seeding. |
| Talk | GuildSystem.Talk.cs, Talk\TalkIds.cs, test\MakeData\Talk.cs | Kenshi dialogue tree on the hall secretary; condition/effect handlers in the sim; live offer text via the UI text source. |
| Items engine | GuildSystem.Items.cs | Sale watch, shop/loot sites, courier ambush spawns, recover-camp guards, animal-part hunts. |
| Quest types | Quests\*.cs, QuestType.cs | Plug-ins: Hunt, Defeat, Wipe out a group, Clear a camp (Lair), Supply, Gear, Find, Courier, Recover, Capture, Raid (big mission). Each: Candidates, Accept, Counts, Track, End, HandIn, Sold. |
| State | Quests.cs | GuildState, Quest, Offer, Board, Store, commands, Hash. Serialized with System.Text.Json (IncludeFields). |
| Difficulty | Difficulty.cs | One score scale for all quests; rank lines E<200, D<1500, C<4000, B<15000, A<40000, S<140000; pay per rank and band. |
| Catalogs | Catalog.cs, Items\ItemCatalog.cs, World\Survey.cs | What can be a target (outlaws, animals, guild factions, families, lairs), strength units, item rarity/price/stock, local survey of groups around a town. |
| World gateway | World\WorldAccess.cs | Groups, people, spawn/despawn/hold, tagging, items, shops, relations, money, orders, town versions. `Guard(Area)` switches an area off at its first exception. |
| Overrides | Overrides.cs, overrides.json | Per-load-order patches: add/remove targets, items, spawn groups, strengths. |
| Halls | Halls\*.cs | Data phase places 15 halls + 15 outposts from halls.json, writes level files, keeps "sticky" picks; HallMap adds the map item. |
| Offline tool | test\MakeData\*.cs | Builds RadiantQuests.mod (parcel, faction, crews, towns, styles, dialogue) and halls.json (spot search on the base map, styles). Also holds 7 one-off probe modes. |
| UI | GuildUi.cs, ItemPictures.cs, ItemTooltips.cs, StoreIcons.cs, Notices.cs, WindowLayout.cs | Tracker, guild window, store, party picker, pick window, journal, toasts, map markers, right-click rows, dialogue replies, inventory marks. |
| Engine hooks | PausedCommands.cs, Notices.cs, ItemPictures.cs, ItemTooltips.cs | Harmony/reflection into Meitou internals (all names verified against 0.27.1). |
| Test channel | TestChannel.cs | File-driven test commands; off unless RADIANTQUESTS_TEST_DIR names an existing folder. |
| Perf | Perf.cs | Timing of named parts. |

## 3. Lifecycle

1. **Data phase (before any world).** `HallsPhase.Run`: stamp of load order + plan + rules version; if unchanged and files exist, nothing.
   Else `HallPlacer.Choose` (keep previous picks that still pass, pick new halls/outposts), `HallLevelFiles.Build`, write changed files,
   delete stale ones, save picks and stamp. Everything in one try/catch that logs. Then `HallMap.Run` (late pass; not wrapped).
2. **Initialize.** Settings, overrides, catalogs (built once per process, immutable after), registration of dialogue codes, UI, keys,
   Harmony patches (PausedCommands, Notices.Steer, ItemPictures on UiHost.Control).
3. **World ready / load.** `Read` deserializes GuildState (on any exception: fresh state, one log line). `Ready`: migrate, hold
   occupations, scan clerks, publish. Not wrapped in Guarded.
4. **Each tick (sim).** Inputs (commands, each in try/catch); Schedule: scan clerks /120 ticks, expire /60, defeats /30, track /150,
   raid allies each tick, publish when dirty or /60 (every 8 while the pick window is open). SlowWorld /300: occupations, spawn checks,
   cleanup. Observers: combat hit, death, trade (not wrapped).
5. **Save.** `Write` serializes `_s` only. Hash covers `_s` plus some transient fields (`_hits`, `_siteSeen`, dialogue fields) that are
   not saved.
6. **UI (each frame).** Reads `GuildSystem.View` (static, immutable, swapped with Volatile); sends commands via `ModContext.Enqueue`.
   One try/catch around the whole overlay.
7. **Shutdown.** Nothing special; static UI state and `WorldAccess.s_off` are never reset between worlds.

## 4. Quest life (common path)

Board (Candidates per rank, saved per period) -> Accept (rank/trial/squad/contact checks; offer marked Taken; type.Accept tags or spawns
groups; rumour; quest id = NextId, incremented only on success) -> Track every 5 s (markers, refills, call-off, fail) and defeats every
0.5 s (Count to every matching quest) -> Done -> HandIn at a contact (General: any guild clerk; Faction: where taken; Courier:
recipient/barman; goods: pick window) -> Finish (cats, rep, faction points, relation, trial result). Fail/abandon/expire -> penalties
(partial deliveries settled first).

## 5. Where the mod touches the game and other mods

- **Reads:** squads, characters, platoons (all, incl. town/camp residents), sites and town data, relations, FCS records (templates,
  designations, items, races, weapons, vendor lists), player money and town knowledge.
- **Writes (runtime):** player money and relations; NPC names (hall staff); spawn/despawn/hold/tag platoons (shared `ModTag`); give/take
  items and tag them (shared `ModTag`); seed shop stock; town knowledge (map reveals); town versions (occupation); AI orders (attack,
  move, loot, put down) and AssaultTarget; bounties (capture targets); dialogue forgiveness.
- **Writes (data phase):** its own level files in `<mod folder>\leveldata` (halls, outposts) and one added `maps` reference on every
  vendor list that sells maps (the only edit of other records).
- **Own records:** RadiantQuests.mod: parcel (1), faction (2), hall crews/town (3-7), dialogue (8-92), outpost (93-95), styles (100-199).
- **Hooks:** dialogue condition/effect codes 47301-47317; combat-hit, death, trade observers; Harmony: `World.ApplyPausedInterfaceCommands`
  postfix, `PlayerInterface.Steer` prefix, `UiHost.Control` postfix; reflection: `PlayerInterface.Notice/ExecuteUiAction/FaithfulScreens/
  TooltipRuntime/UiPainter/ItemCells`, `TooltipRuntime.ItemLines`, `PopulationSystem.SpawnPlatoon` (9 args).

## 6. External dependencies and assumptions

- **Base-game records copied offline into the .mod** (fields baked at build time): 43927-rebirth.mod (Damaged Book, parcel look),
  1233-gamedata.base (Tech Hunters: faction model), 44854-rebirth.mod (Waystation town), 44856-rebirth.mod (Waystation bar crew),
  44855-rebirth.mod (mechanical shop crew), 54305-rebirth.mod (slave cage shack crew), 49573-arg.mod (Flotsam Guards), the Waystation
  frame from `rebirth\zone.16.37.zone`.
- **Base-game records referenced live** (resolved in the player's merged data): hall buildings (TwoStorey.mod houses 4014, 3793, 4092,
  3384, 4028, 5224, 5237-D, 5212, 5183, 4030, 3809, 3795; domes 48729-rebirth, 727-gamedata.base, 48727-rebirth), walls, turrets and the
  wind generator; characters, vendor lists, AI packages, dialog squads, bar squads and races carried inside the copied crews and faction
  (full list in the halls review: 44861/44860/44863/18896-rebirth, 2205/2244-gamedata.base, vendor lists 1973-gamedata.base,
  44862/95785/44857/42079-rebirth, 1502-gamedata.base, AI 3108/3110-gamedata.base, bar squads 44859-rebirth, 1371/5462-gamedata.base,
  default resident 44421-rebirth (outposts), dialog 3137-gamedata.base, trade culture 62174-rebirth, race refs).
- **Runtime constants:** `"1-RadiantQuests.mod"` (parcel), `FactionData.PlayerId` (Meitou), tag prefix `radiantquests:`, engine enums
  (designations, weapon categories, slots, item functions), FCS field names, English-word heuristics (family fallback "...Bandits",
  test-entry regexes that exclude content).
- **Meitou internals:** listed in 5 (Hooks). All verified present in 0.27.1. `meitou.json` claims `>=0.22.2`, which is not true for the
  APIs now used.
- **Formulas copied from Meitou** (drift silently): bar-squad defender roll, roaming pools, shop stock chances.
- **Files outside the save:** `<mod folder>\leveldata` (level files, picks, stamp), window layout JSON, overrides.
