# Radiant Quests for Meitou (v0.25.10)

Repeatable guild work for Kenshi on **Meitou** (the open-source Kenshi engine). The **Adventurers' Guild** is a faction of its own with
halls and outposts across the map. Talk to a guild clerk, take a job, do it, and get paid in cats and guild rep. Rep raises your guild rank
from E to SS, and higher ranks open harder, better-paid work.

Everything is built from **your own load order**: the factions, animals, camps, items, towns and even the map of any mod you run take
part, with no patch needed.

## Requirements

- **Meitou 0.22.2 or newer** (tested on 0.25.1). This is a Meitou code mod; it does nothing in the original Kenshi.exe.
- Tick **RadiantQuests** in the Meitou launcher's mod list.
- It can run beside Guild & Quests if you want both (each gives its own guild work).

## Getting started

- **Guild halls and outposts.** When the game starts, the mod places up to 15 guild halls and 15 smaller outposts on your map, chosen
  from your own world and mod list (safe ground, away from towns, never in deadly weather). Halls take the look of their region (five
  styles), the busiest regions get bigger halls, and once placed they stay put even when you change your mod list. Find them by
  exploring, or buy the *Map of the Adventurers' Guild* where maps are sold.
- **Talk to the Guild Clerk** at a hall or outpost: ask for work, pick a rank, pick a job. With others of yours standing by, the clerk asks
  whether it's just you or the lot of you, and you choose who goes. Join the guild and take rank trials through the clerk too.
- The **Guild Quartermaster** at a hall runs the rep store; the **Guild Cage Master** keeps the cages.
- **Faction work:** from guild rank C, factions' own representatives in their towns give work against their enemies, for their own
  points and better relations.
- General quests can be handed in at any guild hall or outpost. Press **G** for the guild journal.
- Town bartenders are plain Kenshi bartenders again; ask townsfolk ("Ask about guild work") for rumours.

## Quests

| Kind | What you do |
|---|---|
| **Hunt** | Kill or knock out a number of an animal. |
| **Defeat** | Defeat a number of a bandit-type faction, or one lone outlaw. Knockouts count, not only kills. |
| **Wipe out a group** | Break one particular group. If others beat most of it, you're paid for your share. |
| **Clear a camp** | Defeat everyone at a hostile camp or nest. |
| **Supply** | Bring goods the town lacks: trade goods or animal parts. The clerk tells you which towns sell them (they go on your map, and their shops will have them when you get there); when you pass a shop that has some, you hear of it. Shop goods that count get a gold check in the trade window. |
| **Gear** | Bring a weapon or armour of a kind, worth at least a set amount (grade and maker count). A better piece earns a tip. |
| **Find** | Track down something hard to get. |
| **Store** | Spend guild rep in the store (the Store button in the guild window opens it, with the items' pictures): the faction's own gear and goods (now and then something from afar), rolled at your rank with a small chance of better; new stock every 3 days; reserve one item for a small deposit. Guild crates hold a random item of their rank, sometimes much better. Guild maps reveal a region's unknown places, a ruin, or a ruin said to hold rare finds. Rumours can be bought with rep, and a running quest can get one day more. Spending rep never lowers your rank. |
| **Courier** | Carry a sealed guild parcel to a named person in another town or village (never to the giver's enemies). They are marked once you get near; right-click them and choose *Deliver the guild parcel*. Ambushes may wait on the road; if they knock you out they take the parcel, and you have an hour to win it back. |
| **Recover** | A stolen item lies in a hostile camp. Get it back any way you like. |

Difficulty comes from the game data (stats, armour, how many you face), on one scale from Very Easy to Very Hard within each rank, and
the pay follows it, with a small bonus for far-off targets. Item work pays from the goods' real shop price.

## Finding your targets

Fight quests start with a **rumour** told from where you are: *"The Dust Bandits were last seen roaming north-east of here, a short
walk out, heading west."* Their targets show on the map only once you get close. If you lose them:

- the clerk sells better and fresher rumours, again and again;
- townsfolk may know something: right-click a person and choose "Ask about guild work" (the row shows only on people willing to talk about it today, and not everyone has heard anything),
  and what they say can be spot on or badly off;
- a rumour that names a town or landmark puts that place on your map, as if you had found it;
- spotting the targets yourself updates the rumour.

Couriers, recover quests and camps are marked as usual. The setting *Fight markers always* marks fight targets all the time.

## Handing in goods

Press *Hand in* at the clerk: your inventory opens, and the goods that count get a small yellow circle. Click them to pick them, then
press *Hand in*. You can hand in part of a big order now and the rest later; once anything is delivered the quest can't fail, and
giving it up pays for what you brought. Worn gear is never taken.

## Settings

Esc > Settings > Mods > RadiantQuests. The main groups:

- **Features:** each quest kind on or off, item quests, spawning targets when none are near, map markers, *Fight markers always*.
- **Ranks:** the rep each rank needs, and when factions start giving work.
- **Rewards and penalties:** cats and rep multipliers, the cost of failing or abandoning.
- **Time limits, Targets and Boards:** quest time, the quest area, how many quests a board shows, out-of-region quests, the mix of
  fights and item work.
- **Look:** the quest tracker and window backgrounds. Windows can be moved and resized; A- and A+ change the text size.

`overrides.json` in the mod folder can add or remove individual targets, items and spawn groups (for odd modded entries).

## Adding and removing

Safe to add to a running game. To remove it, untick it: saves keep working, your guild rank and quests go with the mod's save data, and
quest items (the guild parcel, a recovered item) become ordinary items.

## Building from source

Run `build.bat` (it builds against the installed Meitou and copies the mod into `Kenshi\mods\RadiantQuests`). Developer notes are in
HANDOVER.txt and DESIGN.md.

## License

GPLv3 or later (see LICENSE).
