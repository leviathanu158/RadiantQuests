Proposal: a code-mod API to place NPC towns when a world is first built

What it would add
A way for a code mod to place a town of its own (a TOWN record from the data, its buildings, its faction and residents) into the world
when the world is first created (a new game, or an imported save), saved with the save from then on like any other town. Something like:

    PopulationSystem.PlaceTown(world, townId, position, buildings)   // serial phase / IWorldReady, once per new world
      - townId:    a TOWN record (from the mod's data file or data phase)
      - position:  where the town's centre goes
      - buildings: BUILDING records with positions/turns round it (like ConstructionSystem.PlaceSites' plans, but NOT the player's)
      -> the site index (or null if refused: water, inside another town, not finite), with a ModTags entry so the mod can find it again

The town then behaves exactly like a level-placed town: map marker and discovery, housing of its residents by the normal rules,
bar squads, zone loading/unloading, navmesh, and saving/loading (written into the save's town list and zone files, as player outposts
already are). Nothing changes for players whose mods don't call it.

Why
Today a mod can only add towns through static level files (leveldata/*.zone), the way Kenshi map mods do. Those are fixed for everyone,
so the mod can't adapt to the player's mod list: another map mod can put its own town on the same spot, a weather mod can make the
area deadly, a region can be overrun with nests, and nothing can be done about it, since level buildings can't be removed at runtime.
With this API a mod would check the player's actual world when it's built and only place its town where it fits (finding another spot
otherwise), so it can't clash with other mods.

What it opens up for other modders
- Settlement mods that adapt to any mod list (no more hand-placed conflicts between map mods).
- Dynamic content: a faction founding a new camp mid-game, a quest that builds a hideout, a mod that seeds the world differently each
  new game.
- Outposts for factions without touching the shared level files.

Scope and safety
- Engine extension, not in the original; nothing happens unless a code mod calls it.
- Deterministic (called from the simulation's serial phase with the world's seed), so it fits the mod-check/determinism rules.
- Saves: a placed town is written like a player outpost already is (quick.save town list + zone files); without the mod, the save keeps
  the town as ordinary data (no crash, the buildings and people stay).
- I would write it, with tests (place, save, load, unload/reload, housing), and keep it in its own files as far as possible.

Context
I make the Radiant Quests code mod (guild quests). The first user would be its Adventurers' Guild halls: walled compounds placed
across the map, one region at a time, only where the land is flat, the weather isn't deadly and nobody else's town is near.
Happy to change the shape of the API to whatever fits Meitou best, or to wait if now isn't the time.
