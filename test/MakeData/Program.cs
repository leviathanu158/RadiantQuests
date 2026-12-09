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
