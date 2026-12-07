// Radiant Quests data file maker: the guild halls' styles. GPLv3 or later.
// His design (2026-12-02): halls that look like their region (built from what its towns are built from), a size tier (the busiest regions'
// halls are bigger), not too many repeats, and outposts in at least four looks. Every building is a base-game one, and every crew lives in a
// building that offers its interior layout (interiors.level; a crew whose layout a building lacks is never housed there).
//   - Traders (the first hall): L-House hall, Old Storm House store, small shacks; walled compound or open camp.
//   - Storm (Holy Nation, United Cities): Storm House hall and store, Longhouse barracks.
//   - Swamp (swamp towns): Swamp Dome hall, Swamp Store store, Swamp House barracks.
//   - Shek: Snailhouse hall, Y-House store, Bughouse barracks.
//   - Dome (Second Empire): Outpost s-I hall, Outpost s-III store, Outpost s-II barracks.
// The cages are a small shack everywhere (the only house with a "Cages" layout). Each style has its outpost look.
// Which style a place gets: the towns round it vote by their faction; which style a faction builds in is read here from the base game's
// towns (the houses standing within 1500 of each town) and shipped in halls.json.
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using RadiantQuests.Halls;

static class HallStyles
{
    const string SmallShack = "4092-TwoStorey.mod", LHouse = "4014-TwoStorey.mod", OldStormHouse = "3793-TwoStorey.mod",
        StormHouse = "3384-TwoStorey.mod", Longhouse = "4028-TwoStorey.mod", SwampDome = "5224-TwoStorey.mod", SwampStore = "5237-D-TwoStorey.mod",
        SwampHouse = "5212-TwoStorey.mod", SwampShack = "5183-TwoStorey.mod", Snailhouse = "4030-TwoStorey.mod", YHouse = "3809-TwoStorey.mod",
        Bughouse = "3795-TwoStorey.mod", DomeI = "48729-rebirth.mod", DomeIII = "727-gamedata.base", DomeII = "48727-rebirth.mod";

    /// <summary>A house and the interior layout its crew uses there.</summary>
    record House(string Building, string Layout);

    /// <summary>A style: its hall, store and barracks; its outpost's clerk and guards houses; the houses its towns are known by.</summary>
    record Style(string Name, House Hall, House Store, House Guards, House OutpostClerk, House OutpostGuards, string[] Signature);

    static readonly Style[] s_styles =
    [
        new("Traders", new(LHouse, "Bar"), new(OldStormHouse, "Mechanical Shop"), new(SmallShack, "Residential Small"),
            new(SmallShack, "Residential Small"), new(SmallShack, "Residential Small"), [LHouse, OldStormHouse]),
        new("Storm", new(StormHouse, "Bar"), new(StormHouse, "Mechanical Shop"), new(Longhouse, "Barracks"),
            new(StormHouse, "Residential Small"), new(SmallShack, "Residential Small"), [StormHouse, Longhouse]),
        new("Swamp", new(SwampDome, "Bar"), new(SwampStore, "Shop"), new(SwampHouse, "Residential"),
            new(SwampShack, "Residential"), new(SwampStore, "Residential Small"), [SwampDome, SwampStore, SwampHouse, SwampShack]),
        new("Shek", new(Snailhouse, "Bar"), new(YHouse, "General Shop"), new(Bughouse, "Barracks"),
            new(YHouse, "Residential"), new(Bughouse, "Barracks"), [Snailhouse, YHouse, Bughouse]),
        new("Dome", new(DomeI, "Bar"), new(DomeIII, "General Shop"), new(DomeII, "Barracks"),
            new(DomeII, "Shelter"), new(SmallShack, "Residential Small"), [DomeI, DomeII, DomeIII, "1111-gamedata.base", "52180-Newwworld.mod"]),
    ];

    /// <summary>A style's records' ids (style 0 keeps the first hall's own for what it had).</summary>
    static string Id(int s, StyleRole role) => (s, role) switch
    {
        (0, StyleRole.Town) => HallRules.HallTownId,
        (0, StyleRole.Clerk) => "3-RadiantQuests.mod",
        (0, StyleRole.Store) => "4-RadiantQuests.mod",
        (0, StyleRole.Guards) => "7-RadiantQuests.mod",
        (0, StyleRole.OutpostTown) => HallRules.OutpostTownId,
        (0, StyleRole.OutpostClerk) => HallRules.OutpostClerkId,
        (0, StyleRole.OutpostGuards) => HallRules.OutpostGuardsId,
        (_, StyleRole.Cages) => "6-RadiantQuests.mod",   // one cage keeper crew for all: the cages are a small shack everywhere
        _ => HallRules.StyleRecord(s, role),
    };

    /// <summary>
    /// The styles' records, made from the first hall's (<paramref name="first"/>: its records by id): for each style its crews (housed in its
    /// own houses), its hall town, its big hall town (two barracks crews) and its outpost; style 0 adds only its big town.
    /// </summary>
    public static List<FcsRecord> Records(Dictionary<string, FcsRecord> first)
    {
        var records = new List<FcsRecord>();
        FcsRecord Like(string fromId, string id, string name)
        {
            var src = first[fromId];
            var r = new FcsRecord { RecordType = src.RecordType, Name = name, StringId = id };
            foreach (var (k, v) in src.Bools) r.Bools[k] = v;
            foreach (var (k, v) in src.Floats) r.Floats[k] = v;
            foreach (var (k, v) in src.Ints) r.Ints[k] = v;
            foreach (var (k, v) in src.Vector3S) r.Vector3S[k] = v;
            foreach (var (k, v) in src.Vector4S) r.Vector4S[k] = v;
            foreach (var (k, v) in src.Strings) r.Strings[k] = v;
            foreach (var (k, v) in src.Filenames) r.Filenames[k] = v;
            foreach (var list in src.References.Keys) r.References[list] = [.. src.References[list]];
            records.Add(r);
            return r;
        }
        static void Home(FcsRecord crew, House h)
        {
            crew.Strings["layout interior"] = h.Layout;
            crew.Strings["layout exterior"] = "";
            crew.References["building"] = [new FcsReference(h.Building, 0, 0, 0)];
        }
        for (int s = 0; s < s_styles.Length; s++)
        {
            var st = s_styles[s];
            if (s > 0)
            {
                Home(Like("3-RadiantQuests.mod", Id(s, StyleRole.Clerk), $"Guild Hall Secretary ({st.Name})"), st.Hall);
                Home(Like("4-RadiantQuests.mod", Id(s, StyleRole.Store), $"Guild Quartermaster ({st.Name})"), st.Store);
                Home(Like("7-RadiantQuests.mod", Id(s, StyleRole.Guards), $"Guild Guards ({st.Name})"), st.Guards);
                var town = Like(HallRules.HallTownId, Id(s, StyleRole.Town), "Adventurers' Guild Hall");
                town.References["residents"] = Residents(s, 1);
                var clerk = Like(HallRules.OutpostClerkId, Id(s, StyleRole.OutpostClerk), $"Guild Outpost Clerk ({st.Name})");
                Home(clerk, st.OutpostClerk);
                Home(Like(HallRules.OutpostGuardsId, Id(s, StyleRole.OutpostGuards), $"Guild Outpost Guards ({st.Name})"), st.OutpostGuards);
                var outpost = Like(HallRules.OutpostTownId, Id(s, StyleRole.OutpostTown), "Adventurers' Guild Outpost");
                outpost.References["residents"] = [new FcsReference(Id(s, StyleRole.OutpostClerk), 1, 1, 0), new FcsReference(Id(s, StyleRole.OutpostGuards), 1, 2, 0)];
            }
            var big = Like(HallRules.HallTownId, Id(s, StyleRole.BigTown), "Adventurers' Guild Hall");
            big.References["residents"] = Residents(s, 2);
        }
        return records;
    }

    /// <summary>A hall town's crews: secretary, quartermaster, cage keeper and <paramref name="barracks"/> guards crews.</summary>
    static List<FcsReference> Residents(int s, int barracks) =>
        [new(Id(s, StyleRole.Clerk), 1, 1, 0), new(Id(s, StyleRole.Store), 1, 2, 0), new(Id(s, StyleRole.Cages), 1, 3, 0),
         new(Id(s, StyleRole.Guards), barracks, 4, 0)];

    /// <summary>
    /// The styles' setups (open camps: the hall in the middle, the others round it, each nudged to its flattest patch; a big one with a second
    /// barracks), the outposts' setups, the styles, and which style each faction builds in; put into the committed plan (no spot search: the
    /// game fits them at the plan's spots, every turn).
    /// </summary>
    public static void UpdatePlan(GameInstall install, GameDatabase db, string dir)
    {
        string path = Path.Combine(dir, HallPlan.FileName);
        if (HallPlan.Load(path) is not { } plan) { Console.WriteLine($"{path} missing: run with --halls"); return; }
        var (styleLayouts, styles) = Build(install, db);
        var layouts = plan.Layouts.Where(l => l.Name is "Walled compound" or "Open camp").Concat(styleLayouts).ToList();
        UpdatePlanWith(install, db, path, plan, layouts, styles);
    }

    /// <summary>The styles' normal hall setups (the spot search tries them beside the first hall's, so spots that suit them are found too).</summary>
    public static List<HallLayout> SearchLayouts(GameInstall install, GameDatabase db) =>
        [.. Build(install, db).Layouts.Where(l => l.Name.EndsWith(" hall", StringComparison.Ordinal) && !l.Name.EndsWith(" big hall", StringComparison.Ordinal))];

    /// <summary>The styles' setups (normal and big halls, outposts) and the styles.</summary>
    static (List<HallLayout> Layouts, List<HallStyle> Styles) Build(GameInstall install, GameDatabase db)
    {
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var feet = new Dictionary<string, List<Vector2>>();
        List<Vector2> Foot(string b) => feet.TryGetValue(b, out var f) ? f : feet[b] = HallSites.FootprintOf(db, kenshiRoot, b);
        float Radius(string b) => Foot(b).Count == 0 ? 150 : Foot(b).Max(p => p.Length());
        // How deep the base game sets each building into the ground: the median height of its own placements when that is clearly below
        // the ground (the domes' bases), else 0 (houses stand on the ground and are raised to meet it as before).
        var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(install);
        var heights = level.Buildings().GroupBy(b => b.BuildingId).ToDictionary(g => g.Key, g => g.Select(b => b.Position.Y).Order().ToList());
        float Sink(string b) => heights.TryGetValue(b, out var ys) && ys.Count >= 5 && ys[ys.Count / 2] < -50 ? -ys[ys.Count / 2] : 0;

        var layouts = new List<HallLayout>();
        var styles = new List<HallStyle>();
        for (int s = 0; s < s_styles.Length; s++)
        {
            var st = s_styles[s];
            HallPiece At(House h, string name, float angle, float from)
            {
                float d = from + Radius(h.Building) + 80;
                var off = angle < 0 ? Vector2.Zero : new Vector2(MathF.Cos(angle * MathF.PI / 180), MathF.Sin(angle * MathF.PI / 180)) * d;
                return new(h.Building, off, Quaternion.Identity, name, HallPieceKind.House, Foot(h.Building), Nudge: 120, Sink: Sink(h.Building));
            }
            float hallR = Radius(st.Hall.Building);
            var cages = new House(SmallShack, "Cages");
            var camp = new List<HallPiece> { At(st.Hall, "Adventurers' Guild", -1, 0), At(st.Store, "Guild Quartermaster", 0, hallR),
                At(cages, "Guild Cages", 120, hallR), At(st.Guards, "Guild Barracks", 240, hallR) };
            var bigCamp = new List<HallPiece> { At(st.Hall, "Adventurers' Guild", -1, 0), At(st.Store, "Guild Quartermaster", 0, hallR),
                At(cages, "Guild Cages", 90, hallR), At(st.Guards, "Guild Barracks", 180, hallR), At(st.Guards, "Guild Barracks", 270, hallR) };
            float clerkR = Radius(st.OutpostClerk.Building);
            var post = new List<HallPiece> { At(st.OutpostClerk, "Guild Outpost", -1, 0), At(st.OutpostGuards, "Guild Outpost Barracks", 30, clerkR) };
            string postName = s == 0 ? HallRules.OutpostLayout : $"{st.Name} outpost";
            var names = new List<string>();
            if (s == 0) names.AddRange(["Walled compound", "Open camp"]);
            else
            {
                layouts.Add(new($"{st.Name} hall", false, camp));
                names.Add($"{st.Name} hall");
            }
            layouts.Add(new($"{st.Name} big hall", false, bigCamp));
            layouts.Add(new(postName, false, post));
            styles.Add(new HallStyle(st.Name, Id(s, StyleRole.Town), Id(s, StyleRole.BigTown), [.. names, $"{st.Name} big hall"], Id(s, StyleRole.OutpostTown), postName));
        }
        return (layouts, styles);
    }

    static void UpdatePlanWith(GameInstall install, GameDatabase db, string path, HallPlan plan, List<HallLayout> layouts, List<HallStyle> styles)
    {

        // Which style each faction builds in: the signature houses within 1500 of its towns, the most counted (at least 3), base game only.
        var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(install);
        var towns = level.Towns().Select(t => (At: new Vector2(t.Position.X, t.Position.Z), Faction: db.Find(t.TownId)?.GetReferences("faction").FirstOrDefault().TargetStringId))
            .Where(t => t.Faction is { Length: > 0 }).ToList();
        var votes = new Dictionary<string, int[]>();
        foreach (var b in level.Buildings())
        {
            int s = Array.FindIndex(s_styles, st => st.Signature.Contains(b.BuildingId));
            if (s < 0 || towns.Count == 0) continue;
            var at = new Vector2(b.Position.X, b.Position.Z);
            var near = towns.MinBy(t => Vector2.DistanceSquared(t.At, at));
            if (Vector2.Distance(near.At, at) > 1500) continue;
            (votes.TryGetValue(near.Faction!, out var v) ? v : votes[near.Faction!] = new int[s_styles.Length])[s]++;
        }
        var factionStyles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (f, v) in votes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            int best = Array.IndexOf(v, v.Max());
            if (v[best] >= 3) factionStyles[f] = s_styles[best].Name;
        }
        Console.WriteLine("faction styles: " + string.Join(", ", factionStyles.Select(kv => $"{db.Find(kv.Key)?.Name ?? kv.Key} {kv.Value}")));

        // Which style each region's towns are mostly built in: the signature houses within 1500 of a town, by the town's region (at least 6).
        var map = Meitou.Data.Gameplay.BiomeMap.Create(db, Meitou.Data.World.WeatherAreas.Load(install));
        var allTowns = level.Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).ToList();
        var regionVotes = new Dictionary<string, int[]>();
        foreach (var b in level.Buildings())
        {
            int s = Array.FindIndex(s_styles, st => st.Signature.Contains(b.BuildingId));
            if (s < 0 || allTowns.Count == 0) continue;
            var at = new Vector2(b.Position.X, b.Position.Z);
            if (allTowns.Min(t => Vector2.Distance(t, at)) > 1500) continue;
            var (cx, cz) = Meitou.Data.World.WeatherAreas.CellOf(at.X, at.Y);
            int g = map.GroupOf(cx, cz);
            if (g < 0) continue;
            string id = map.Groups[g].Id;
            (regionVotes.TryGetValue(id, out var v) ? v : regionVotes[id] = new int[s_styles.Length])[s]++;
        }
        var regionStyles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (r, v) in regionVotes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            int best = Array.IndexOf(v, v.Max());
            if (v[best] >= 6) regionStyles[r] = s_styles[best].Name;
        }
        Console.WriteLine("region styles: " + string.Join(", ", regionStyles.Select(kv => $"{plan.Regions.FirstOrDefault(x => x.Id == kv.Key)?.Name ?? kv.Key} {kv.Value}")));

        var updated = plan with { Layouts = layouts, Styles = styles, FactionStyles = factionStyles, RegionStyles = regionStyles };
        updated.Save(path);
        Console.WriteLine($"{path}: {layouts.Count} setups, {styles.Count} styles");
    }
}
