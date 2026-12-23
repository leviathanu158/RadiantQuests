// Radiant Quests data file maker. GPLv3 or later.
// Usage: MakeData <Kenshi folder> <out .mod path>
// Writes the mod's Kenshi data file with its own records, made from base-game ones so they look and behave like the game's:
//   - "Guild Parcel" (RadiantQuests.Items.ParcelRecord): a sealed parcel courier quests hand out. Its look (model, icon, size) is the base
//     game's Damaged Book; no trade value (shops pay nothing for it), one per cell. It holds nothing: with the mod removed, a parcel left in a
//     save is just an unknown item the game drops.
using Meitou.Data.Fcs;

if (args.Length < 2) { Console.WriteLine("usage: MakeData <Kenshi folder> <out .mod path>"); return 1; }
string rebirth = Path.Combine(args[0], "data", "rebirth.mod");
var baseFile = FcsReader.ReadFile(rebirth);
const string lookOf = "43927-rebirth.mod";   // Damaged Book
var source = baseFile.Records.FirstOrDefault(r => r.StringId == lookOf);
if (source is null) { Console.WriteLine($"{lookOf} not found in {rebirth}"); return 1; }

var parcel = new FcsRecord
{
    Type = source.Type,
    Id = 1,
    Name = "Guild Parcel",
    StringId = "1-RadiantQuests.mod",
    Flags = source.Flags,
};
foreach (var (k, v) in source.Bools) parcel.Bools[k] = v;
foreach (var (k, v) in source.Floats) parcel.Floats[k] = v;
foreach (var (k, v) in source.Ints) parcel.Ints[k] = v;
foreach (var (k, v) in source.Vector3S) parcel.Vector3S[k] = v;
foreach (var (k, v) in source.Vector4S) parcel.Vector4S[k] = v;
foreach (var (k, v) in source.Strings) parcel.Strings[k] = v;
foreach (var (k, v) in source.Filenames) parcel.Filenames[k] = v;
// Its own facts: no worth to anyone but the guild, one per cell, a little heavier than a book.
parcel.Ints["value"] = 0;
parcel.Ints["stackable"] = 1;
parcel.Ints["item function"] = 0;
parcel.Bools["trade item"] = false;
parcel.Floats["weight kg"] = 2;
parcel.Strings["description"] = "A sealed parcel of the Adventurers' Guild, to be handed to the guild clerk named on the quest. "
    + "Worthless to anyone else, and the guild knows who carries it.";

var file = new FcsFile
{
    FileType = FcsFileType.V16,
    Version = 1,
    Author = "RadiantQuests",
    Description = "Radiant Quests for Meitou (code mod): repeatable guild quests, rep and ranks. Holds the Guild Parcel item and the Adventurers' Guild hall.",
    NextId = Math.Max(RadiantQuests.Talk.TalkIds.LastId, RadiantQuests.Halls.HallRules.LastRecordId) + 1,
};
file.Records.Add(parcel);
// "--scan-buildings": every base-game building's floors (a basement shows as a floor below 0), for choosing hall templates. Prints, writes nothing.
if (args.Contains("--scan-buildings"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var bdb = Meitou.Data.GameDatabase.Load(args.Contains("--full") ? Meitou.Data.LoadOrder.FromInstall(inst) : Meitou.Data.LoadOrder.BaseGame(inst));
    var coll = new Meitou.Data.World.InteriorCollisions(inst);
    int n = 0;
    foreach (var b in bdb.OfType(FcsRecordType.Building).OrderBy(r => r.Name, StringComparer.Ordinal))
    {
        try
        {
            var f = Meitou.Data.World.FloorSurfaces.For(bdb, b, b.StringId, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity,
                System.Numerics.Matrix4x4.Identity, coll);
            float reach = Meitou.Data.World.FloorSurfaces.Reach(bdb, b, coll);
            n++;
            if (f.BottomFloor < 0 || args.Contains("--all"))
                Console.WriteLine($"{(f.BottomFloor < 0 ? "BASEMENT" : "        ")} floors {f.BottomFloor}..{f.TopFloor} reach {reach:0} | {b.Name} ({b.StringId}) by {b.DefinedBy}");
        }
        catch (Exception e) { Console.WriteLine($"  ? {b.Name}: {e.GetType().Name}"); }
    }
    Console.WriteLine($"{n} buildings read");
    return 0;
}
// "--town-styles": which houses each faction's towns are built from (base level data), for the halls' regional styles. Prints only.
if (args.Contains("--town-styles"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var towns = level.Towns().Select(t => (At: new System.Numerics.Vector2(t.Position.X, t.Position.Z), Rec: sdb.Find(t.TownId))).Where(t => t.Rec is not null).ToList();
    var tally = new Dictionary<string, Dictionary<string, int>>();
    foreach (var b in level.Buildings())
    {
        if (sdb.Find(b.BuildingId) is not { } rec) continue;
        var at = new System.Numerics.Vector2(b.Position.X, b.Position.Z);
        var near = towns.OrderBy(t => System.Numerics.Vector2.Distance(t.At, at)).First();
        if (System.Numerics.Vector2.Distance(near.At, at) > 1500) continue;
        string f = near.Rec!.GetReferences("faction").FirstOrDefault().TargetStringId is { } fid && sdb.Find(fid) is { } fr ? fr.Name : "?";
        var d = tally.TryGetValue(f, out var x) ? x : tally[f] = [];
        d[rec.Name] = d.GetValueOrDefault(rec.Name) + 1;
    }
    foreach (var (f, d) in tally.OrderByDescending(kv => kv.Value.Values.Sum()).Take(16))
        Console.WriteLine($"{f}: " + string.Join(", ", d.Where(kv => !System.Text.RegularExpressions.Regex.IsMatch(kv.Key, "Wall|Gate|Door|Turret|Barrel|Box|Chest|Torch|Bed|Stool|Shelf|Counter|Sitting|Lamp|Light|Rack|Crate|Carpet|Fan|Stand|Dummy|Pole|Cage|Basket|Junk|Pile|Fire|Stove|Pit|Display|Cabinet|Tank|Ramp|Stairs|Support|Beam|Chimney|Partition|Awning|Shade|Banner|banner|Safe|Trophy|Throne|Net|Rod|Oven|Sink|Locker"))
            .OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} x{kv.Value}")));
    return 0;
}
// "--frames": the base game's small walled places (wall pieces round a town centre), for the hall redesign's wall rings. Prints only.
if (args.Contains("--frames"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var all = level.Buildings().ToList();
    bool Wall(Meitou.Data.GameRecord r) => r.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase) || r.Name.Contains("Gate", StringComparison.OrdinalIgnoreCase)
        || r.Bools.GetValueOrDefault("links together");
    foreach (var t in level.Towns())
    {
        if (sdb.Find(t.TownId) is not { } town) continue;
        var c = new System.Numerics.Vector2(t.Position.X, t.Position.Z);
        var near = all.Where(b => System.Numerics.Vector2.Distance(new(b.Position.X, b.Position.Z), c) < 1100)
            .Select(b => (B: b, R: sdb.Find(b.BuildingId))).Where(x => x.R is not null).ToList();
        var walls = near.Where(x => Wall(x.R!)).ToList();
        if (walls.Count < 6) continue;
        float x0 = walls.Min(w => w.B.Position.X), x1 = walls.Max(w => w.B.Position.X), z0 = walls.Min(w => w.B.Position.Z), z1 = walls.Max(w => w.B.Position.Z);
        float span = MathF.Max(x1 - x0, z1 - z0);
        if (span > 1600) continue;
        var houses = near.Where(x => !Wall(x.R!) && x.R!.Name.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(x.R.Name,
            "Door|Turret|Barrel|Box|Chest|Torch|Bed|Stool|Shelf|Counter|Lamp|Light|Rack|Crate|Carpet|Fan|Stand|Dummy|Pole|Basket|Junk|Pile|Fire|Stove|Pit|Display|Cabinet|Tank|Ramp|Stairs|Support|Beam|Chimney|Partition|Awning|Shade|Banner|banner|Safe|Trophy|Throne|Net|Rod|Oven|Sink|Locker|Connector|Rock|Tree|Plant|Crop|Grass|Bush"))
            .GroupBy(x => x.R!.Name).Select(g => $"{g.Key} x{g.Count()}");
        Console.WriteLine($"{town.Name} ({t.TownId}) at {c.X:0},{c.Y:0}: {walls.Count} wall pieces, {x1 - x0:0} x {z1 - z0:0}; wall kinds: "
            + string.Join(", ", walls.GroupBy(w => w.R!.Name).Select(g => $"{g.Key} ({g.First().B.BuildingId}) x{g.Count()}")) + " | houses: " + string.Join(", ", houses));
    }
    return 0;
}
// "--meshes id,id": every mesh a building and its parts name, with bounds (to check the footprints). Prints only.
if (args.Contains("--meshes"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    string root = Path.GetDirectoryName(inst.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    foreach (var id in args[Array.IndexOf(args, "--meshes") + 1].Split(','))
    {
        var b = sdb.Find(id)!;
        var recs = new List<Meitou.Data.GameRecord> { b };
        foreach (var list in b.ReferenceLists) recs.AddRange(b.GetReferences(list).Select(g => sdb.Find(g.TargetStringId)).Where(r => r is not null)!);
        foreach (var r in recs)
            foreach (var (k, f) in r.Filenames.Where(kv => kv.Value.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar));
                string bb = Meitou.Data.Ogre.OgreMeshReader.TryReadBounds(path, out var o) ? $"x {o.Min.X:0}..{o.Max.X:0} z {o.Min.Z:0}..{o.Max.Z:0} y {o.Min.Y:0}..{o.Max.Y:0}" : "unread";
                Console.WriteLine($"{b.Name}: {r.Name} [{k}] {Path.GetFileName(f)} {bb}");
            }
    }
    return 0;
}
// "--wallcheck x z": the base game's wall pieces near a spot: where each starts, which way its own +Z and +X point, and where the next
// piece starts (how walls chain). Prints only.
if (args.Contains("--wallcheck"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    int k = Array.IndexOf(args, "--wallcheck");
    var c = new System.Numerics.Vector2(float.Parse(args[k + 1]), float.Parse(args[k + 2]));
    var walls = level.Buildings().Where(b => System.Numerics.Vector2.Distance(new(b.Position.X, b.Position.Z), c) < 600)
        .Select(b => (B: b, R: sdb.Find(b.BuildingId))).Where(x => x.R is not null && (x.R.Name.Contains("Wall") || x.R.Name.Contains("Gate"))).ToList();
    foreach (var (b, r) in walls)
    {
        var p = new System.Numerics.Vector2(b.Position.X, b.Position.Z) - c;
        var z = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, b.Rotation);
        var x = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, b.Rotation);
        var others = walls.Where(o => o.B != b).Select(o => new System.Numerics.Vector2(o.B.Position.X, o.B.Position.Z) - c).OrderBy(o => System.Numerics.Vector2.Distance(o, p)).Take(2);
        Console.WriteLine($"{r!.Name,-28} at {p.X,6:0},{p.Y,6:0} +Z ({z.X,5:0.00},{z.Z,5:0.00}) +X ({x.X,5:0.00},{x.Z,5:0.00}) q ({b.Rotation.X:0.00},{b.Rotation.Y:0.00},{b.Rotation.Z:0.00},{b.Rotation.W:0.00}) nearest: "
            + string.Join(" ", others.Select(o => $"({o.X:0},{o.Y:0}) d{System.Numerics.Vector2.Distance(o, p):0}")));
    }
    return 0;
}
// "--sunk id,id": every base-game placement of these buildings: its height against the ground at its centre and the lowest / highest
// ground under its footprint (how the game sets sunk domes on slopes). Prints only.
if (args.Contains("--sunk"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    string root = Path.GetDirectoryName(inst.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    using var ground = Meitou.Data.World.TerrainHeightmap.Open(inst);
    foreach (var id in args[Array.IndexOf(args, "--sunk") + 1].Split(','))
    {
        var f = HallSites.FootprintOf(sdb, root, id);
        Console.WriteLine($"{sdb.Find(id)?.Name} ({id}) footprint x {f.Min(p => p.X):0}..{f.Max(p => p.X):0} z {f.Min(p => p.Y):0}..{f.Max(p => p.Y):0}");
        foreach (var b in level.Buildings().Where(b => b.BuildingId == id))
        {
            float c = ground.BuildingGroundAt(b.Position.X, b.Position.Z);
            var pts = f.Select(p => { var w = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(p.X, 0, p.Y), b.Rotation); return (P: p, G: ground.BuildingGroundAt(b.Position.X + w.X, b.Position.Z + w.Z) - c); }).ToList();
            var lo = pts.MinBy(x => x.G); var hi = pts.MaxBy(x => x.G);
            Console.WriteLine($"  Y {b.Position.Y,7:0}  low {lo.G,5:0} at ({lo.P.X:0},{lo.P.Y:0})  high {hi.G,5:0} at ({hi.P.X:0},{hi.P.Y:0})  " +
                string.Join(" ", pts.Select(x => $"{x.G:0}")));
        }
    }
    return 0;
}
// "--pitch": for each wall/gate kind, how far the base game sets the next piece along the piece's own +Z (its step), from every placement
// whose next piece lies straight ahead. Prints only.
if (args.Contains("--pitch"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var walls = level.Buildings().Select(b => (B: b, R: sdb.Find(b.BuildingId)))
        .Where(x => x.R is not null && (x.R.Name.Contains("Wall") || x.R.Name.Contains("Gate") || x.R.Name.Contains("Fence"))).ToList();
    var grid = walls.GroupBy(w => ((int)(w.B.Position.X / 500), (int)(w.B.Position.Z / 500))).ToDictionary(g => g.Key, g => g.ToList());
    string[] kinds = ["3004-Walls.mod", "3014-walls.mod", "3006-Walls.mod", "3015-walls.mod", "2916-Walls2.mod", "3087-walls.mod", "2932-Walls2.mod", "3088-walls.mod",
        "2939-Walls2.mod", "3025-walls.mod", "2934-Walls2.mod", "3026-walls.mod", "3005-Walls.mod", "3082-walls.mod", "3007-Walls.mod", "51838-Newwworld.mod", "51841-Newwworld.mod"];
    foreach (var kind in kinds)
    {
        var steps = new List<int>(); var nextKinds = new Dictionary<string, int>();
        foreach (var (b, r) in walls.Where(w => w.B.BuildingId == kind))
        {
            var p = new System.Numerics.Vector2(b.Position.X, b.Position.Z);
            var z3 = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, b.Rotation); var dir = new System.Numerics.Vector2(z3.X, z3.Z);
            var key = ((int)(p.X / 500), (int)(p.Y / 500));
            (float L, string Id)? best = null;
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++)
                if (grid.TryGetValue((key.Item1 + dx, key.Item2 + dz), out var list))
                    foreach (var o in list)
                    {
                        var d = new System.Numerics.Vector2(o.B.Position.X, o.B.Position.Z) - p;
                        float along = System.Numerics.Vector2.Dot(d, dir), off = MathF.Abs(dir.X * d.Y - dir.Y * d.X);
                        if (along > 15 && along < 520 && off < 6 && (best is null || along < best.Value.L)) best = (along, o.B.BuildingId);
                    }
            if (best is { } bb) { steps.Add((int)MathF.Round(bb.L)); nextKinds[sdb.Find(bb.Id)!.Name] = nextKinds.GetValueOrDefault(sdb.Find(bb.Id)!.Name) + 1; }
        }
        var mode = steps.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} x{g.Count()}");
        Console.WriteLine($"{sdb.Find(kind)?.Name,-30} ({kind}): steps {string.Join(", ", mode)} of {steps.Count}; next: {string.Join(", ", nextKinds.OrderByDescending(k => k.Value).Take(3).Select(k => $"{k.Key} {k.Value}"))}");
    }
    return 0;
}
// "--props": base-game outdoor props (wind generators, storage, crates, barrels, fires...) with how often the base game places them and
// their size, for the halls' dressing. Prints only.
if (args.Contains("--props"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    string root = Path.GetDirectoryName(inst.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var counts = level.Buildings().Where(b => b.Position.Y > -1000).GroupBy(b => b.BuildingId).ToDictionary(g => g.Key, g => g.Count());
    var rx = new System.Text.RegularExpressions.Regex("Wind|Generator|Storage|Crate|Barrel|Box|Campfire|Fire|Water|Well|Tank|Stall|Sign|Banner|Rack|Dummy|Lamp|Light|Tent|Shelter|Bench|Table|Junk|Scrap|Outhouse|Trough|Cart|Pole");
    foreach (var (id, n) in counts.OrderByDescending(kv => kv.Value))
    {
        if (sdb.Find(id) is not { } r || !rx.IsMatch(r.Name) || n < (args.Contains("--all") ? 1 : 8)) continue;
        var f = HallSites.FootprintOf(sdb, root, id);
        Console.WriteLine($"{n,5}  {r.Name,-36} {id,-26} {f.Max(p => p.X) - f.Min(p => p.X):0} x {f.Max(p => p.Y) - f.Min(p => p.Y):0}  interior:{r.GetBool("is interior")}");
    }
    return 0;
}
// "--designs <html>": the hall redesign's drafts drawn top-down (HallDesigns). Writes the page only.
if (args.Contains("--designs"))
{
    HallDesigns.Write(Meitou.Content.GameInstall.Open(args[0]), args[Array.IndexOf(args, "--designs") + 1]);
    return 0;
}
// "--frame-plans <html>": top-down plans of candidate base-game walled places (the redesign's wall rings). Writes the page only.
if (args.Contains("--frame-plans"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    string root = Path.GetDirectoryName(inst.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
    var sdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var all = level.Buildings().ToList();
    var feet = new Dictionary<string, List<System.Numerics.Vector2>>();
    (string Name, float X, float Z)[] spots =
    [
        ("Waystation (the current standard)", -71377, 25376), ("Waystation B", 29506, -10507), ("Waystation C", -67096, 101363),
        ("Black Dog HQ", 73299, 2819), ("Holy Mines (Wall II)", -25087, -34245), ("Holy Mines (makeshift)", -60655, -39051),
        ("Ruined Holy Outpost", -39775, 7754), ("The Bastion", 13730, -112421), ("Holy Mines (Wall III)", -25892, -14736),
        ("Crab Village (swamp fence)", 128349, 19457), ("Gatherer Village", -115304, -40205), ("Squin", -62461, 16347),
        ("Holy Mine Ruin (Wall III)", -16217, -28897), ("Holy Mines (Wall III, long)", -40351, -12264), ("Waystation (Wall III small)", -31698, 10950),
        ("Reaver Camp (small)", 108507, 13388), ("Grayflayer Village", -34602, 40162), ("Cannibal Village", -65388, -99378),
    ];
    var figs = new List<string>();
    foreach (var (name, x, z) in spots)
    {
        var c = new System.Numerics.Vector2(x, z);
        var shapes = new List<PlanDraw.Shape>();
        foreach (var b in all)
        {
            var at = new System.Numerics.Vector2(b.Position.X, b.Position.Z) - c;
            if (at.Length() > 650 || sdb.Find(b.BuildingId) is not { } r) continue;
            bool wall = r.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase) || r.Bools.GetValueOrDefault("links together") || r.Name.Contains("Fence") || r.Name.Contains("Walkboard");
            bool gate = r.Name.Contains("Gate", StringComparison.OrdinalIgnoreCase);
            bool house = !wall && !gate && System.Text.RegularExpressions.Regex.IsMatch(r.Name, "House|Shack|Store|Dome|Outpost|Bughouse|Longhouse|Tower|Citadel|Tent|Shelter|Generator|Lab|Snail");
            if (!wall && !gate && !house) continue;
            var foot = feet.TryGetValue(b.BuildingId, out var f) ? f : feet[b.BuildingId] = HallSites.FootprintOf(sdb, root, b.BuildingId);
            shapes.Add(new(r.Name, at with { Y = at.Y }, b.Rotation, foot, gate ? "gate" : wall ? "wall" : "house"));
        }
        figs.Add(PlanDraw.Svg($"{name} at {x:0},{z:0}", shapes));
    }
    PlanDraw.Page(args[Array.IndexOf(args, "--frame-plans") + 1], "Base-game walled places", figs);
    return 0;
}
// "--layouts": the interior layouts each house offers (interiors.level), for picking hall buildings. Prints only.
if (args.Contains("--layouts"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var ldb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst, includeInteriors: true);
    var by = new Dictionary<string, List<string>>();
    foreach (var r in level.Interiors!.OfType(FcsRecordType.InstanceCollection))
    {
        string b = r.GetString("associated building");
        if (b.Length == 0 || r.GetBool("is exterior")) continue;
        (by.TryGetValue(b, out var l) ? l : by[b] = []).Add(r.Name);
    }
    string[] want = ["L-House", "Storm House", "Small Shack", "Longhouse", "Swamp House", "Swamp Shack", "Swamp Store", "Swamp Dome", "Bughouse", "Y-House",
        "Snailhouse", "Stationhouse", "Outpost s-", "Medium Tent", "Small Tent", "Flat Shelter", "Scrap Tent", "Cannibal Shack", "Tallhouse", "Stephouse",
        "Double House", "Raised House", "Saloon", "Old House", "Ash Dome", "Hive Commune Hut", "Watchtower", "Metal Warehouse", "Cannibal Storage"];
    foreach (var b in ldb.OfType(FcsRecordType.Building).Where(b => want.Any(w => b.Name.StartsWith(w, StringComparison.Ordinal))).OrderBy(b => b.Name))
    {
        var shares = b.GetReferences("shares interiors with").Select(x => x.TargetStringId).Prepend(b.StringId);
        var names = shares.SelectMany(id => by.GetValueOrDefault(id) ?? []).Distinct().OrderBy(x => x);
        Console.WriteLine($"{b.Name} ({b.StringId}): " + string.Join(", ", names));
    }
    return 0;
}
// "--doors": which separate door pieces the base game places with each house (offset and turn in the house's own frame). Prints only.
if (args.Contains("--doors"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var ddb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(inst);
    var all = level.Buildings().ToList();
    var doors = all.Where(b => ddb.Find(b.BuildingId)?.Name is { } dn && (dn.Contains("Door", StringComparison.OrdinalIgnoreCase) || dn.Contains("Stair", StringComparison.OrdinalIgnoreCase) || dn.Contains("Ramp", StringComparison.OrdinalIgnoreCase))).ToList();
    string[] houses = ["4092-TwoStorey.mod", "4014-TwoStorey.mod", "3793-TwoStorey.mod", "3384-TwoStorey.mod", "4028-TwoStorey.mod", "5224-TwoStorey.mod",
        "5237-D-TwoStorey.mod", "5212-TwoStorey.mod", "5183-TwoStorey.mod", "4030-TwoStorey.mod", "3809-TwoStorey.mod", "3795-TwoStorey.mod",
        "48729-rebirth.mod", "727-gamedata.base", "48727-rebirth.mod"];
    foreach (var h in houses)
    {
        var placed = all.Where(b => b.BuildingId == h).ToList();
        var seen = new Dictionary<string, int>();
        foreach (var p in placed)
        {
            var inv = System.Numerics.Quaternion.Inverse(p.Rotation);
            foreach (var d in doors.Where(d => System.Numerics.Vector3.Distance(d.Position, p.Position) < 300))
            {
                var local = System.Numerics.Vector3.Transform(d.Position - p.Position, inv);
                var rot = inv * d.Rotation;
                string key = $"{ddb.Find(d.BuildingId)!.Name} ({d.BuildingId}) at {local.X:0},{local.Y:0},{local.Z:0} turn {rot.X:0.00},{rot.Y:0.00},{rot.Z:0.00},{rot.W:0.00}";
                seen[key] = seen.GetValueOrDefault(key) + 1;
            }
        }
        var ys = placed.Select(p => p.Position.Y).Order().ToList();
        if (ys.Count > 0) Console.WriteLine($"  height above ground: median {ys[ys.Count / 2]:0}, p25 {ys[ys.Count / 4]:0}, p75 {ys[ys.Count * 3 / 4]:0}");
        Console.WriteLine($"{ddb.Find(h)?.Name} x{placed.Count}: " + (seen.Count == 0 ? "no separate doors" : string.Join(" | ", seen.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Value}x {kv.Key}"))));
    }
    return 0;
}
// "--vendors": the guild quartermaster's shop squad's stock lists, and the base game's vendor lists by name. Prints only.
if (args.Contains("--vendors"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var vdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.FromInstall(inst));
    if (vdb.Find("44855-rebirth.mod") is { } qm)
        foreach (var k in qm.ReferenceLists)
            Console.WriteLine($"quartermaster {k}: {string.Join(", ", qm.GetReferences(k).Select(x => $"{x.TargetStringId} {vdb.Find(x.TargetStringId)?.Name?.Trim()} ({x.Values.Value0})"))}");
    foreach (var v in vdb.OfType(FcsRecordType.VendorList).OrderBy(r => r.Name, StringComparer.Ordinal))
        Console.WriteLine($"vendor list {v.StringId}: {v.Name.Trim()}");
    return 0;
}
// "--modfile <path>": every record of one .mod file with its own fields (what a patch changes). Prints only.
if (args.Contains("--modfile"))
{
    var mf = FcsReader.ReadFile(args[Array.IndexOf(args, "--modfile") + 1]);
    foreach (var r in mf.Records)
        Console.WriteLine($"{r.RecordType} {r.Name} ({r.StringId}): ints {string.Join(", ", r.Ints.Select(kv => kv.Key + "=" + kv.Value))} | floats {string.Join(", ", r.Floats.Select(kv => kv.Key + "=" + kv.Value))} | refs {string.Join(", ", r.References.Select(kv => kv.Key + ":" + string.Join("+", kv.Value.Select(x => x.TargetStringId + "(" + x.Value0 + "," + x.Value1 + ")"))))}");
    return 0;
}
// "--races": every race's max blood (base game), to compare animals and people. Prints only.
if (args.Contains("--races"))
{
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var rdb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(inst));
    foreach (var r in rdb.OfType(FcsRecordType.Race).OrderBy(r => r.GetFloat("max blood")))
        Console.WriteLine($"{r.GetFloat("max blood"),6} {r.Name}");
    return 0;
}
// "--animal <name>": the fields the hunt strength is read from, for every animal record whose name holds <name> (his full load order).
if (args.Contains("--animal"))
{
    string want = args[Array.IndexOf(args, "--animal") + 1];
    var inst = Meitou.Content.GameInstall.Open(args[0]);
    var adb = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.FromInstall(inst));
    foreach (var r in adb.OfType(FcsRecordType.AnimalCharacter).Where(r => r.Name.Contains(want, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Name))
    {
        string race = r.GetReferences("race").FirstOrDefault().TargetStringId ?? "";
        string weapon = r.GetReferences("weapon").FirstOrDefault().TargetStringId ?? "";
        var w = adb.Find(weapon);
        Console.WriteLine($"{r.Name} ({r.StringId}, {r.DefinedBy}): combat stats {r.GetInt("combat stats")}, animal strength {r.GetInt("animal strength")}, HP mult {r.GetFloat("HP mult", 1)}, "
            + $"race {adb.Find(race)?.Name} blood {adb.Find(race)?.GetFloat("max blood")}, weapon {w?.Name} cut {w?.GetFloat("cut damage multiplier", 1)} blunt {w?.GetFloat("blunt damage multiplier", 1)}, "
            + $"modified by {string.Join("/", r.ModifiedBy.Take(4))}");
    }
    return 0;
}
// The guild hall prototype (GuildHall.cs): the guild's faction, the hall's town and crews, and its level files beside the data file.
var install = Meitou.Content.GameInstall.Open(args[0]);
var db = Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.BaseGame(install));
var hallRecords = GuildHall.Records(db);
file.Records.AddRange(hallRecords);
// The halls' styles (HallStyles.cs): each style's crews, hall towns and outpost, made from the first hall's records.
file.Records.AddRange(HallStyles.Records(hallRecords.ToDictionary(r => r.StringId)));
// The guild's own conversations (Talk.cs): the secretary's dialogue tree (dialogue framework prototype).
file.Records.AddRange(Talk.Records());
var dataDir = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
if (Directory.Exists(Path.Combine(dataDir, "leveldata"))) Directory.Delete(Path.Combine(dataDir, "leveldata"), true);   // (0.18.16-0.18.21 shipped fixed halls)
// The halls' spot search (5-10 min): only when asked ("--halls", make-data.ps1 -Halls), after a change to the hall setups or the placing
// rules; the data file alone (records, dialogue) takes seconds. data\halls.json is committed and kept as it is otherwise.
if (args.Contains("--halls")) GuildHall.WritePlan(install, db, dataDir);
else Console.WriteLine("hall spot search skipped (data/halls.json kept; run make-data.ps1 -Halls to remake it)");
HallStyles.UpdatePlan(install, db, dataDir);
if (args.Contains("--preview-halls")) GuildHall.Preview(install, dataDir);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
FcsWriter.WriteFile(file, args[1]);
// Read it back: the file must load as the game would.
var check = FcsReader.ReadFile(args[1]);
Console.WriteLine($"wrote {args[1]}: {check.Records.Count} record(s): " + string.Join(", ", check.Records.Select(r => $"{r.Name} ({r.StringId}, type {r.Type})")));
return 0;
