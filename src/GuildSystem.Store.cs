// Radiant Quests for Meitou. GPLv3 or later.
// The rep store (his design, 2026-11-29). Every faction's clerks keep a store paid in guild rep (the balance; lifetime rep and the rank
// never drop). Stock: one slot per item type (melee weapon, crossbow, body armour, head, legs/feet/hands, backpack, medical, goods), each
// the faction's OWN items (what its traders sell and its people wear) or, by the out-of-faction roll, anyone's. Each slot rolls at your
// guild rank with a small chance of a rank higher (better with your rank with that faction), so high-end gear doesn't come early. Prices
// from the item's worth. It rerolls every few days; one item can be reserved for a deposit through the next reroll. Guild crates (one per
// rank up to yours): a random item of that rank, with a chance of up to three ranks higher (20% one, 10% two, 1% three). Services: guild maps (a region's unknown
// places, a ruin, a treasure ruin), the clerk's rumours for rep, a day more on a quest. No pity system. Everything from the game data.
using System.Numerics;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed record StoreItemView(int Slot, string Type, string Name, int Grade, int Qty, int Rank, long Price, bool Sold, bool Reserved,
    long Deposit, bool Afar, string Record = "");

public sealed record StoreOfferView(string Key, string Label, long Price, bool Enabled, string Note = "");

public sealed record StoreView(string Faction, string FactionName, double HoursToReroll, IReadOnlyList<StoreItemView> Items,
    IReadOnlyList<StoreOfferView> Crates, IReadOnlyList<StoreOfferView> Maps, int ReservesLeft);

public sealed partial class GuildSystem
{
    /// <summary>The store's slot types, in the order shown (his pick: one slot per item type).</summary>
    static readonly (string Key, string Label)[] s_storeTypes =
    [
        ("melee", "Melee weapon"), ("crossbow", "Crossbow"), ("body", "Body armour"), ("head", "Headgear"), ("limbs", "Legs, feet, hands"),
        ("pack", "Backpack"), ("medical", "Medical"), ("goods", "Goods"),
    ];

    /// <summary>Which store slot type an item fills, or null for none.</summary>
    string? StoreType(ItemFacts f)
    {
        if (f.Rarity == ItemRarity.Unobtainable && f.ShopTowns == 0 && f.WornBy.Length == 0) return null;
        switch (f.Kind)
        {
            case ItemKind.Weapon: return f.Group?.StartsWith("group:weapon:", StringComparison.Ordinal) == true ? "melee" : null;
            case ItemKind.Crossbow: return "crossbow";
            case ItemKind.Backpack: return "pack";
            case ItemKind.Goods or ItemKind.Food or ItemKind.Drug: return f.Value > 0 ? "goods" : null;
            // Medicine: true first-aid kits only (item function 1 for ITEM records), as the rank reward (a modded dagger was marked a kit).
            case ItemKind.Medical:
                return f.Type != Meitou.Data.Fcs.FcsRecordType.Item || _data.Db.Find(f.Id)?.GetInt("item function") == 1 ? "medical" : null;
            case ItemKind.Armour:
                string slot = f.Group is { } g && g.LastIndexOf(':') is var i and >= 0 ? g[(i + 1)..] : "";
                return slot switch { "body armour" or "shirt" => "body", "hat" => "head", "leg armour" or "boots" or "gloves" => "limbs", _ => null };
            default: return null;
        }
    }

    readonly Dictionary<string, int> _templateFaction = new(StringComparer.Ordinal);
    readonly Dictionary<int, HashSet<string>> _factionItems = [];
    HashSet<string>? _anyItems;

    int TemplateFaction(string template)
    {
        if (!_templateFaction.TryGetValue(template, out int f)) _templateFaction[template] = f = Access.SpawnFaction(template);
        return f;
    }

    /// <summary>
    /// A faction's own items (his rule, 2026-11-29): what the traders of its squads sell and what its people wear, from the game data (any
    /// mod's factions alike). <paramref name="faction"/> -1: everyone's (the out-of-faction roll).
    /// </summary>
    HashSet<string> FactionItems(int faction)
    {
        if (faction < 0 && _anyItems is not null) return _anyItems;
        if (faction >= 0 && _factionItems.TryGetValue(faction, out var have)) return have;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (template, odds) in ItemCat.TemplateChance)
            if (faction < 0 || TemplateFaction(template) == faction)
                foreach (var (item, c) in odds)
                    if (c >= 0.02f) set.Add(item);
        foreach (var f in ItemCat.Items.Values)
            if (f.WornBy.Length > 0 && (faction < 0 || f.WornBy.Any(t => TemplateFaction(t) == faction))) set.Add(f.Id);
        set.RemoveWhere(id => !ItemCat.Items.TryGetValue(id, out var f) || StoreType(f) is null);
        if (faction < 0) _anyItems = set;
        else _factionItems[faction] = set;
        return set;
    }

    /// <summary>An item's worth band at a rank: the rank's (pre-raise) quest pay over 1.5 (as gear quests pay for gear of a worth).</summary>
    static (double Lo, double Hi) WorthBand(int rank) => (Ranks.StoreCats(rank).Min / 1.5, Ranks.StoreCats(rank).Max / 1.5);

    /// <summary>
    /// One store item of type <paramref name="type"/> at <paramref name="rank"/> from <paramref name="pool"/>: gear at the grade that puts its
    /// worth in the rank's band; goods and medicine as a stack worth the band. Null when nothing fits.
    /// </summary>
    StoreItem? RollStoreItem(string type, int rank, HashSet<string> pool, Dice dice)
    {
        var (lo, hi) = WorthBand(rank);
        double mid = Math.Sqrt(lo * hi);
        var fits = new List<(ItemFacts F, int Grade, int Qty, double Worth)>();
        foreach (var id in pool.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (!ItemCat.Items.TryGetValue(id, out var f) || StoreType(f) != type) continue;
            if (type is "goods" or "medical")
            {
                double unit = Math.Max(1, f.Price);
                int qty = (int)Math.Clamp(Math.Round(mid / unit), 1, f.Stack > 1 ? 60 : 8);
                if (qty * f.Weight > 100) qty = Math.Max(1, (int)(100 / Math.Max(0.01, f.Weight)));
                double worth = unit * qty;
                if (worth >= lo && worth <= hi) fits.Add((f, 0, qty, worth));
            }
            else
            {
                int vlo = Math.Max(1, f.ValueLo > 0 ? f.ValueLo : f.Value), vhi = Math.Max(vlo, f.ValueHi > 0 ? f.ValueHi : f.Value);
                if (vhi < lo || vlo > hi) continue;
                int grade = vhi == vlo ? 0 : (int)Math.Clamp(Math.Round((mid - vlo) / (vhi - vlo) * 100), 0, 100);
                // Armour comes only in the game's six grades (Prototype to Masterwork, his report 2026-11-29: "grade 4" was a Prototype):
                // the grade whose worth is in the band and nearest its middle.
                if (f.Kind == ItemKind.Armour)
                {
                    var best = Meitou.Simulation.Combat.ArmourTooltip.GradeQualities
                        .Select(q => (Q: q, W: vlo + (vhi - vlo) * q / 100.0)).Where(x => x.W >= lo && x.W <= hi)
                        .OrderBy(x => Math.Abs(x.W - mid)).Select(x => (int?)x.Q).FirstOrDefault();
                    if (best is not { } bq) continue;
                    grade = bq;
                }
                double worth = vlo + (vhi - vlo) * grade / 100.0;
                if (worth >= lo && worth <= hi) fits.Add((f, grade, 1, worth));
            }
        }
        if (fits.Count == 0) return null;
        var (item, g, n, w) = fits[dice.Int(0, fits.Count - 1)];
        // Its worth is kept; the price is made from it and your rank when shown or bought (PriceOf).
        double scarce = item.ShopTowns == 0 ? 0.5 : item.ShopTowns <= 2 ? 0.3 : item.ShopTowns <= 5 ? 0.15 : 0;
        return new StoreItem { Type = type, Record = item.Id, Name = item.Name, Grade = g, Qty = n, Rank = rank, Worth = w * (1 + scarce * 0.5) };
    }

    /// <summary>Cats of worth per rep (rumours for rep: their cats price over this).</summary>
    const double RepRate = 10;

    // ---- Prices (his rules, 2026-11-29: generally expensive): an item or a crate of a rank about 3 quests' rep of that rank; a ruins map about
    // 4 quests of your rank, a treasure map about 7. Below your rank prices don't fall with the rank: never under a share of your own rank's
    // (80% a rank further down), so a high rank gains nothing buying low-rank goods.

    /// <summary>One quest's guild rep at <paramref name="rank"/> (the board's pay, before its spread).</summary>
    double QuestRep(int rank) => Ranks.Rep(Math.Clamp(rank, 0, Ranks.Top)) * Math.Max(0.01, _set.RepMult);

    /// <summary>What <paramref name="quests"/> quests of <paramref name="rank"/> pay, held up to your own rank's below it.</summary>
    long QuestsWorth(double quests, int rank)
    {
        double own = quests * QuestRep(rank);
        if (rank < Rank) own = Math.Max(own, quests * QuestRep(Rank) * Math.Pow(0.8, Rank - rank - 1));
        return Math.Max(5, (long)Math.Round(own / 5) * 5);
    }

    /// <summary>An item's price now: three quests of its rank, a little more or less by its worth within the rank (its real cost).</summary>
    long PriceOf(StoreItem i)
    {
        var (lo, hi) = WorthBand(i.Rank);
        double by = i.Worth > 0 ? Math.Clamp(Math.Sqrt(i.Worth / Math.Sqrt(lo * hi)), 0.85, 1.2) : 1;
        return Math.Max(5, (long)Math.Round(QuestsWorth(3, i.Rank) * by / 5) * 5);
    }

    long CratePrice(int rank) => QuestsWorth(3, rank);

    long RuinMapPrice => QuestsWorth(4, Rank);

    long TreasureMapPrice => QuestsWorth(7, Rank);

    /// <summary>A region's map: a quest of your rank for every two unknown places, at least one quest and at most five.</summary>
    long RegionMapPrice(int places) => QuestsWorth(Math.Clamp(places / 2.0, 1, 5), Rank);

    /// <summary>
    /// The rank a store slot rolls at (his rules, 2026-11-30): two ranks higher 1%, one higher 5% (your rank with the faction adds a little to
    /// both); else a rank from E up to yours, leaning to yours (weights 1, 2, ... from E: at B, B 40%, C 30%, D 20%, E 10%), priced by its rank.
    /// </summary>
    int StoreRank(Dice dice, int factionRank)
    {
        double r = dice.Double();
        // (His odds, 2026-11-30, lowered for the bigger store: two ranks up 1%, one up 5%.)
        double two = 0.01 + 0.002 * factionRank, one = two + 0.05 + 0.005 * factionRank;
        if (r < two) return Math.Min(Ranks.Top, Rank + 2);
        if (r < one) return Math.Min(Ranks.Top, Rank + 1);
        int pick = dice.Weighted([.. Enumerable.Range(0, Rank + 1).Select(k => (double)(k + 1))]);
        return Math.Clamp(pick, 0, Rank);
    }

    /// <summary>The store of a town (his rule, 2026-11-30: random per town, the town's faction's goods): its key.</summary>
    static string StoreKey(ClerkInfo clerk) => $"{clerk.Faction}@{clerk.Site}";

    /// <summary>The store's period: a new stock every few game days (setting).</summary>
    long StorePeriod(World world) => (long)Math.Floor(world.GameHours / (24.0 * Math.Max(1, RadiantQuestsMod.Settings.StoreDays)));

    /// <summary>The store of <paramref name="clerk"/>'s faction, its stock rolled for this period (a reserved item carried over once).</summary>
    Store StoreFor(World world, ClerkInfo clerk)
    {
        using var timed = Perf.Time("store");
        long period = StorePeriod(world);
        if (!_s.Stores.TryGetValue(StoreKey(clerk), out var store)) _s.Stores[StoreKey(clerk)] = store = new Store { Period = long.MinValue };
        if (store.Period == period) return store;
        int faction = _data.FactionIndex(clerk.Faction);
        int factionRank = RankWith(clerk.Faction);
        var dice = new Dice(world.Seed ^ Rng.Mix(Rng.StableHash(StoreKey(clerk)) * 0x9E3779B97F4A7C15UL + (ulong)period + 0x73746F7265UL));
        var kept = store.Items.Where(i => i.Reserved && period <= i.ReservedUntil && !i.Sold).ToList();
        store.Items.Clear();
        store.Period = period;
        var own = FactionItems(faction);
        // His layout (2026-11-30): 8 slots at E and 2 more every rank (20 at SS), each any item type, each its own rank roll.
        int slots = 8 + 2 * Rank;
        for (int n = 0; n < slots; n++)
        {
            // The out-of-faction roll (his rule: as the kill quests' strays): anyone's items now and then.
            bool afar = dice.Chance(Math.Clamp(RadiantQuestsMod.Settings.StoreStrayChance, 0, 1)) || own.Count == 0;
            var pool = afar ? FactionItems(-1) : own;
            int rank = StoreRank(dice, factionRank);
            var types = s_storeTypes.Select(t => t.Key).OrderBy(_ => dice.Next()).ToList();
            StoreItem? item = null;
            // Any type at the rolled rank; none of any type there: the next lower rank (never higher).
            for (int r = rank; r >= 0 && item is null; r--)
                foreach (var type in types)
                    if ((item = RollStoreItem(type, r, pool, dice)) is not null) break;
            if (item is null) continue;
            item.Afar = afar;
            store.Items.Add(item);
        }
        foreach (var k in kept) store.Items.Add(k);
        for (int i = 0; i < store.Items.Count; i++) store.Items[i].Slot = i;
        _dirty = true;
        return store;
    }

    /// <summary>How many items you may hold reserved at once: one, two from rank S (the design's "second reserve slot at S").</summary>
    int ReservesAllowed => Rank >= 5 ? 2 : 1;

    /// <summary>Reservations still held now: one in a store never visited again runs out with its period and no longer counts (audit M16:
    /// it blocked every new reservation for good).</summary>
    int ActiveReservations(World world)
    {
        long period = StorePeriod(world);
        return _s.Stores.Values.Sum(s => s.Items.Count(i => i.Reserved && !i.Sold && i.ReservedUntil >= period));
    }

    /// <summary>Gives a store item (all of its quantity) to <paramref name="who"/>; false when nothing could be handed over.</summary>
    bool GiveAll(World world, CharacterId who, StoreItem item)
    {
        if (who == CharacterId.None) return false;
        int given = 0;
        for (int n = 0; n < Math.Max(1, item.Qty); n++)
            if (Access.Give(world, who, item.Record, 1, level: item.Type is "goods" or "medical" ? -1 : item.Grade)) given++;
        if (given > 0 && given < Math.Max(1, item.Qty)) RadiantQuestsMod.Log($"store: only {given} of {item.Qty} {item.Name} could be handed over");
        return given > 0;
    }

    void BuyStoreItem(World world, BuyStore b)
    {
        if (ClerkInReach(world, b.Clerk) is not { } clerk) return;
        var store = StoreFor(world, clerk);
        if (store.Items.FirstOrDefault(i => i.Slot == b.Slot) is not { Sold: false } item) return;
        long due = Math.Max(0, PriceOf(item) - (item.Reserved ? item.Deposit : 0));
        if (!SpendRep(due))
        {
            RadiantQuestsMod.Toast($"Not enough guild rep: {item.Name} costs {due}, you have {_s.Balance}.");
            return;
        }
        var who = Access.NearestYours(world, new Vector2(clerk.Position.X, clerk.Position.Z), ReachOf(clerk));
        if (!GiveAll(world, who, item))
        {
            _s.Balance += due;   // nothing handed over: the rep goes back (audit H1)
            RadiantQuestsMod.Toast($"Nobody of yours could take the {item.Name}: your {due} rep is given back.");
            return;
        }
        item.Sold = true;
        item.Reserved = false;
        _dirty = true;
        RadiantQuestsMod.Toast($"Bought {(item.Qty > 1 ? $"{item.Qty} x " : "")}{item.Name}{GradeText(item)} for {due} guild rep.");
    }

    void ReserveStoreItem(World world, ReserveStore r)
    {
        if (ClerkInReach(world, r.Clerk) is not { } clerk) return;
        var store = StoreFor(world, clerk);
        if (store.Items.FirstOrDefault(i => i.Slot == r.Slot) is not { Sold: false, Reserved: false } item) return;
        if (ActiveReservations(world) >= ReservesAllowed)
        {
            RadiantQuestsMod.Toast(ReservesAllowed > 1 ? "You already hold two reservations." : "You already hold a reservation (two from rank S).");
            return;
        }
        long deposit = Math.Max(1, (long)Math.Ceiling(PriceOf(item) * 0.1));
        if (!SpendRep(deposit))
        {
            RadiantQuestsMod.Toast($"Not enough guild rep for the deposit ({deposit}).");
            return;
        }
        item.Reserved = true;
        item.Deposit = deposit;
        item.ReservedUntil = store.Period + 1;
        _dirty = true;
        RadiantQuestsMod.Toast($"{item.Name} is held for you through the next new stock ({deposit} rep deposit, counted toward the price).");
    }

    /// <summary>A guild crate's price at a rank: about 70% of an average item of that rank.</summary>

    void OpenCrate(World world, BuyCrate c)
    {
        if (ClerkInReach(world, c.Clerk) is not { } clerk || c.Rank < 0 || c.Rank > Rank) return;
        var store = StoreFor(world, clerk);
        long price = CratePrice(c.Rank);
        if (!SpendRep(price))
        {
            RadiantQuestsMod.Toast($"Not enough guild rep: a rank {Ranks.Name(c.Rank)} crate costs {price}.");
            return;
        }
        // The roll (his odds, 2026-11-29): one rank higher 15%, two 4%, three 1%; any type; the faction's items or, by the stray roll, anyone's.
        var dice = new Dice(world.Seed ^ Rng.Mix(Rng.StableHash(StoreKey(clerk)) * 0xC2B2AE3D27D4EB4FUL + (ulong)store.Crates++ + 0x6372617465UL));
        double r = dice.Double();
        // His odds (2026-11-30): three ranks higher 1%, two 10%, one 20%.
        int rank = Math.Min(Ranks.Top, c.Rank + (r < 0.01 ? 3 : r < 0.11 ? 2 : r < 0.31 ? 1 : 0));
        bool afar = dice.Chance(Math.Clamp(RadiantQuestsMod.Settings.StoreStrayChance, 0, 1));
        var pool = afar ? FactionItems(-1) : FactionItems(_data.FactionIndex(clerk.Faction));
        StoreItem? item = null;
        var types = s_storeTypes.Select(t => t.Key).OrderBy(_ => dice.Next()).ToList();
        // The rolled rank is kept whenever any type has an item of it; only then a rank lower (before, the first type tried dropped to a
        // lower rank at once, so many lucky rolls were lost: measured +1 12%, +2 2.5% against 15% and 4%).
        for (int k = rank; k >= 0 && item is null; k--)
            foreach (var type in types)
                if ((item = RollStoreItem(type, k, pool, dice)) is not null) break;
        var who = Access.NearestYours(world, new Vector2(clerk.Position.X, clerk.Position.Z), ReachOf(clerk));
        if (item is null)
        {
            _s.Balance += price;
            RadiantQuestsMod.Toast("The crate was empty: your rep is given back.");
            return;
        }
        if (!GiveAll(world, who, item))
        {
            _s.Balance += price;   // nothing handed over: the rep goes back (audit H1)
            RadiantQuestsMod.Toast("Nobody of yours could take the crate's find: your rep is given back.");
            return;
        }
        _dirty = true;
        string luck = item.Rank > c.Rank ? $" A rank {Ranks.Name(item.Rank)} find!" : "";
        Notices.Post($"Guild crate ({Ranks.Name(c.Rank)}): {(item.Qty > 1 ? $"{item.Qty} x " : "")}{item.Name}{GradeText(item)}.{luck}");
    }

    static string GradeText(StoreItem i) => GradeName(i.Record, i.Grade) is { Length: > 0 } g ? $" ({g})" : "";

    /// <summary>The game's grade name of an armour piece at <paramref name="level"/> ("High"), else "" (weapons show theirs in the tooltip).</summary>
    public static string GradeName(string record, int level) =>
        level >= 0 && ItemCat.Items.TryGetValue(record, out var f) && f.Kind == ItemKind.Armour
            ? Meitou.Simulation.Combat.ArmourTooltip.GradeNames[Meitou.Simulation.Combat.ArmourTooltip.GradeOf(level)] + " grade" : "";

    // ---- Guild maps (his idea, 2026-11-29): a region's unknown places, one ruin, one ruin known to hold rare finds.

    bool Known(World world, int site) => site < world.Player.Towns.Length && (world.Player.Towns[site] & Meitou.Simulation.Player.TownKnowledge.Discovered) != 0;

    static bool Ruin(Meitou.Data.Gameplay.TownType t) => t == Meitou.Data.Gameplay.TownType.PointOfInterest;

    static bool Place(Meitou.Data.Gameplay.TownType t) =>
        t is Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village or Meitou.Data.Gameplay.TownType.PointOfInterest;

    /// <summary>The unknown places of the region <paramref name="region"/> (towns, villages, ruins).</summary>
    List<int> UnknownInRegion(World world, string region)
    {
        var list = new List<int>();
        for (int i = 0; i < _data.Sites.Count; i++)
            if (Place(_data.Sites[i].Town.Type) && !Known(world, i) && Access.Site(i) is { } s && Access.Region(s.At) == region) list.Add(i);
        return list;
    }

    /// <summary>The nearest unknown ruin to <paramref name="from"/> (within 60,000), one holding rare finds when <paramref name="treasure"/>.</summary>
    int UnknownRuin(World world, Vector2 from, bool treasure)
    {
        int best = -1;
        float bestD = 60000;
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            var town = _data.Sites[i].Town;
            if (!Ruin(town.Type) || Known(world, i) || Access.Site(i) is not { } s) continue;
            if (treasure && !RareFindsAt(town.Id)) continue;
            float d = Vector2.Distance(s.At, from);
            if (d < bestD) (best, bestD) = (i, d);
        }
        return best;
    }

    HashSet<string>? _treasureTowns;

    /// <summary>Whether a TOWN record's loot holds a rare item (the catalog's loot places): a "treasure" ruin, a lab or the like.</summary>
    bool RareFindsAt(string townId)
    {
        if (_treasureTowns is null)
        {
            _treasureTowns = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (item, towns) in ItemCat.FoundAtTowns)
                if (ItemCat.Items.TryGetValue(item, out var f) && f.Rarity == ItemRarity.Rare)
                    _treasureTowns.UnionWith(towns);
        }
        return _treasureTowns.Contains(townId);
    }


    void BuyMap(World world, BuyStoreMap m)
    {
        if (ClerkInReach(world, m.Clerk) is not { } clerk) return;
        var at = new Vector2(clerk.Position.X, clerk.Position.Z);
        var sites = new List<int>();
        long price;
        string what;
        if (m.Key == "region" && Access.Region(at) is { } region)
        {
            sites = UnknownInRegion(world, region);
            price = RegionMapPrice(sites.Count);
            what = $"a map of {_data.Db.Find(region)?.Name?.Trim() ?? "the region"}";
        }
        else if (m.Key is "ruin" or "treasure" && UnknownRuin(world, at, m.Key == "treasure") is var ruin && ruin >= 0)
        {
            sites.Add(ruin);
            price = m.Key == "ruin" ? RuinMapPrice : TreasureMapPrice;
            what = $"a map to {Access.Site(ruin)?.Name.Trim()}";
        }
        else return;
        if (sites.Count == 0) return;
        if (!SpendRep(price))
        {
            RadiantQuestsMod.Toast($"Not enough guild rep: {what} costs {price}.");
            return;
        }
        _named.AddRange(sites);
        RevealNamed(world);
        Notices.Post($"Bought {what} for {price} guild rep: {sites.Count} place{(sites.Count > 1 ? "s" : "")} added to your map.");
    }

    // ---- Services: the clerk's rumours for rep; a day more on a quest.

    void BuyRumourWithRep(World world, BuyRumourRep b)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == b.QuestId) is not { } q || !HasRumours(q) || q.Done) return;
        if (q.RumourLevel >= MostRumour && !IsFight(q))
        {
            RadiantQuestsMod.Toast("The clerk has told you all they know.");
            return;
        }
        if (ClerkInReach(world, b.Clerk) is not { } clerk) return;
        long cost = RumourRepCost(q);
        if (!SpendRep(cost))
        {
            RadiantQuestsMod.Toast($"The clerk wants {cost} guild rep for what else they have heard.");
            return;
        }
        q.RumourLevel = Math.Min(MostRumour, q.RumourLevel + 1);
        Heard(q, RumourOf(world, q, q.RumourLevel, new Vector2(clerk.Position.X, clerk.Position.Z)), Day(world));
        RevealNamed(world);
        _dirty = true;
        RadiantQuestsMod.Toast($"-{cost} rep. {q.Rumour}");
    }

    /// <summary>A rumour's price in rep: its price in cats at the store's rate.</summary>
    long RumourRepCost(Quest q) => Math.Max(1, (long)Math.Ceiling(RumourCost(q) / RepRate));

    /// <summary>A day more on a quest (once per quest): a quarter of its rep, at least 10.</summary>
    static long ExtendCost(Quest q) => Math.Max(10, (long)Math.Round(q.RepNow * 0.25));

    void ExtendQuest(World world, ExtendQuestCmd e)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == e.QuestId) is not { } q || q.Done || q.Extended) return;
        if (q.Deadline >= double.MaxValue / 2)
        {
            RadiantQuestsMod.Toast("That quest has no time limit.");
            return;
        }
        if (ClerkInReach(world, e.Clerk) is null) return;
        long cost = ExtendCost(q);
        if (!SpendRep(cost))
        {
            RadiantQuestsMod.Toast($"A day more costs {cost} guild rep.");
            return;
        }
        q.Deadline += 24;
        q.Extended = true;
        _dirty = true;
        RadiantQuestsMod.Toast($"-{cost} rep. One day more for: {q.Describe()}.");
    }

    /// <summary>The store as the window shows it (the clerk's faction's), or null.</summary>
    StoreView? StoreViewOf(World world, ClerkInfo? clerk)
    {
        if (clerk is null || !_s.Stores.TryGetValue(StoreKey(clerk), out var store) || store.Period != StorePeriod(world)) return null;
        var at = new Vector2(clerk.Position.X, clerk.Position.Z);
        double days = Math.Max(1, RadiantQuestsMod.Settings.StoreDays);
        double hours = (store.Period + 1) * 24 * days - world.GameHours;
        var items = store.Items.Select(i => new StoreItemView(i.Slot, s_storeTypes.FirstOrDefault(t => t.Key == i.Type).Label ?? i.Type, i.Name,
            i.Type is "goods" or "medical" ? -1 : i.Grade, i.Qty, i.Rank, PriceOf(i), i.Sold, i.Reserved, i.Deposit, i.Afar, i.Record)).ToList();
        var crates = Enumerable.Range(0, Rank + 1).Select(r => new StoreOfferView(r.ToString(), $"Guild crate, rank {Ranks.Name(r)}", CratePrice(r),
            CratePrice(r) <= _s.Balance)).ToList();
        var maps = new List<StoreOfferView>();
        if (Access.Region(at) is { } region && UnknownInRegion(world, region) is { Count: > 0 } unknown)
            maps.Add(new StoreOfferView("region", $"Map of {_data.Db.Find(region)?.Name?.Trim() ?? "this region"} ({unknown.Count} unknown place{(unknown.Count > 1 ? "s" : "")})",
                RegionMapPrice(unknown.Count), RegionMapPrice(unknown.Count) <= _s.Balance));
        if (UnknownRuin(world, at, false) >= 0) maps.Add(new StoreOfferView("ruin", "Ruins map (the nearest ruin you don't know)", RuinMapPrice, RuinMapPrice <= _s.Balance));
        if (UnknownRuin(world, at, true) >= 0)
            maps.Add(new StoreOfferView("treasure", "Treasure map (a ruin said to hold rare finds)", TreasureMapPrice, TreasureMapPrice <= _s.Balance));
        int held = ActiveReservations(world);
        return new StoreView(clerk.Faction, clerk.FactionName, hours, items, crates, maps, Math.Max(0, ReservesAllowed - held));
    }
}
