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
