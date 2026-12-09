// Radiant Quests data file maker: the guild halls' looks. GPLv3 or later.
// His decision #8 (2026-12-09), replacing the regional styles: 5 hall looks (3 halls each) and 3 outpost looks (5 each), spread so a look
// is never next to itself (src\Halls\HallPlacer.StylesFor); walled where the ground allows, the same houses unwalled otherwise. Base-game
// (vanilla) buildings only. The looks are HallDesigns' drafts: style s has hall draft s and outpost draft s % 3.
//   0 Traders: the first hall (GuildHall.cs: the Waystation compound and its open camp, unchanged) + outpost A (Trail post)
//   1 Keep: Wall IV octagon + outpost B (Swamp post)      2 Stockade: makeshift pentagon + outpost C (Dome post)
//   3 Swamp: swamp fence ring (outpost A's look)          4 Dome: L-shaped Wall III fort (outpost B's look)
// Every crew lives in a building that offers its interior layout (interiors.level; HallDesigns.Want.Interior). The cages are a small shack
// everywhere (the only house with a "Cages" layout), one cage keeper crew for all; outposts have a clerk, a quartermaster, the cage keeper
// and guards in a watchtower.
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using RadiantQuests.Halls;

static class HallStyles
{
    static readonly string[] s_names = ["Traders", "Keep", "Stockade", "Swamp", "Dome"];

    static HallDesigns.Plan HallOf(int s) => HallDesigns.Halls[s];
    static HallDesigns.Plan OutpostOf(int s) => HallDesigns.Outposts[s % HallDesigns.Outposts.Length];
    static bool OwnsOutpost(int s) => s < HallDesigns.Outposts.Length;
    static string OutpostLayoutOf(int s) => s % HallDesigns.Outposts.Length == 0 ? HallRules.OutpostLayout : $"{s_names[s % HallDesigns.Outposts.Length]} post";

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
    /// The styles' records, made from the first hall's (<paramref name="first"/>: its records by id, changed in place for style 0's outpost):
    /// for each style its crews (housed in its own houses), its hall town, its big hall town (two barracks crews), and its outpost's.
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
        static void Home(FcsRecord crew, HallDesigns.Want h, string buildingName)
        {
            crew.Strings["layout interior"] = h.Interior;
            crew.Strings["layout exterior"] = "";
            crew.Strings["building name"] = buildingName;
            crew.References["building"] = [new FcsReference(h.Building, 0, 0, 0)];
        }
        static HallDesigns.Want Role(HallDesigns.Plan p, string role) => p.Houses.First(h => h.Role == role);

        for (int s = 0; s < s_names.Length; s++)
        {
            string name = s_names[s];
            if (s > 0)
            {
                var hall = HallOf(s);
                Home(Like("3-RadiantQuests.mod", Id(s, StyleRole.Clerk), $"Guild Hall Secretary ({name})"), Role(hall, "Guild hall"), "Adventurers' Guild");
                Home(Like("4-RadiantQuests.mod", Id(s, StyleRole.Store), $"Guild Quartermaster ({name})"), Role(hall, "Quartermaster"), "Guild Quartermaster");
                Home(Like("7-RadiantQuests.mod", Id(s, StyleRole.Guards), $"Guild Guards ({name})"), Role(hall, "Barracks"), "Guild Barracks");
                var town = Like(HallRules.HallTownId, Id(s, StyleRole.Town), "Adventurers' Guild Hall");
                town.References["residents"] = Residents(s, 1);
            }
            var big = Like(HallRules.HallTownId, Id(s, StyleRole.BigTown), "Adventurers' Guild Hall");
            big.References["residents"] = Residents(s, 2);

            if (!OwnsOutpost(s)) continue;
            // The outpost (his decision #8): clerk, quartermaster, cage keeper, guards in its watchtower.
            var post = OutpostOf(s);
            var clerk = s == 0 ? first[HallRules.OutpostClerkId] : Like(HallRules.OutpostClerkId, Id(s, StyleRole.OutpostClerk), $"Guild Outpost Clerk ({name})");
            Home(clerk, Role(post, "Clerk"), "Guild Outpost");
            Home(Like("4-RadiantQuests.mod", Id(s, StyleRole.OutpostStore), $"Guild Outpost Quartermaster ({name})"), Role(post, "Quartermaster"), "Guild Quartermaster");
            var guards = s == 0 ? first[HallRules.OutpostGuardsId] : Like(HallRules.OutpostGuardsId, Id(s, StyleRole.OutpostGuards), $"Guild Outpost Guards ({name})");
            Home(guards, Role(post, "Watchtower"), "Guild Outpost Barracks");
            var outpost = s == 0 ? first[HallRules.OutpostTownId] : Like(HallRules.OutpostTownId, Id(s, StyleRole.OutpostTown), "Adventurers' Guild Outpost");
            outpost.References["residents"] = [new FcsReference(Id(s, StyleRole.OutpostClerk), 1, 1, 0), new FcsReference(Id(s, StyleRole.OutpostStore), 1, 2, 0),
                new FcsReference(Id(s, StyleRole.Cages), 1, 3, 0), new FcsReference(Id(s, StyleRole.OutpostGuards), 1, 4, 0)];
        }
        return records;
    }

    /// <summary>A hall town's crews: secretary, quartermaster, cage keeper and <paramref name="barracks"/> guards crews.</summary>
    static List<FcsReference> Residents(int s, int barracks) =>
        [new(Id(s, StyleRole.Clerk), 1, 1, 0), new(Id(s, StyleRole.Store), 1, 2, 0), new(Id(s, StyleRole.Cages), 1, 3, 0),
         new(Id(s, StyleRole.Guards), barracks, 4, 0)];

    /// <summary>The styles' setups and the styles, put into the committed plan (no spot search: the game fits them at the plan's spots, every turn).</summary>
    public static void UpdatePlan(GameInstall install, GameDatabase db, string dir)
    {
        string path = Path.Combine(dir, HallPlan.FileName);
        if (HallPlan.Load(path) is not { } plan) { Console.WriteLine($"{path} missing: run with --halls"); return; }
        var (styleLayouts, styles) = Build(install, db);
        // (The first hall's compound gets its yard dressing here, from Hall 1's draft: its offsets are the compound's own. Old dressing is
        // taken off first, so a rerun doesn't add it twice. The open camp keeps its four houses: its houses stand elsewhere.)
        var hall1 = Hall1Props(install, db);
        var layouts = plan.Layouts.Where(l => l.Name is "Walled compound" or "Open camp")
            .Select(l => l.Name == "Walled compound" ? l with { Pieces = [.. l.Pieces.Where(p => p.Name != YardName), .. hall1] } : l)
            .Concat(styleLayouts).ToList();
        // (No regional looks any more: the faction and region tables are left empty.)
        var updated = plan with { Layouts = layouts, Styles = styles, FactionStyles = null, RegionStyles = null };
        updated.Save(path);
        Console.WriteLine($"{path}: {layouts.Count} setups, {styles.Count} styles");
    }

    const string YardName = "Guild Yard";

    static List<HallPiece> Hall1Props(GameInstall install, GameDatabase db)
    {
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var f = HallDesigns.FitAll(install, db).First(x => x.Plan.Name == HallDesigns.Halls[0].Name);
        return [.. (f.Houses ?? []).Where(h => h.W.Role == "Prop").Select(h => new HallPiece(h.W.Building, h.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, h.A),
            YardName, HallPieceKind.House, HallSites.FootprintOf(db, kenshiRoot, h.W.Building), Nudge: 30, Designed: true))];
    }

    /// <summary>The new looks' walled halls (the spot search tries them beside the first hall's, so spots that suit them are found too).</summary>
    public static List<HallLayout> SearchLayouts(GameInstall install, GameDatabase db) =>
        [.. Build(install, db).Layouts.Where(l => l.Walled)];

    /// <summary>The styles' setups (walled and unwalled halls, outposts) and the styles.</summary>
    static (List<HallLayout> Layouts, List<HallStyle> Styles) Build(GameInstall install, GameDatabase db)
    {
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var feet = new Dictionary<string, List<Vector2>>();
        List<Vector2> Foot(string b) => feet.TryGetValue(b, out var f) ? f : feet[b] = HallSites.FootprintOf(db, kenshiRoot, b);
        // How deep the base game sets each building into the ground: the median height of its own placements when that is clearly below
        // the ground (the domes' bases), else 0 (houses stand on the ground and are raised to meet it as before).
        var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(install);
        var heights = level.Buildings().GroupBy(b => b.BuildingId).ToDictionary(g => g.Key, g => g.Select(b => b.Position.Y).Order().ToList());
        float Sink(string b) => heights.TryGetValue(b, out var ys) && ys.Count >= 5 && ys[ys.Count / 2] < -50 ? -ys[ys.Count / 2] : 0;
        var fitted = HallDesigns.FitAll(install, db).ToDictionary(f => f.Plan.Name);

        static string PieceName(string role, bool outpost) => (role, outpost) switch
        {
            ("Guild hall", _) => "Adventurers' Guild",
            ("Clerk", _) => "Guild Outpost",
            ("Quartermaster", _) => "Guild Quartermaster",
            ("Cages", _) => "Guild Cages",
            ("Barracks", _) => "Guild Barracks",
            ("Watchtower", true) => "Guild Outpost Barracks",
            ("Prop", _) => YardName,
            _ => "Guild Watchtower",
        };
        List<HallPiece> Houses(HallDesigns.Fitted f, bool outpost, bool walled) =>
            [.. f.Houses!.Select(h => new HallPiece(h.W.Building, h.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, h.A), PieceName(h.W.Role, outpost),
                HallPieceKind.House, Foot(h.W.Building), Nudge: walled ? 30 : 120, Designed: walled, Sink: Sink(h.W.Building)))];
        List<HallPiece> Walls(HallDesigns.Fitted f) =>
            [.. f.Ring.Where(r => r.Target.Length > 0).Select(r => new HallPiece(r.Target, r.At, r.Turn, r.Name, HallPieceKind.Wall, Foot(r.Target),
                Gate: r.Kind == "gate"))];

        var layouts = new List<HallLayout>();
        var styles = new List<HallStyle>();
        for (int s = 0; s < s_names.Length; s++)
        {
            string name = s_names[s];
            var names = new List<string>();
            if (s == 0) names.AddRange(["Walled compound", "Open camp"]);
            else
            {
                var f = fitted[HallOf(s).Name];
                if (f.Houses is null) throw new InvalidOperationException($"{f.Plan.Name} does not fit");
                layouts.Add(new($"{name} fort", true, [.. Walls(f), .. Houses(f, false, true)]));
                layouts.Add(new($"{name} camp", false, Houses(f, false, false)));
                names.AddRange([$"{name} fort", $"{name} camp"]);
            }
            if (OwnsOutpost(s))
            {
                var f = fitted[OutpostOf(s).Name];
                if (f.Houses is null) throw new InvalidOperationException($"{f.Plan.Name} does not fit");
                layouts.Add(new(OutpostLayoutOf(s), false, Houses(f, true, false)));
            }
            int o = s % HallDesigns.Outposts.Length;
            styles.Add(new HallStyle(name, Id(s, StyleRole.Town), Id(s, StyleRole.BigTown), names, Id(o, StyleRole.OutpostTown), OutpostLayoutOf(s)));
        }
        return (layouts, styles);
    }
}
