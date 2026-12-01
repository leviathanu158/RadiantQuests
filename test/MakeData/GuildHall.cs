// Radiant Quests data file maker: the guild hall prototype. GPLv3 or later.
// One Adventurers' Guild hall, made the way Kenshi map mods add places (his design, 2026-12-01: brand-new halls, base-game assets only):
//   - records in the mod's data file: the guild's own faction, the hall's TOWN and its two crews (SQUAD_TEMPLATEs);
//   - level files in <mod folder>\leveldata: leveldata.level puts the town on the map, zone.<x>.<y>.zone stands its buildings.
// Everything is made from base-game records (gamedata.base and its core files): a vanilla outpost's (the Waystation's) town, bar and shop
// crews as the starting point, renamed and given to the guild. Our own ids throughout; nothing is copied from other mods.
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;

static class GuildHall
{
    // Our record ids in RadiantQuests.mod (1 is the Guild Parcel).
    public const string FactionId = "2-RadiantQuests.mod", SecretaryId = "3-RadiantQuests.mod", QuartermasterId = "4-RadiantQuests.mod",
        TownId = "5-RadiantQuests.mod";

    // The base-game records the hall is made from.
    const string TechHunters = "1233-gamedata.base", Waystation = "44854-rebirth.mod", WaystationBar = "44856-rebirth.mod",
        MechanicalShop = "44855-rebirth.mod", LHouse = "4014-TwoStorey.mod", StormHouse = "3793-TwoStorey.mod";

    /// <summary>The prototype's spot: open, flat ground 4500 west of the Hub (offline heightmap check: 27 units of rise within 400).</summary>
    static readonly Vector2 Spot = new(-54426, 5825);

    /// <summary>The records for the data file.</summary>
    public static List<FcsRecord> Records(GameDatabase db)
    {
        var faction = Copy(db, TechHunters, FactionId, "Adventurers' Guild");
        faction.References.Remove("relations");   // neutral to everyone (Tech Hunters' friends and foes are theirs)

        var secretary = Copy(db, WaystationBar, SecretaryId, "Guild Hall Secretary");
        secretary.Strings["building name"] = "Adventurers' Guild";
        Set(secretary, "faction", FactionId);

        var quartermaster = Copy(db, MechanicalShop, QuartermasterId, "Guild Quartermaster");
        quartermaster.Strings["building name"] = "Guild Quartermaster";
        Set(quartermaster, "faction", FactionId);

        var town = Copy(db, Waystation, TownId, "Adventurers' Guild Hall");
        town.Strings["unexplored name"] = "Adventurers' Guild Hall";
        Set(town, "faction", FactionId);
        town.References["residents"] = [new FcsReference(SecretaryId, 1, 1, 0), new FcsReference(QuartermasterId, 1, 2, 0)];
        town.References.Remove("default resident");
        // Travellers looking for work drink here: the bar's drifters, recruits and mercenaries, not the Waystation's faction police.
        if (town.References.TryGetValue("bar squads", out var bar))
            town.References["bar squads"] = [.. bar.Where(r => db.Find(r.TargetStringId)?.Name.Trim() is "Drifter squad bar" or "Recruits list" or "Mercenary guild")];
        town.Bools["residents override"] = true;
        return [faction, secretary, quartermaster, town];
    }

    /// <summary>Writes leveldata.level and the zone file into <paramref name="dir"/>.</summary>
    public static void WriteLevel(GameInstall install, GameDatabase db, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir)) File.Delete(old);
        float ground = 0;   // the town's instance Y is absolute in the base files; Meitou and the game place by zone, so the height only shows
        try { using var hm = Meitou.Data.World.TerrainHeightmap.Open(install); ground = hm.BuildingGroundAt(Spot.X, Spot.Y); } catch { }
        int zx = (int)Math.Floor(Spot.X / 4608) + 32, zz = (int)Math.Floor(Spot.Y / 4608) + 32;

        // The town on the map: an entry in the town list and its state, naming the zone it lies in.
        var list = new FcsRecord { RecordType = FcsRecordType.GamestateTownInstanceList, Name = "0", StringId = "0-townlist" };
        var townInstance = new FcsInstance { Id = "1-RadiantQuests-INGAME", Target = TownId, Position = new Vector3(Spot.X, ground, Spot.Y), Rotation = new Quaternion(0, 0, 0, 0) };
        townInstance.States.Add("1-RadiantQuests-INGAME-S5e");
        list.Instances.Add(townInstance);
        var townState = new FcsRecord { RecordType = FcsRecordType.GamestateTown, Name = "0", StringId = "1-RadiantQuests-INGAME-S5e" };
        townState.Ints["handC"] = 300; townState.Ints["handCS"] = StableInt("radiantquests hall 1"); townState.Ints["handI"] = 0;
        townState.Ints["handS"] = 0; townState.Ints["handTYPE"] = 13;
        townState.Ints["zones_count"] = 1; townState.Ints["zone_x_0"] = zx; townState.Ints["zone_y_0"] = zz;
        townState.Strings["instance"] = townInstance.Id;
        Write(Path.Combine(dir, "leveldata.level"), [list, townState]);

        // The buildings: the hall (an L-House: the secretary's bar) and the quartermaster's store (an Old Storm House), laid out as the
        // Waystation's two houses stand round its centre (sizes known to fit side by side), turned as they are there.
        var buildings = new FcsRecord { RecordType = FcsRecordType.InstanceCollection, Name = "0", StringId = "0-buildinglist" };
        var states = new List<FcsRecord>();
        var plan = new (string Target, Vector2 Offset, Quaternion Rotation, string Name)[]
        {
            (LHouse, new Vector2(-225, 48), new Quaternion(0.003477423f, 0, 0.0104555795f, 0.9999393f), "Adventurers' Guild"),
            (StormHouse, new Vector2(-44, 158), BaseRotation(install, "4-rebirth-INGAME"), "Guild Quartermaster"),
        };
        int n = 0;
        foreach (var (target, offset, rotation, name) in plan)
        {
            n++;
            string id = $"{n + 1}-RadiantQuests-INGAME";
            var inst = new FcsInstance { Id = id, Target = target, Position = new Vector3(Spot.X + offset.X, 0, Spot.Y + offset.Y), Rotation = rotation };
            inst.States.Add(id + "-S23");
            buildings.Instances.Add(inst);
            // A plain level state (no saved interior: the housing lays it out from the crew's layout).
            var st = new FcsRecord { RecordType = FcsRecordType.GamestateBuilding, Name = "0", StringId = id + "-S23" };
            st.Bools["is complete"] = true; st.Bools["destroyed"] = false; st.Bools["is public day"] = true; st.Bools["is inside building"] = false;
            st.Bools["foliage"] = false;
            st.Ints["flags"] = 1; st.Ints["floornum"] = 0; st.Ints["version"] = 270;
            st.Ints["handleC"] = zz * 64 + zx + 1; st.Ints["handleCS"] = 11111; st.Ints["handleI"] = 900000 + n;
            st.Ints["handleS"] = StableInt("radiantquests building " + id); st.Ints["handleTYPE"] = 0;
            st.Floats["player furniture Y offset"] = 0;
            st.Strings["name"] = name; st.Strings["owner faction ID"] = FactionId;
            st.Strings["residents template"] = ""; st.Strings["squad template"] = "";
            states.Add(st);
        }
        Write(Path.Combine(dir, $"zone.{zx}.{zz}.zone"), [buildings, .. states]);
    }

    static Quaternion BaseRotation(GameInstall install, string instanceId)
    {
        var file = FcsReader.ReadFile(Path.Combine(install.DataDirectory, "newland", "leveldata", "rebirth", "zone.16.37.zone"));
        return file.Records.SelectMany(r => r.Instances).FirstOrDefault(i => i.Id == instanceId)?.Rotation ?? Quaternion.Identity;
    }

    static void Write(string path, List<FcsRecord> records)
    {
        var file = new FcsFile { FileType = FcsFileType.V15, Version = 1, NextId = 1 };
        file.Records.AddRange(records);
        FcsWriter.WriteFile(file, path);
        var check = FcsReader.ReadFile(path);
        Console.WriteLine($"wrote {path}: {check.Records.Count} record(s), {check.Records.Sum(r => r.Instances.Count)} instance(s)");
    }

    /// <summary>A copy of a merged base-game record under our id and name.</summary>
    static FcsRecord Copy(GameDatabase db, string from, string id, string name)
    {
        var src = db.Find(from) ?? throw new InvalidOperationException($"base record {from} not found");
        var r = new FcsRecord { RecordType = src.Type, Name = name, StringId = id };
        foreach (var (k, v) in src.Bools) r.Bools[k] = v;
        foreach (var (k, v) in src.Floats) r.Floats[k] = v;
        foreach (var (k, v) in src.Ints) r.Ints[k] = v;
        foreach (var (k, v) in src.Vector3S) r.Vector3S[k] = v;
        foreach (var (k, v) in src.Vector4S) r.Vector4S[k] = v;
        foreach (var (k, v) in src.Strings) r.Strings[k] = v;
        foreach (var (k, v) in src.Filenames) r.Filenames[k] = v;
        foreach (var list in src.ReferenceLists)
            r.References[list] = [.. src.GetReferences(list).Select(g => new FcsReference(g.TargetStringId, g.Values.Value0, g.Values.Value1, g.Values.Value2))];
        return r;
    }

    static void Set(FcsRecord r, string list, string target) => r.References[list] = [new FcsReference(target, 0, 0, 0)];

    /// <summary>A fixed int from a text (FNV-1a): the same every run, so the files only change when the hall does.</summary>
    static int StableInt(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) { h ^= c; h *= 16777619; }
        return (int)h;
    }
}
