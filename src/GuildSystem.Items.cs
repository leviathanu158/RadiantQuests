// Radiant Quests for Meitou. GPLv3 or later.
// The engine's part of the item framework (his design, 2026-11-24), shared by every item quest type: the sale watch (one of yours selling an
// item a quest cares about), where an item is sold (the towns now on the map whose shops stock it), and an ambush along a route (a hostile
// group brought in near a point, out of sight, for the harder courier work).
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Trading;

namespace RadiantQuests;

public sealed partial class GuildSystem : ITradeObserver
{
    static ItemCatalog ItemCat => RadiantQuestsMod.Items;

    /// <summary>How near one of yours must stand to a clerk to deal with it (units).</summary>
    public static float ClerkReachUnits => ClerkReach;

    /// <summary>How near a contact your characters must be to deal with them: a whole hall compound counts at a guild hall (its store and
    /// cages stand apart from the clerk), else the clerk's own reach. One reach for every deal there (audit H1: the store gave nothing to
    /// anyone between 300 and 900 at a hall).</summary>
    public float ReachOf(ClerkInfo clerk) => clerk.Faction == Halls.HallsPhase.FactionId ? HallReach : ClerkReach;

    /// <summary>
    /// A deal was made: when one of yours sold an item to a trader, each running quest is told (an item quest checks whether the item it gave
    /// or wants is gone with it). Only this mod's own state changes here (Meitou's rule for trade observers).
    /// </summary>
    // (Meitou drops an observer that throws, and kills would silently stop counting: each is contained and logged - audit H4.)
    public void Traded(World world, in TradeSale sale)
    {
        try { TradedCore(world, sale); }
        catch (Exception e) { RadiantQuestsMod.LogException("a sale (item quests)", e); }
    }

    void TradedCore(World world, TradeSale sale)
    {
        if (sale.Kind != TradeSaleKind.WindowSell || sale.Buyback || _s.Quests.Count == 0) return;
        if (sale.Seller.Faction != _data.PlayerFaction && !Access.IsYours(world, sale.Seller.Character)) return;
        foreach (var q in _s.Quests)
            if (QuestTypes.Of(q.Kind) is { } type)
                try { type.Sold(world, this, q, sale.Record); }
                catch (Exception e) { RadiantQuestsMod.Log($"sale check of quest #{q.Id} skipped: {e.Message}"); }
        _dirty = true;
    }

    /// <summary>The towns on the map now (sites) whose shops stock <paramref name="item"/>, nearest to <paramref name="from"/> first.</summary>
    public List<SiteInfo> SitesSelling(string item, Vector2 from, float least = 0)
    {
        if (!ItemCat.TownsSelling.TryGetValue(item, out var towns)) return [];
        var set = new HashSet<string>(towns, StringComparer.Ordinal);
        var list = new List<SiteInfo>();
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            var town = _data.Sites[i].Town;
            if (!set.Contains(town.Id) && least <= 0) continue;
            // With odds asked (rumours, Supply): the town as it is NOW (a taken-over town's replacement squads), so a place emptied or changed by
            // the world or a mod is judged by who lives there now (his rule, 2026-11-25: robust to a changing mod list).
            if (least > 0 && ItemCat.ChanceIn(item, town.Residents.Concat(town.BarSquads).Select(l => l.Id)) < least) continue;
            if (Access.Site(i) is { } site) list.Add(site);
        }
        return [.. list.OrderBy(s => Vector2.Distance(s.At, from)).ThenBy(s => s.Index)];
    }

    Dictionary<string, List<int>>? _townSites;

    /// <summary>The sites (map places) made from each TOWN record.</summary>
    Dictionary<string, List<int>> TownSites()
    {
        if (_townSites is not null) return _townSites;
        _townSites = new(StringComparer.Ordinal);
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            string id = _data.Sites[i].Town.Id;
            if (!_townSites.TryGetValue(id, out var l)) _townSites[id] = l = [];
            l.Add(i);
        }
        return _townSites;
    }

    /// <summary>How many places on the map hold <paramref name="item"/> as loot or storage (its Find scarcity; 0: none).</summary>
    public int PlacesHolding(string item) =>
        ItemCat.FoundAtTowns.TryGetValue(item, out var towns) ? towns.Sum(t => TownSites().TryGetValue(t, out var l) ? l.Count : 0) : 0;

    /// <summary>How many places on the map have shops selling <paramref name="item"/>.</summary>
    public int PlacesSelling(string item) =>
        ItemCat.TownsSelling.TryGetValue(item, out var towns) ? towns.Sum(t => TownSites().TryGetValue(t, out var l) ? l.Count : 0) : 0;

    /// <summary>The places on the map now that hold <paramref name="item"/> as loot or storage, nearest to <paramref name="from"/> first.</summary>
    public List<SiteInfo> SitesHolding(string item, Vector2 from)
    {
        if (!ItemCat.FoundAtTowns.TryGetValue(item, out var towns)) return [];
        var list = new List<SiteInfo>();
        foreach (var t in towns)
            if (TownSites().TryGetValue(t, out var sites))
                foreach (int i in sites)
                    if (Access.Site(i) is { } site) list.Add(site);
        return [.. list.OrderBy(s => Vector2.Distance(s.At, from)).ThenBy(s => s.Index)];
    }

    /// <summary>The town owned now by a faction that would deal with you (a delivery's possible ends), with where it is.</summary>
    /// <summary>
    /// A squad template a courier's recipient can be placed from in town <paramref name="site"/> (his design, 2026-11-29): one of the town's own
    /// people as it is now (residents and bar squads of its current TOWN), not a unique squad, not a trader, led by a person (not an animal),
    /// of a faction not hostile to you. Null when the town has none.
    /// </summary>
    public string? RecipientTemplate(int site, Dice dice)
    {
        if (site < 0 || site >= _data.Sites.Count) return null;
        var town = _data.Sites[site].Town;
        var fits = new List<string>();
        foreach (var id in town.Residents.Concat(town.BarSquads).Select(l => l.Id).Distinct().OrderBy(x => x, StringComparer.Ordinal))
        {
            if (_data.Db.Find(id) is not { Type: Meitou.Data.Fcs.FcsRecordType.SquadTemplate } rec) continue;
            Meitou.Data.Gameplay.SquadTemplate t;
            try { t = Meitou.Data.Gameplay.SquadTemplate.From(rec); } catch { continue; }
            if (t.IsUnique || t.IsTrader) continue;
            string? first = t.Leader?.Id ?? t.Squad.FirstOrDefault().Id;
            if (first is null || _data.Db.Find(first) is not { Type: Meitou.Data.Fcs.FcsRecordType.Character }) continue;
            int f = Access.SpawnFaction(id);
            if (f < 0 || f == _data.PlayerFaction || Access.Hostile(f, _data.PlayerFaction)) continue;
            fits.Add(id);
        }
        return fits.Count == 0 ? null : fits[dice.Int(0, fits.Count - 1)];
    }

    /// <summary>The faction (index) that owns town <paramref name="site"/> now, or -1.</summary>
    /// <summary>The owner of site <paramref name="site"/> now (a takeover's version counts: audit H7), as a faction index; -1 none.</summary>
    public int OwnerOf(int site) => site >= 0 && site < _data.Sites.Count && (_data.Sites[site].Replacement?.Faction ?? _data.Sites[site].Town.Faction) is { } f
        ? _data.FactionIndex(f) : -1;

    /// <summary>Whether a running quest is about camp <paramref name="site"/> already (one quest per camp, whichever board offered it - audit M7).</summary>
    public bool CampTaken(int site) => site >= 0 && _s.Quests.Any(q => q.Lair == site && LairQuest.IsCamp(q));

    /// <summary>Whether the owner of site <paramref name="site"/> is hostile to you now.</summary>
    public bool HostileToYou(int site) => OwnerOf(site) is var o && o >= 0 && o != _data.PlayerFaction && Access.Hostile(o, _data.PlayerFaction);

    public IEnumerable<SiteInfo> FriendlyTowns()
    {
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            var town = _data.Sites[i].Town;
            if (town.Type is not (Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)) continue;
            if (town.Faction is not { } owner || _data.FactionIndex(owner) is var f && f < 0 || f == _data.PlayerFaction) continue;
            if (Access.Hostile(f, _data.PlayerFaction)) continue;
            if (Access.Site(i) is { } site) yield return site;
        }
    }

    /// <summary>The town owner's faction id and the TOWN record now of site <paramref name="site"/> (for contraband checks).</summary>
    public (string? TownId, string? Owner) TownFacts(int site) =>
        site >= 0 && site < _data.Sites.Count ? (_data.Sites[site].Town.Id, _data.Sites[site].Town.Faction) : (null, null);

    /// <summary>
    /// A courier's ambush (his rules, 2026-11-24): one group that makes sense to waylay a traveller (people or predators: a group whose
    /// faction is hostile to you, never grazers), no stronger than <paramref name="cap"/> (the run's score two bands down) and not trivially
    /// weak (at least a quarter of it), brought in AHEAD of the courier at <paramref name="at"/> toward <paramref name="toward"/>, out of
    /// sight, by the kill quests' rules: kinds living around there, or (the out-of-region roll) from anywhere. Returns its platoon key, 0 none.
    /// </summary>
    public ulong SpawnAmbush(World world, Quest q, Vector2 at, Vector2 toward, double cap)
    {
        if (!_set.SpawnTargets) return 0;
        var survey = Survey.Of(world, Access, Cat, at, 8000);
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)q.Id * 0x9E3779B97F4A7C15UL + 0x616D6275UL + ((ulong)q.Ambushes << 32)));
        bool stray = dice.Chance(_set.StrayChance);
        bool Hostile(string template) => Access.SpawnFaction(template) is var f && f >= 0 && f != _data.PlayerFaction && Access.Hostile(f, _data.PlayerFaction);
        // Variety (his rule, 2026-11-25): about two in three ambushes are a group (a kind of which 2 or more fit the cap); the rest anything
        // that fits, a single strong beast included.
        bool group = dice.Chance(AmbushGroupChance);
        var choices = new List<(Target T, int Size, List<string> Templates)>();
        foreach (var t in Cat.Culls.Concat(Cat.Hunts))
        {
            if (t.Kind == Catalog.Cull && !GeneralCull(t, -1)) continue;
            var templates = (stray ? Survey.AnyTemplates(Cat, t) : survey.LocalTemplates(Cat, t)).Where(Hostile).ToList();
            if (templates.Count == 0) continue;
            double unit = CountQuest.Unit(t);
            var sizes = new SortedSet<int>();
            foreach (var id in templates)
            {
                var (lo, hi) = Cat.SpawnRange(id, t.Kind == Catalog.Hunt);
                for (int n = Math.Max(1, lo); n <= Math.Min(hi, Catalog.MostCount); n++)
                    if (Catalog.Fight(unit, n) is var f && f <= cap && f >= cap * 0.25) sizes.Add(n);
            }
            var fit = group ? sizes.Where(n => n >= 2).ToList() : [.. sizes];
            if (fit.Count > 0) choices.Add((t, fit[dice.Int(0, fit.Count - 1)], templates));
        }
        choices = EnemiesFirst(q, choices);
        // No kind makes a group here: whatever fits.
        if (choices.Count == 0 && group) return SpawnAmbushAny(world, q, at, toward, cap, survey, dice, stray);
        if (choices.Count == 0) return 0;
        var (target, size, ok) = choices[dice.Int(0, choices.Count - 1)];
        if (SpawnNear(world, q, target, survey, want: size, most: size, ahead: toward, stray: stray, only: ok) is not { } g) return 0;
        RadiantQuestsMod.Detail($"quest #{q.Id}: ambush {q.Ambushes + 1}: {g.Size} {target.Name.Trim()}{(stray ? " (from afar)" : "")} ahead of {at.X:0},{at.Y:0} (cap {cap:0})");
        return g.Key;
    }

    /// <summary>
    /// A recover quest's camp found empty (cleared before, his list 2026-11-25): once one of yours comes within <see cref="GuardLook"/> and
    /// nobody of the camp's own stands there, a guard group of the camp's owners is brought into the camp, sized to the quest's rank. Once
    /// per quest (Quest.Spawned); cleared with the quest. A wild nest with no owners gets none (its beasts come back on their own).
    /// </summary>
    public void GuardCamp(World world, Quest q)
    {
        if (q.Spawned || q.ItemHeld || !_set.SpawnTargets || Access.Site(q.DestSite) is not { } camp
            || !Cat.Lairs.TryGetValue(camp.TownId, out var lair)) return;
        var (people, yours) = Access.CampPeople(world, q.DestSite, camp.At);
        if (!yours.Any(d => d <= GuardLook)) return;   // not near: the camp may not be loaded, so who is there can't be told
        var (area, _, _) = LairQuest.Sizes(camp);
        if (people.Any(p => p.Standing && p.FromCamp <= area * 2)) return;
        q.Spawned = true;
        _dirty = true;
        if (lair.Owner is null || Cat.FindTarget(Catalog.Cull, lair.Owner) is not { } owners) return;
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)q.Id * 0x9E3779B97F4A7C15UL + 0x67756172UL));
        var templates = Survey.AnyTemplates(Cat, owners).Where(id => Access.SpawnFaction(id) is var f && f >= 0 && f != _data.PlayerFaction).ToList();
        var sizes = CountQuest.BroughtSizes(owners, CountQuest.Unit(owners), Math.Clamp(q.Rank, 0, Ranks.Top), templates, 2, Catalog.MostCount);
        if (templates.Count == 0 || sizes.Count == 0) return;
        string template = templates[dice.Int(0, templates.Count - 1)];
        int size = sizes[dice.Int(0, sizes.Count - 1)];
        var (got, _) = Access.Spawn(world, Access.SpawnFaction(template), template, q.DestSite, camp.At, q.Tag, size);
        if (got <= 0) return;
        RadiantQuestsMod.Detail($"quest #{q.Id}: camp {camp.Name.Trim()} empty, {got} {owners.Name.Trim()} brought in to guard it");
        RadiantQuestsMod.Toast($"Someone has moved back into {camp.Name.Trim()}: the {q.TargetName} is guarded.");
    }

    /// <summary>
    /// A faction's intelligence run (his rule, 2026-11-30): its ENEMIES lie in wait. The ambush kinds narrowed to the giver's enemies (who are
    /// hostile to you too); none of them around: any hostile kind, as for guild couriers (failsafe).
    /// </summary>
    List<(Target T, int Size, List<string> Templates)> EnemiesFirst(Quest q, List<(Target T, int Size, List<string> Templates)> choices)
    {
        if (q.General || _data.FactionIndex(q.GiverFaction) is var giver && giver < 0) return choices;
        var enemies = choices.Select(c => (c.T, c.Size, Templates: c.Templates.Where(id => Access.SpawnFaction(id) is var f && f >= 0 && Access.Hostile(giver, f)).ToList()))
            .Where(c => c.Templates.Count > 0).ToList();
        return enemies.Count > 0 ? enemies : choices;
    }

    /// <summary>How near one of yours must be for an empty recover camp to get its guards (the camp is loaded then).</summary>
    const float GuardLook = 6000;

    /// <summary>How often an ambush is a group rather than whatever fits (a lone strong beast included).</summary>
    const double AmbushGroupChance = 0.65;

    /// <summary>The ambush when no kind around makes a group under the cap: any size that fits.</summary>
    ulong SpawnAmbushAny(World world, Quest q, Vector2 at, Vector2 toward, double cap, Survey survey, Dice dice, bool stray)
    {
        bool Hostile(string template) => Access.SpawnFaction(template) is var f && f >= 0 && f != _data.PlayerFaction && Access.Hostile(f, _data.PlayerFaction);
        var choices = new List<(Target T, int Size, List<string> Templates)>();
        foreach (var t in Cat.Culls.Concat(Cat.Hunts))
        {
            if (t.Kind == Catalog.Cull && !GeneralCull(t, -1)) continue;
            var templates = (stray ? Survey.AnyTemplates(Cat, t) : survey.LocalTemplates(Cat, t)).Where(Hostile).ToList();
            if (templates.Count == 0) continue;
            double unit = CountQuest.Unit(t);
            var sizes = new List<int>();
            foreach (var id in templates)
            {
                var (lo, hi) = Cat.SpawnRange(id, t.Kind == Catalog.Hunt);
                for (int n = Math.Max(1, lo); n <= Math.Min(hi, Catalog.MostCount); n++)
                    if (Catalog.Fight(unit, n) is var f && f <= cap && f >= cap * 0.25 && !sizes.Contains(n)) sizes.Add(n);
            }
            if (sizes.Count > 0) choices.Add((t, sizes[dice.Int(0, sizes.Count - 1)], templates));
        }
        choices = EnemiesFirst(q, choices);
        if (choices.Count == 0) return 0;
        var (target, size, ok) = choices[dice.Int(0, choices.Count - 1)];
        if (SpawnNear(world, q, target, survey, want: size, most: size, ahead: toward, stray: stray, only: ok) is not { } g) return 0;
        RadiantQuestsMod.Detail($"quest #{q.Id}: ambush {q.Ambushes + 1}: {g.Size} {target.Name.Trim()} ahead of {at.X:0},{at.Y:0} (cap {cap:0}, no group fits)");
        return g.Key;
    }

    /// <summary>Whether <paramref name="at"/> is inside a town or village (a courier there has escaped an ambush).</summary>
    public bool InTown(Vector2 at)
    {
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            if (_data.Sites[i].Town.Type is not (Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)) continue;
            if (Access.Site(i) is { } site && Vector2.Distance(site.At, at) <= Math.Max(800, site.Radius + 300)) return true;
        }
        return false;
    }

    /// <summary>
    /// A Supply quest for an animal part (his idea, 2026-11-29): the animals that give it, enough of them for what is still needed (a body gives
    /// the catalog's count): real groups near the town first (tagged for the quest, nearest first, as kill quests do), else a group brought in.
    /// Then the quest has their rumours and markers as a hunt. Nothing found and nothing brought in: the quest stays an ordinary supply job.
    /// </summary>
    public void StartHunt(World world, Quest q, Vector2 at)
    {
        if (!ItemCat.Items.TryGetValue(q.TargetId, out var item) || item.DroppedBy is not { Length: > 0 } races) return;
        var per = ItemCat.DropCount.GetValueOrDefault(q.TargetId);
        var all = ItemCat.AllDrop.GetValueOrDefault(q.TargetId);
        var options = races.Where(r => all is null || all.Contains(r)).OrderBy(r => r, StringComparer.Ordinal)
            .Select(r => (Race: r, T: Cat.FindTarget(Catalog.Hunt, r), Per: Math.Max(1, per?.GetValueOrDefault(r) ?? 1)))
            .Where(o => o.T is not null).ToList();
        if (options.Count == 0) return;
        int still = Math.Max(1, q.Need - q.Have);
        int units = 0;
        string name = "";
        var survey = Survey.Of(world, Access, Cat, at, _set.TargetRange);
        // (His rule, 2026-11-30: a real hunt: the real animals wherever they are, the nearest first, far from town or not.)
        // (Never someone's animals: a guild faction's herd or pack beasts, or yours.)
        bool Wild(GroupInfo g) => g.FactionId is not { } fid || _data.FactionIndex(fid) is var fi && fi != _data.PlayerFaction && Array.BinarySearch(_guildFactions, fi) < 0;
        foreach (var g in Access.Groups(world).Where(g => g.Tag.Length == 0 && g.Standing > 0 && !g.ModSpawned && !g.Pinned && Wild(g))
                     .OrderBy(g => Vector2.Distance(g.At, at)).ThenBy(g => g.Id))
        {
            if (units >= still) break;
            var keys = Survey.KeysOf(Cat, g).ToHashSet(StringComparer.Ordinal);
            var o = options.FirstOrDefault(o => keys.Contains(Survey.Key(Catalog.Hunt, o.Race)));
            if (o.T is null || !Access.TagGroup(world, g.Key, q.Tag)) continue;
            units += g.Standing * o.Per;
            if (name.Length == 0) name = o.T.Name;
        }
        // Brought in where they live (his rule, 2026-11-30): in their own region, near its nearest place to the town, however far; more groups
        // until there are enough (a group comes at its own size; his test: 5 teeth asked, 2 beak things came).
        for (int spawns = 0; units < still && _set.SpawnTargets && spawns < 4; spawns++)
        {
            var o = options[0];
            int want = Math.Clamp((int)Math.Ceiling((still - units) / (double)o.Per), 1, 8);
            if ((SpawnNear(world, q, o.T!, survey, want: want) ?? SpawnHome(world, q, o.T!, at, want)) is not { } g) break;
            units += g.Size * o.Per;
            if (name.Length == 0) name = o.T!.Name;
        }
        if (units == 0) return;
        q.Hunted = true;
        q.HuntName = name.Trim();
        q.LastRefill = world.GameHours;
        _dirty = true;
        RadiantQuestsMod.Detail($"quest #{q.Id}: {q.TargetName} from {q.HuntName}: enough for {units} marked");
    }

    /// <summary>
    /// The fight to get <paramref name="units"/> of an animal part: the easiest of the animals that all give it, as many as it takes (a body gives
    /// the catalog's count), scored as a hunt of them is. Null when no huntable animal gives it.
    /// </summary>
    /// <summary>How many animals it takes at least to get <paramref name="units"/> of a part (int.MaxValue: none give it).</summary>
    public int PartAnimals(string item, int units)
    {
        if (ItemCat.AllDrop.GetValueOrDefault(item) is not { Count: > 0 } races) return int.MaxValue;
        var per = ItemCat.DropCount.GetValueOrDefault(item);
        return races.Where(r => Cat.FindTarget(Catalog.Hunt, r) is not null)
            .Select(r => (int)Math.Ceiling(units / (double)Math.Max(1, per?.GetValueOrDefault(r) ?? 1))).DefaultIfEmpty(int.MaxValue).Min();
    }

    public double? PartFight(string item, int units)
    {
        if (ItemCat.AllDrop.GetValueOrDefault(item) is not { Count: > 0 } races) return null;
        var per = ItemCat.DropCount.GetValueOrDefault(item);
        double? best = null;
        foreach (var r in races)
            if (Cat.FindTarget(Catalog.Hunt, r) is { } t)
            {
                int n = (int)Math.Ceiling(units / (double)Math.Max(1, per?.GetValueOrDefault(r) ?? 1));
                double f = Catalog.Fight(CountQuest.Unit(t), n);
                if (best is null || f < best) best = f;
            }
        return best;
    }

    /// <summary>
    /// <paramref name="t"/> brought in in its own region (a template that holds it, in one of that template's regions): around the place in
    /// those regions nearest to <paramref name="at"/> (a town, a ruin, a camp), however far. Null when none can be placed.
    /// </summary>
    (int Size, ulong Key)? SpawnHome(World world, Quest q, Target t, Vector2 at, int want)
    {
        foreach (var template in Survey.AnyTemplates(Cat, t).OrderBy(x => x, StringComparer.Ordinal))
        {
            if (Cat.TemplateRegions.GetValueOrDefault(template) is not { Count: > 0 } regions) continue;
            SiteInfo? home = null;
            float best = float.MaxValue;
            for (int i = 0; i < _data.Sites.Count; i++)
                if (Access.Site(i) is { } s && Vector2.Distance(s.At, at) is var d && d < best && Access.Region(s.At) is { } r && regions.Contains(r))
                    (home, best) = (s, d);
            if (home is null) continue;
            var there = Survey.Of(world, Access, Cat, home.At, _set.TargetRange);
            if (SpawnNear(world, q, t, there, want: want, only: [template]) is { } g)
            {
                RadiantQuestsMod.Detail($"quest #{q.Id}: {t.Name} brought in at home, near {home.Name.Trim()}");
                return g;
            }
        }
        return null;
    }

    /// <summary>A brought-in group of the quest's by platoon key, or null when it is gone.</summary>
    public GroupInfo? GroupByKey(World world, Quest q, ulong key) =>
        key == 0 ? null : Access.Groups(world).FirstOrDefault(g => g.Key == key && g.Tag == q.Tag);
}
