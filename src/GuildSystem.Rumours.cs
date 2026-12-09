// Radiant Quests for Meitou. GPLv3 or later.
// Clerk rumours (his design, 2026-11-24): no map markers for where to get a quest's goods (Kenshi gives little help); instead the clerk tells
// what they have heard, from the game data. The free rumour is very general; you may pay the clerk for a better one (twice). A rumour is
// kept with the quest, so the journal shows it again whenever you look.
//   0 (free): what kind of place, and near or far ("Said to turn up in ruins, some way from here.")
//   1:        + the direction and the region ("...to the north-east, in the Bonefields.")
//   2:        the nearest place by name ("Try the Lost Library, to the north-east, in the Bonefields.")
// Goods sold in shops get the same steps about the shops; animal parts name the beasts.
using System.Numerics;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed partial class GuildSystem
{
    /// <summary>The best rumour a clerk can give.</summary>
    const int MostRumour = 2;

    /// <summary>Whether a quest's goods need finding (supply, gear, find): those get rumours.</summary>
    static bool HasRumours(Quest q) => q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find || IsFight(q);

    /// <summary>Hunts and kills (found by rumour, his rule 2026-11-25); a camp to clear keeps its marker.</summary>
    public static bool IsFight(Quest q) => q.Kind is Catalog.Hunt or Catalog.Cull or GroupQuest.KindId or CaptureQuest.KindId || q.Hunted;

    /// <summary>The day of the game (1 = the first).</summary>
    static int Day(World world) => (int)Math.Floor(world.GameHours / 24) + 1;

    /// <summary>Adds a line to the quest's "heard" log (day-stamped; the newest 6 are kept) and makes it the rumour shown.</summary>
    static void Heard(Quest q, string line, int day = 0, bool lead = true)
    {
        // (lead false: news for the journal only, the quest's lead stays: his report, 2026-11-29, "1 found in town X" replaced the list.)
        if (lead) q.Rumour = line;
        string logged = day > 0 ? $"Day {day}: {line}" : line;
        if (q.RumourLog.Count > 0 && q.RumourLog[^1] == logged) return;
        q.RumourLog.Add(logged);
        if (q.RumourLog.Count > 6) q.RumourLog.RemoveAt(0);
    }

    /// <summary>What the next better rumour costs: a tenth of the quest's pay, then a quarter (at least 20 cats, in tens).</summary>
    static long RumourCost(Quest q) => Math.Max(20, (long)Math.Round(q.CatsNow
        * (q.RumourLevel == 0 ? 0.10 : q.RumourLevel < MostRumour ? 0.25 : 0.10) / 10) * 10);

    void BuyBetterRumour(World world, BuyRumour b)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == b.QuestId) is not { } q || !HasRumours(q) || q.Done) return;
        if (ClerkInReach(world, b.Clerk) is not { } clerk) return;
        if (q.RumourLevel >= MostRumour && !IsFight(q))
        {
            RadiantQuestsMod.Toast("The clerk has told you all they know.");
            return;
        }
        long cost = RumourCost(q);
        if (world.Player.Money < cost)
        {
            RadiantQuestsMod.Toast($"The clerk wants {cost} cats for what else they have heard.");
            return;
        }
        Access.Pay(world, -cost);
        q.RumourLevel = Math.Min(MostRumour, q.RumourLevel + 1);
        Heard(q, RumourOf(world, q, q.RumourLevel, new Vector2(clerk.Position.X, clerk.Position.Z)), Day(world));
        RevealNamed(world);
        _dirty = true;
        RadiantQuestsMod.Toast($"-{cost} cats. {q.Rumour}");
    }

    /// <summary>The rumour of level <paramref name="level"/> for a quest's goods, heard at the clerk where it was taken.</summary>
    string RumourOf(World world, Quest q, int level, Vector2? here = null)
    {
        if (IsFight(q)) return FightRumour(world, q, level, here ?? new Vector2(q.AnchorX, q.AnchorZ));
        var from = new Vector2(q.AnchorX, q.AnchorZ);
        var members = ItemCat.MembersOf(q.TargetId);
        if (q.MinWorth > 0)
        {
            int least = (int)(q.MinWorth * ItemQuestKinds.WorthGrace);
            members = members.Where(id => ItemCat.Items.TryGetValue(id, out var f) && f.ValueHi >= least).ToHashSet(StringComparer.Ordinal);
        }
        var ids = members.OrderBy(m => m, StringComparer.Ordinal).ToList();
        // Only shops you can really use (his report: a rumour named New Kralia, where the Kral's Chosen attack you): a town or village with
        // a market, owned by a faction not hostile to you now. Checked when the rumour is told, so mods that change places are followed.
        // (Only towns whose shops usually have it in stock: his report, 2026-11-25.)
        var shops = ids.SelectMany(id => SitesSelling(id, from, LikelyStock)).DistinctBy(s => s.Index).Where(Usable)
            .OrderBy(s => Vector2.Distance(s.At, from)).ThenBy(s => s.Index).ToList();
        var loot = ids.SelectMany(id => SitesHolding(id, from)).DistinctBy(s => s.Index).OrderBy(s => Vector2.Distance(s.At, from)).ThenBy(s => s.Index).ToList();
        // A place with a shop that sells it is named as a shop, not again as a place to search.
        if (shops.Count > 0) loot = [.. loot.Where(l => shops.All(sh => sh.Index != l.Index))];
        var beasts = ids.SelectMany(id => ItemCat.Items.TryGetValue(id, out var f) && f.DroppedBy is { } by ? by : [])
            .Distinct(StringComparer.Ordinal).Select(r => _data.Db.Find(r)?.Name?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Take(3).ToList();

        var parts = new List<string>();
        q.HasHint = false;
        // Animal parts: who to hunt and where they live (the regions their groups spawn in), not loot places.
        if (beasts.Count > 0)
        {
            var homes = BeastHomes(ids, from);
            parts.Add(level == 0 ? "Cut from the bodies of certain beasts."
                : $"Cut from the bodies of {Join(beasts!)}" + (homes.Count > 0 ? $", which live in {Join(homes)}." : "."));
            loot = [];
        }
        // Gear: what counts, when the kind has only a few items (so a near miss is never a mystery), and who wears it here.
        if (q.Kind == ItemQuestKinds.Gear)
        {
            var kinds = ItemCat.MembersOf(q.TargetId).Select(id => ItemCat.Items.TryGetValue(id, out var f) ? f.Name : "").Where(n => n.Length > 0)
                .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (kinds.Count <= 4) parts.Add($"Counts: {Join(kinds)}.");
            var wearers = ids.SelectMany(id => ItemCat.Items.TryGetValue(id, out var f) ? f.WornBy : [])
                .Distinct(StringComparer.Ordinal).Select(t => Access.SpawnFaction(t)).Where(f => f >= 0 && f != _data.PlayerFaction)
                .Distinct().Select(f => Cat.FactionNames.GetValueOrDefault(_data.FactionId(f) ?? "", "")).Where(n => n.Length > 0)
                .OrderBy(n => n, StringComparer.Ordinal).Take(3).ToList();
            if (wearers.Count > 0) parts.Add(level == 0 ? "Some people around here wear them." : $"{Join(wearers)} wear them.");
        }
        if (shops.Count > 0)
        {
            var near = shops[0];
            parts.Add(level switch
            {
                0 => $"Some shops usually have them, {Far(near.At, from)}.",
                1 => $"{TownKind(near)}{InRegion(near.At)}, {Far(near.At, from)} to the {Way(near.At, from)}, usually has them.",
                _ => $"Shops in {Join([.. shops.Take(2).Select(s => s.Name.Trim())])} usually have them ({Way(near.At, from)}).",
            });
            if (level >= MostRumour) _named.AddRange(shops.Take(2).Select(s => s.Index));
            // The towns pointed to really have it (his rule, 2026-11-25), the one a good lead describes too: StockSure fills their shops
            // before your squad gets there.
            if (level >= 1)
                foreach (var s in shops.Take(level >= MostRumour ? 2 : 1))
                    if (!q.StockSites.Contains(s.Index)) q.StockSites.Add(s.Index);
        }
        if (loot.Count > 0 && (shops.Count == 0 || level == MostRumour || q.Kind == ItemQuestKinds.Find))
        {
            var near = loot[0];
            parts.Add(level switch
            {
                0 => $"Said to turn up in {Places(loot)}, {Far(near.At, from)}.",
                1 => $"Said to turn up in {Places(loot)}, {Far(near.At, from)} to the {Way(near.At, from)}{InRegion(near.At)}.",
                _ => $"Try {near.Name.Trim()}, {Far(near.At, from)} to the {Way(near.At, from)}{InRegion(near.At)}.",
            });
            if (level >= MostRumour) _named.Add(near.Index);
        }
        if (parts.Count == 0) parts.Add("The clerk has heard nothing of where to get them.");
        return string.Join(" ", parts);
    }

    /// <summary>The place the best rumour names, marked on the map.</summary>
    static void Hint(Quest q, Vector2 at)
    {
        q.HasHint = true;
        (q.HintX, q.HintZ) = (at.X, at.Y);
    }

    /// <summary>How far the nearest shop you can use that sells <paramref name="item"/> is from <paramref name="from"/> (null: none).</summary>
    public float? NearestShop(string item, Vector2 from) =>
        SitesSelling(item, from, LikelyStock).Where(Usable).Select(s => (float?)Vector2.Distance(s.At, from)).FirstOrDefault();

    /// <summary>
    /// The lead a quest's goods come with when taken (his call, 2026-11-25: item work shouldn't be a hunt): Supply the best (the shops' towns by
    /// name, put on your map); Find a direction and region; Gear only the vague word (who wears it): gear needn't point to a shop.
    /// </summary>
    static int FreeRumourLevel(Quest q) => q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Find ? 1 : 0;   // (his call, 2026-11-29: a good lead, not the best)

    /// <summary>
    /// Supply quests (his call, 2026-11-25): a real shop's stock. When one of yours stands near a trader whose stock holds the goods, say so
    /// (once per town and half day): "For sale in Treefall: Ralf has 14." Only loaded shops are seen, so it is news of where you are.
    /// </summary>
    void StockNews(World world, Quest q)
    {
        StockSure(world, q);
        if (q.Kind is not (ItemQuestKinds.Supply or ItemQuestKinds.Find) || q.Done || q.Have >= q.Need) return;
        var need = new WorldAccess.ItemNeed(ItemCat.MembersOf(q.TargetId), 0, "", _data.FactionIndex(q.GiverFaction));
        var shops = Access.ShopsStocking(world, need, StockLook);
        if (shops.Count == 0) return;
        var best = shops.OrderByDescending(s => s.Units).ThenBy(s => s.Trader, StringComparer.Ordinal).First();
        if (best.Site == q.StockNewsSite && world.GameHours - q.StockNewsHours < 12) return;
        if (best.Site == q.Site) return;   // (the town that asked lacks it: its own shops are no news)
        q.StockNewsSite = best.Site;
        q.StockNewsHours = world.GameHours;
        // (Named by the rumour's town when the shop stands in it: two towns can share a place.)
        int named = q.StockSites.FirstOrDefault(st => Access.YoursAtSite(world, st, StockLook), -1);
        string town = Access.Site(named >= 0 ? named : best.Site)?.Name.Trim() ?? "town";
        string others = shops.Count > 1 ? $" ({shops.Count - 1} more shop{(shops.Count > 2 ? "s" : "")} here too)" : "";
        string line = $"For sale in {town}: {best.Trader} has {best.Units} {q.TargetName}{others}.";
        Heard(q, line, Day(world), lead: false);
        _dirty = true;
        RadiantQuestsMod.Toast(line);
    }

    /// <summary>How likely a town's shops must be to stock an item for a rumour to name it, or for Supply to ask it (stock is a roll).</summary>
    const float LikelyStock = 0.25f;   // (named towns get their stock made sure of, so a plausible shop is enough)

    /// <summary>
    /// A shop town a rumour named for the goods (his rule, 2026-11-25: "it should be in stock somewhere, not just a possibility"): once its shops
    /// are loaded (your squad near), they get what is still needed if none has it. Once per town and quest.
    /// </summary>
    void StockSure(World world, Quest q)
    {
        if (q.Kind is not (ItemQuestKinds.Supply or ItemQuestKinds.Find) || q.Done || q.Have >= q.Need) return;
        // A quest taken before 0.11.8 (its towns were named on odds alone): its best rumour is told again once, with towns that do stock it.
        if (q.RumourLevel >= MostRumour && q.StockSites.Count == 0 && !q.StockedSites.Contains(-1))
        {
            q.StockedSites.Add(-1);
            Heard(q, RumourOf(world, q, q.RumourLevel), Day(world));
            RevealNamed(world);
            _dirty = true;
        }
        if (q.StockSites.Count == 0) return;
        string? record = ItemCat.MembersOf(q.TargetId).OrderBy(id => id, StringComparer.Ordinal)
            .FirstOrDefault(id => ItemCat.TownsSelling.ContainsKey(id));
        if (record is null) return;
        foreach (int site in q.StockSites.ToList())
        {
            if (Access.Site(site) is not { } where) continue;
            // Stock is made sure of only while none of yours is in the town (his report, 2026-11-29: goods appeared in a shop after he had
            // bought there): the town loads well before your squad walks in, and a later visit finds it restocked, as a shop would be.
            bool inside = Access.YoursAtSite(world, site, where.Radius + 300);
            int added = Access.SeedStock(world, site, record, Math.Max(1, q.Need - q.Have), add: !inside);
            if (added >= 0)
            {
                if (added > 0) RadiantQuestsMod.Detail($"quest #{q.Id}: {added} {record} put in the shops of {where.Name.Trim()} (site {site})");
                if (q.ShoplessSite == site) q.ShoplessSite = -1;
                continue;
            }
            // No shop of the town is in the world. While nobody of yours is there, it just isn't loaded; but one of yours standing in it
            // for a quarter game hour with still no shop means it has none now (his report, 2026-11-25: Treefall held only a camp).
            if (!Access.YoursAtSite(world, site, ShoplessLook)) { if (q.ShoplessSite == site) q.ShoplessSite = -1; continue; }
            if (q.ShoplessSite != site) { (q.ShoplessSite, q.ShoplessSince) = (site, world.GameHours); continue; }
            if (world.GameHours - q.ShoplessSince < 0.25) continue;
            q.ShoplessSite = -1;
            if (!_s.NoShopSites.Contains(site)) _s.NoShopSites.Add(site);
            q.StockSites.Remove(site);
            string town = where.Name.Trim();
            Heard(q, RumourOf(world, q, q.RumourLevel), Day(world));
            RevealNamed(world);
            _dirty = true;
            Notices.Post($"Nobody in {town} sells {q.TargetName} any more. {q.Rumour}");
            return;
        }
    }

    /// <summary>"A Western Hive village" / "A Shek Kingdom town": the kind of place a good lead describes, by its owner now.</summary>
    string TownKind(SiteInfo site)
    {
        var town = _data.Sites[site.Index].Town;
        string owner = town.Faction is { } f ? Cat.FactionNames.GetValueOrDefault(f, "") : "";
        string kind = town.Type == Meitou.Data.Gameplay.TownType.Village ? "village" : "town";
        return owner.Length > 0 ? $"A {owner} {kind}" : $"A {kind}";
    }

    /// <summary>How near a town's centre one of yours must stand for its having no shop to be noticed.</summary>
    const float ShoplessLook = 1500;

    /// <summary>How near a trader one of yours must be for its stock to be seen (a town's size).</summary>
    const float StockLook = 2500;

    /// <summary>Whether a shop at <paramref name="site"/> can be used: a town or village, owned by a faction not hostile to you now.</summary>
    bool Usable(SiteInfo site)
    {
        var town = _data.Sites[site.Index].Town;
        if (town.Type is not (Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)) return false;
        if (_s.NoShopSites.Contains(site.Index)) return false;
        int owner = town.Faction is { } f ? _data.FactionIndex(f) : -1;
        return owner < 0 || owner == _data.PlayerFaction || !Access.Hostile(owner, _data.PlayerFaction);
    }

    /// <summary>
    /// An animal part offer's note (his rule, 2026-11-30: how far it may be is known before taking it): "Goats, found in Border Zone or Okran's
    /// Gulf": the animals that all give it, and where they live (nearest to <paramref name="from"/> first).
    /// </summary>
    public string PartNote(string item, Vector2 from)
    {
        if (ItemCat.AllDrop.GetValueOrDefault(item) is not { Count: > 0 } races) return "";
        var names = races.Select(r => Cat.FindTarget(Catalog.Hunt, r)?.Name?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Distinct()
            .OrderBy(n => n, StringComparer.Ordinal).Take(2).Select(n => n!.EndsWith('s') ? n : n + "s").ToList();
        if (names.Count == 0) return "";
        var homes = BeastHomes([item], from);
        return Join(names) + (homes.Count > 0 ? $", found in {string.Join(" or ", homes)}" : "");
    }

    /// <summary>The names of the regions where the beasts whose bodies give <paramref name="ids"/> live (local ones first, at most two).</summary>
    List<string> BeastHomes(List<string> ids, Vector2 from)
    {
        string? hereRegion = Access.Region(from);
        var races = ids.SelectMany(id => ItemCat.Items.TryGetValue(id, out var f) && f.DroppedBy is { } by ? by : []).Distinct(StringComparer.Ordinal);
        var regions = new List<string>();
        foreach (var race in races)
            if (Cat.FindTarget(Catalog.Hunt, race) is { } t)
                foreach (var template in Survey.AnyTemplates(Cat, t))
                    if (Cat.TemplateRegions.GetValueOrDefault(template) is { } rs)
                        regions.AddRange(rs);
        return [.. regions.Distinct(StringComparer.Ordinal).OrderBy(r => r == hereRegion ? 0 : 1).ThenBy(r => r, StringComparer.Ordinal)
            .Select(r => _data.Db.Find(r)?.Name?.Trim() ?? "").Where(n => n.Length > 0).Take(2)];
    }

    /// <summary>What a fight quest is after, as people say it: "The Fell Hyena", "The Dust Bandits", "The Dust Bandit Loner", "A group of 7 Dust Bandits".</summary>
    /// <summary>Who(q) inside a sentence: "the Dust Bandits"; a wanted man keeps his name as it is.</summary>
    static string WhoInLine(Quest q) => q.Kind == CaptureQuest.KindId ? Who(q) : Who(q).ToLowerInvariant()[..1] + Who(q)[1..];

    static string Who(Quest q) => q.Kind == CaptureQuest.KindId ? q.TargetName : q.Hunted ? $"{q.HuntName}{(q.HuntName.EndsWith('s') ? "" : "s")} (they carry {q.TargetName})" : CountQuest.IsLoner(q) ? "The " + Quest.LonerName(q.TargetName)
        : q.Kind == GroupQuest.KindId ? $"A group of {q.GroupSize} {q.TargetName}" : "The " + q.TargetName;

    /// <summary>
    /// A fight quest's rumour (his rules, 2026-11-25): where its targets are NOW, told from where it is asked (<paramref name="here"/>: the
    /// clerk, or the townsperson): "The Dust Bandits were last seen roaming north-east of here, close by." Level 1 adds the region, level 2
    /// the nearest named place. It doesn't follow them after: lose them, and ask again (the clerk for cats, townsfolk for free).
    /// </summary>
    string FightRumour(World world, Quest q, int level, Vector2 here)
    {
        bool one = CountQuest.IsLoner(q) || q.Kind == CaptureQuest.KindId;
        if (!_markers.TryGetValue(q.Id, out var seen) || seen.Count == 0)
            return $"Nobody has seen {Who(q).ToLowerInvariant().Replace("the ", "the ")} around here lately.";
        var at = seen.OrderBy(m => Vector2.Distance(m, here)).First();
        string where = Vector2.Distance(at, here) < 1500 ? "right around here" : $"{Way(at, here)} of here, {Distance(at, here)}";
        string verb = one ? "was last seen" : "were last seen";
        // A hunted part: where such animals live, so how far it may be is known (his rule, 2026-11-30).
        string homes = q.Hunted && BeastHomes([q.TargetId], here) is { Count: > 0 } hs ? $" They live in {Join(hs)}." : "";
        return level switch
        {
            0 => $"{Who(q)} {verb} roaming {where}{Heading(world, q, at)}.{homes}",
            1 => $"{Who(q)} {verb} roaming {where}{InRegion(at)}{Heading(world, q, at)}.{homes}",
            _ => $"{Who(q)} {verb} roaming {where}{InRegion(at)}{Landmark(at, q.Site)}{Heading(world, q, at)}.{homes}",
        };
    }

    /// <summary>
    /// A townsperson's word on a fight quest (his rule, 2026-11-25: from really bad to really good): <paramref name="quality"/> 0 really bad
    /// (the way one step off, the distance one word off), 1 poor (only roughly which way), 2 fair (way and distance), 3 good (+ region), 4
    /// great (+ nearest named place). Told from where they stand.
    /// </summary>
    string VillagerRumour(World world, Quest q, int quality, Vector2 here, Dice dice)
    {
        if (!_markers.TryGetValue(q.Id, out var seen) || seen.Count == 0) return "";
        var at = seen.OrderBy(m => Vector2.Distance(m, here)).First();
        string verb = CountQuest.IsLoner(q) || q.Kind == CaptureQuest.KindId ? "was last seen" : "were last seen";
        if (Vector2.Distance(at, here) < 1500 && quality >= 2) return $"{Who(q)} {verb} roaming right around here.";
        string way = Way(at, here), far = Distance(at, here);
        if (quality == 0)
        {
            way = WayOff(way, dice.Chance(0.5) ? 1 : -1);
            far = DistanceOff(far, dice.Chance(0.5) ? 1 : -1);
        }
        return quality switch
        {
            0 => $"{Who(q)} {verb} roaming {way} of here, {far}, I think.",
            1 => $"I heard {WhoInLine(q)} {(CountQuest.IsLoner(q) || q.Kind == CaptureQuest.KindId ? "is" : "are")} somewhere out {way}.",
            2 => $"{Who(q)} {verb} roaming {way} of here, {far}{Heading(world, q, at)}.",
            3 => $"{Who(q)} {verb} roaming {way} of here, {far}{InRegion(at)}{Heading(world, q, at)}.",
            _ => $"{Who(q)} {verb} roaming {way} of here, {far}{InRegion(at)}{Landmark(at, q.Site)}{Heading(world, q, at)}.",
        };
    }

    /// <summary>
    /// Fight quests (each look): the targets' middle sampled once a game hour; the move between two samples is the way they're heading.
    /// </summary>
    void Trail(World world, Quest q, List<Vector2> markers)
    {
        if (q.TrailHours >= 0 && world.GameHours - q.TrailHours < 1) return;
        var mid = markers.Aggregate(Vector2.Zero, (a, m) => a + m) / markers.Count;
        if (q.TrailHours >= 0) (q.MoveX, q.MoveZ, q.HasMove) = (mid.X - q.TrailX, mid.Y - q.TrailZ, true);
        (q.TrailX, q.TrailZ, q.TrailHours) = (mid.X, mid.Y, world.GameHours);
    }

    /// <summary>
    /// ", heading west" or ", staying put" for the targets at <paramref name="at"/> (his rule, 2026-12-02: every fair rumour has it, the first
    /// one at the clerk too, so far-off targets can be found): where the group there is walking to (Meitou's squad: patrol point or the town it
    /// travels to), else its last hour's move; "" when neither is known.
    /// </summary>
    string Heading(World world, Quest q, Vector2 at)
    {
        if (Access.Groups(world).Where(g => g.Standing > 0 && Vector2.Distance(g.At, at) <= 600).OrderBy(g => Vector2.Distance(g.At, at)).ThenBy(g => g.Id)
                .FirstOrDefault() is { } group)
        {
            // (No way chosen yet - a group just brought in picks one within seconds - falls to the last hour's move: "staying put" only once
            // it really stood an hour.)
            if (group.Going is { } going && Vector2.Distance(going, group.At) >= HeadingMove * 2) return $", heading {Way(going, group.At)}";
        }
        return TrailHeading(q);
    }

    /// <summary>", heading west" (their last hour's move), ", staying put" (hardly moved), or "" (not known yet).</summary>
    static string TrailHeading(Quest q)
    {
        if (!q.HasMove) return "";
        var move = new Vector2(q.MoveX, q.MoveZ);
        if (move.Length() < HeadingMove) return ", staying put";
        var now = new Vector2(q.TrailX, q.TrailZ);
        return $", heading {Way(now, now - move)}";
    }

    /// <summary>How far targets must have moved in an hour to be "heading" somewhere.</summary>
    const float HeadingMove = 500;

    static readonly string[] s_ways = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];
    static readonly string[] s_fars = ["just outside town", "a short walk out", "a good walk off", "a long trek away", "far out in the wastes"];

    static string WayOff(string way, int step) => Array.IndexOf(s_ways, way) is var i and >= 0 ? s_ways[(i + step + 8) % 8] : way;

    static string DistanceOff(string far, int step) => Array.IndexOf(s_fars, far) is var i and >= 0 ? s_fars[Math.Clamp(i + step, 0, s_fars.Length - 1)] : far;

    /// <summary>How far, as people in the wastes say it: five steps from just outside town to far out in the wastes.</summary>
    static string Distance(Vector2 at, Vector2 from) => Vector2.Distance(at, from) switch
    {
        < 6000 => "just outside town",
        < 15000 => "a short walk out",
        < 35000 => "a good walk off",
        < 80000 => "a long trek away",
        _ => "far out in the wastes",
    };

    /// <summary>", near Shark" (the nearest named place within 8000 units, never <paramref name="skip"/>: the quest's own town), or "".</summary>
    string Landmark(Vector2 at, int skip = -1)
    {
        if (Access.SitesNear(at, 8000).Where(s => s.Index != skip).OrderBy(s => Vector2.Distance(s.At, at)).FirstOrDefault() is not { } site) return "";
        _named.Add(site.Index);
        return $", near {site.Name.Trim()}";
    }

    /// <summary>The places named by the rumour being made (site indices); <see cref="RevealNamed"/> puts them on the map.</summary>
    readonly List<int> _named = [];

    /// <summary>
    /// A rumour that names a town or landmark puts it on your map, as if you had found it (his rule, 2026-11-25): discovered and marked new,
    /// as a map item does. The region alone is the vaguer word and reveals nothing.
    /// </summary>
    void RevealNamed(World world)
    {
        foreach (int site in _named.Distinct())
            if (world.Player.Know(site, Meitou.Simulation.Player.TownKnowledge.Discovered | Meitou.Simulation.Player.TownKnowledge.Recent))
                RadiantQuestsMod.Detail($"rumour revealed site {site} on the map ({Access.Site(site)?.Name.Trim()} at {Access.Site(site)?.At.X:0} {Access.Site(site)?.At.Y:0})");
        _named.Clear();
    }

    /// <summary>
    /// Fight quests (each look): the first rumour once the targets are known (told at the clerk); and when one of yours sees a target (within
    /// sight), "Your squad spotted them" (logged at most every two game hours).
    /// </summary>
    void FightNews(World world, Quest q, List<Vector2> markers)
    {
        if (!IsFight(q) || q.Done) return;
        if (q.Rumour.Length == 0 && markers.Count > 0)
        {
            // (A hunted part's first word is the best one, the place they are near: his rule, 2026-11-30; they may move on, so ask again.)
            Heard(q, FightRumour(world, q, q.Hunted ? MostRumour : 0, new Vector2(q.AnchorX, q.AnchorZ)), Day(world));
            RevealNamed(world);
            q.HeadingPending = !q.Rumour.Contains(", heading ", StringComparison.Ordinal) && !q.Rumour.Contains(", staying put", StringComparison.Ordinal);
        }
        // The clerk's word without a heading (the group hadn't picked its way yet): told again with it as soon as it is known (his rule,
        // 2026-12-02: the first rumour has the heading, so far-off targets can be found). The same line, replaced, not a new one.
        else if (q.HeadingPending && markers.Count > 0)
        {
            var anchor = new Vector2(q.AnchorX, q.AnchorZ);
            var at = markers.OrderBy(m => Vector2.Distance(m, anchor)).First();
            if (Heading(world, q, at).Length > 0)
            {
                q.HeadingPending = false;
                string old = q.Rumour, line = FightRumour(world, q, q.Hunted ? MostRumour : q.RumourLevel, anchor);
                _named.Clear();   // (the same place as before: nothing new to reveal)
                q.Rumour = line;
                int i = q.RumourLog.FindLastIndex(l => l.EndsWith(old, StringComparison.Ordinal));
                if (i >= 0) q.RumourLog[i] = q.RumourLog[i][..^old.Length] + line;
            }
        }
        var near = markers.FirstOrDefault(m => Access.YoursNearPoint(world, m, SightReach));
        if (near == default) return;
        bool news = q.SightHours < 0 || world.GameHours - q.SightHours > 2;
        q.SightHours = world.GameHours;
        (q.SeenX, q.SeenZ) = (near.X, near.Y);
        if (news) Heard(q, $"Your squad spotted {WhoInLine(q)}{InRegion(near)}{Landmark(near, q.Site)}.", Day(world));
        _named.Clear();   // (your own squad's sighting names a place you are next to: nothing to reveal)
    }

    /// <summary>
    /// A townsperson asked about your guild work (his rule, 2026-11-25: free but vague): for each running quest they may know something
    /// (half the time; one answer per quest per 6 game hours): a rough fresh rumour of a fight's targets, or the general word on goods.
    /// </summary>
    void AskTown(World world, AskTownsfolk a)
    {
        string name = world.Characters.NameOf(a.Npc);
        if (name.Length == 0) name = "They";
        var here = Access.At(world, a.Npc) ?? Vector2.Zero;
        // The first barman asked points you to the nearest guild hall and it goes on your map (his rule, 2026-12-09: once per game).
        if (!_s.HallPointed && _clerks.TryGetValue(a.Npc, out var keeper) && IsTownKeeper(keeper) && NearestHall(here) is { } hall)
        {
            _s.HallPointed = true;
            world.Player.Know(hall.Site, Meitou.Simulation.Player.TownKnowledge.Discovered | Meitou.Simulation.Player.TownKnowledge.Recent);
            Notices.Post($"{name}: \"The Adventurers' Guild? They keep a {hall.What} {Way(hall.At, here)} of here, {Far(hall.At, here)}{InRegion(hall.At)}. "
                + "Can't miss it. I've marked it on your map.\"");
            _dirty = true;
        }
        var told = new List<string>();
        foreach (var q in _s.Quests.Where(q => !q.Done && HasRumours(q)).OrderBy(q => q.Id))
        {
            // The same person tells the same thing all day (asking again doesn't reroll); asking around does (his rule).
            var dice = new Dice(world.Seed ^ Rng.Mix(((ulong)(uint)a.Npc.Slot << 32 | (uint)a.Npc.Generation) * 0x9E3779B97F4A7C15UL
                + (ulong)q.Id * 0xC2B2AE3D27D4EB4FUL + (ulong)Day(world)));
            if (!dice.Chance(VillagerKnows)) continue;
            string line;
            if (IsFight(q))
            {
                double r = dice.Double();
                int quality = r < 0.20 ? 0 : r < 0.45 ? 1 : r < 0.75 ? 2 : r < 0.92 ? 3 : 4;
                line = VillagerRumour(world, q, quality, here, dice);
                if (line.Length == 0) continue;
                // A villager's word is kept as a rumour only when nothing better was bought.
                if (q.RumourLevel == 0) Heard(q, line, Day(world));
            }
            else
            {
                line = RumourOf(world, q, 0, here);
                if (q.RumourLevel == 0) Heard(q, line, Day(world));
            }
            told.Add($"{q.Describe()}: \"{line}\"");
        }
        RevealNamed(world);
        _dirty = true;
        // Each answer names its quest and goes to the message log too, where it stays (his report, 2026-11-29); the journal keeps it.
        if (told.Count == 0) Notices.Post($"{name} hasn't heard anything about your work.");
        else foreach (var t in told) Notices.Post($"{name} on {t}");
    }

    /// <summary>The guild hall or outpost nearest to <paramref name="at"/> (the guild's own towns on the map), or null.</summary>
    (int Site, Vector2 At, string What)? NearestHall(Vector2 at)
    {
        (int Site, Vector2 At, string What)? best = null;
        float bestD = float.MaxValue;
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            var site = _data.Sites[i];
            var town = site.Replacement ?? site.Town;
            if (town.Faction != Halls.HallsPhase.FactionId) continue;
            var p = new Vector2(site.Position.X, site.Position.Z);
            float d = Vector2.Distance(p, at);
            if (d >= bestD) continue;
            bestD = d;
            best = (i, p, town.Name.Contains("Outpost", StringComparison.OrdinalIgnoreCase) ? "small outpost" : "hall");
        }
        return best;
    }

    /// <summary>How likely a townsperson is to have heard anything of one of your quests (the rest know nothing).</summary>
    const double VillagerKnows = 0.4;

    /// <summary>"near here", "some way off", "far from here", by the straight distance.</summary>
    static string Far(Vector2 at, Vector2 from) => Vector2.Distance(at, from) switch
    {
        < 25000 => "not far from here",
        < 70000 => "some way off",
        _ => "far from here",
    };

    /// <summary>The compass way from <paramref name="from"/> to <paramref name="at"/> (the map's north is -Z, east +X).</summary>
    static string Way(Vector2 at, Vector2 from)
    {
        var d = at - from;
        double deg = (Math.Atan2(d.X, -d.Y) * 180 / Math.PI + 360) % 360;
        string[] names = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];
        return names[(int)Math.Round(deg / 45) % 8];
    }

    /// <summary>", in the Bonefields" (the region's name), or "".</summary>
    string InRegion(Vector2 at) => Access.Region(at) is { } id && _data.Db.Find(id)?.Name?.Trim() is { Length: > 0 } name ? $", in {name}" : "";

    /// <summary>What kind of places hold it: "ruins", "camps and nests", ... from the nearest few.</summary>
    string Places(List<SiteInfo> sites)
    {
        var kinds = sites.Take(5).Select(s => _data.Sites[s.Index].Town.Type switch
        {
            Meitou.Data.Gameplay.TownType.Nest or Meitou.Data.Gameplay.TownType.NestMarker => "nests",
            Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village => "towns",
            Meitou.Data.Gameplay.TownType.PointOfInterest => "ruins",
            _ => "camps and outposts",
        }).Distinct().Take(2).ToList();
        return Join(kinds);
    }

    static string Join(List<string> words) => words.Count switch
    {
        0 => "",
        1 => words[0],
        _ => string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1],
    };
}
