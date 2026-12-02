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
        TownId = "5-RadiantQuests.mod", CageKeeperId = "6-RadiantQuests.mod", GuardsId = "7-RadiantQuests.mod";

    // The base-game records the hall is made from.
    const string TechHunters = "1233-gamedata.base", Waystation = "44854-rebirth.mod", WaystationBar = "44856-rebirth.mod",
        MechanicalShop = "44855-rebirth.mod", LHouse = "4014-TwoStorey.mod", StormHouse = "3793-TwoStorey.mod",
        CageShack = "4092-TwoStorey.mod", Watchtower = "4104-D-TwoStorey.mod", SlaveCageShack = "54305-rebirth.mod", FlotsamGuards = "49573-arg.mod",
        NinjaGuard = "44861-rebirth.mod";

    /// <summary>
    /// The hall setups (his request, 2026-12-01: a few setups give more spots; walled where it fits, turned to suit the ground):
    ///   - "Walled compound": the base game's Waystation frame (walls, gate, connectors, ramps, turrets, wind generator, ~700 across) with
    ///     the hall (L-House, the secretary's bar), the store (Old Storm House, the quartermaster) and two small shacks (cages; guards) in
    ///     its yard; houses may be nudged a little (30) inside the walls.
    ///   - "Open camp": the same four buildings without walls, for rough land: each nudged up to 120 to its flattest patch.
    /// Both are tried turned every 45 degrees (HallSites.Fit).
    /// </summary>
    static List<HallSites.Layout> Layouts(GameInstall install, GameDatabase db, string kenshiRoot)
    {
        var source = FcsReader.ReadFile(Path.Combine(install.DataDirectory, "newland", "leveldata", "rebirth", "zone.16.37.zone"));
        var origin = new Vector2(-71377.28f, 25375.996f);   // the Waystation's town centre
        var frame = source.Records.First(r => r.StringId == "0-buildinglist").Instances
            .Where(i => i.Target.Length > 0 && (new Vector2(i.Position.X, i.Position.Z) - origin).Length() <= 700).ToList();
        bool IsWall(string target) => db.Find(target) is { } b && (b.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase)
            || b.Name.Contains("Gate", StringComparison.OrdinalIgnoreCase) || b.Bools.GetValueOrDefault("links together"));
        var walls = frame.Where(i => IsWall(i.Target)).ToList();
        List<Vector2> Foot(string target) => HallSites.FootprintOf(db, kenshiRoot, target);

        var compound = new List<HallSites.Piece>();
        foreach (var inst in frame)
        {
            var off = new Vector2(inst.Position.X, inst.Position.Z) - origin;
            string name = inst.Target switch { LHouse => "Adventurers' Guild", StormHouse => "Guild Quartermaster", _ => db.Find(inst.Target)?.Name ?? "" };
            if (IsWall(inst.Target))
                compound.Add(new(inst.Target, off, HallSites.Upright(inst.Rotation), name, HallSites.Kind.Wall, Foot(inst.Target),
                    Gate: name.Contains("Gate", StringComparison.OrdinalIgnoreCase)));
            else if (name.Contains("Turret", StringComparison.OrdinalIgnoreCase) && walls.Count > 0)
            {
                var under = walls.OrderBy(w => Vector2.Distance(new Vector2(w.Position.X, w.Position.Z), new Vector2(inst.Position.X, inst.Position.Z))).First();
                compound.Add(new(inst.Target, off, HallSites.Upright(inst.Rotation), name, HallSites.Kind.Turret, [Vector2.Zero],
                    OverWall: inst.Position.Y - under.Position.Y));
            }
            else compound.Add(new(inst.Target, off, inst.Rotation, name, HallSites.Kind.House, Foot(inst.Target), Nudge: 30, Designed: true));
        }
        // (The shacks stay at the yard spots checked in game: nudged, one went into the wall - his report, 2026-12-01.)
        compound.Add(new(CageShack, new Vector2(-250, -140), Quaternion.Identity, "Guild Cages", HallSites.Kind.House, Foot(CageShack), Designed: true));
        compound.Add(new(CageShack, new Vector2(110, -50), Quaternion.Identity, "Guild Barracks", HallSites.Kind.House, Foot(CageShack), Designed: true));

        var camp = new List<HallSites.Piece>
        {
            new(LHouse, Vector2.Zero, Quaternion.Identity, "Adventurers' Guild", HallSites.Kind.House, Foot(LHouse), Nudge: 120),
            new(StormHouse, new Vector2(300, 40), Quaternion.Identity, "Guild Quartermaster", HallSites.Kind.House, Foot(StormHouse), Nudge: 120),
            new(CageShack, new Vector2(-60, 260), Quaternion.Identity, "Guild Cages", HallSites.Kind.House, Foot(CageShack), Nudge: 120),
            new(CageShack, new Vector2(240, -220), Quaternion.Identity, "Guild Barracks", HallSites.Kind.House, Foot(CageShack), Nudge: 120),
        };
        return [new("Walled compound", true, compound), new("Open camp", false, camp)];
    }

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

        // The cage keeper: one guard in the cage shack (its "Cages" layout), where capture quests' prisoners will be locked up.
        var cageKeeper = Copy(db, SlaveCageShack, CageKeeperId, "Guild Cage Keeper");
        cageKeeper.Strings["building name"] = "Guild Cages";
        Set(cageKeeper, "faction", FactionId);
        cageKeeper.References["leader"] = [new FcsReference(NinjaGuard, 1, 0, 0)];
        cageKeeper.References["building"] = [new FcsReference(CageShack, 0, 0, 0)];

        // The guild's guards: a squad of fighters living in a small shack (its "Residential Small" layout; the watchtower first tried filled
        // the compact yard and pressed into the wall), guarding the compound.
        var guards = Copy(db, FlotsamGuards, GuardsId, "Guild Guards");
        guards.Strings["building name"] = "Guild Barracks";
        guards.Strings["layout interior"] = "Residential Small";
        guards.Strings["layout exterior"] = "";
        Set(guards, "faction", FactionId);
        guards.References["squad"] = [new FcsReference(NinjaGuard, 4, 0, 0)];
        guards.References["building"] = [new FcsReference(CageShack, 0, 0, 0)];

        secretary.References["building"] = [new FcsReference(LHouse, 0, 0, 0)];
        quartermaster.References["building"] = [new FcsReference(StormHouse, 0, 0, 0)];

        var town = Copy(db, Waystation, TownId, "Adventurers' Guild Hall");
        town.Strings["unexplored name"] = "Adventurers' Guild Hall";
        Set(town, "faction", FactionId);
        town.References["residents"] = [new FcsReference(SecretaryId, 1, 1, 0), new FcsReference(QuartermasterId, 1, 2, 0),
            new FcsReference(CageKeeperId, 1, 3, 0), new FcsReference(GuardsId, 1, 4, 0)];
        town.References.Remove("default resident");
        // Travellers looking for work drink here: the bar's drifters, recruits and mercenaries, not the Waystation's faction police.
        if (town.References.TryGetValue("bar squads", out var bar))
            town.References["bar squads"] = [.. bar.Where(r => db.Find(r.TargetStringId)?.Name.Trim() is "Drifter squad bar" or "Recruits list" or "Mercenary guild")];
        town.Bools["residents override"] = true;
        return [faction, secretary, quartermaster, cageKeeper, guards, town];
    }

    /// <summary>Writes leveldata.level and the zone file into <paramref name="dir"/>.</summary>
    public static void WriteLevel(GameInstall install, GameDatabase db, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir)) File.Delete(old);
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var halls = HallSites.Choose(install, db, Layouts(install, db, kenshiRoot));
        using var hm = Meitou.Data.World.TerrainHeightmap.Open(install);
        static (int X, int Z) ZoneOf(Vector2 p) => ((int)Math.Floor(p.X / 4608) + 32, (int)Math.Floor(p.Y / 4608) + 32);

        // The towns on the map: one entry each in the town list, with its state naming the zones its buildings lie in.
        var list = new FcsRecord { RecordType = FcsRecordType.GamestateTownInstanceList, Name = "0", StringId = "0-townlist" };
        var townStates = new List<FcsRecord>();
        var zones = new SortedDictionary<(int, int), (FcsRecord List, List<FcsRecord> States)>();
        var report = new List<string>();
        for (int h = 0; h < halls.Count; h++)
        {
            var hall = halls[h];
            string townId = $"{h + 1}-RadiantQuests-INGAME";
            var townInstance = new FcsInstance { Id = townId, Target = TownId, Rotation = new Quaternion(0, 0, 0, 0),
                Position = new Vector3(hall.Centre.X, hm.BuildingGroundAt(hall.Centre.X, hall.Centre.Y), hall.Centre.Y) };
            townInstance.States.Add(townId + "-S5e");
            list.Instances.Add(townInstance);
            var townState = new FcsRecord { RecordType = FcsRecordType.GamestateTown, Name = "0", StringId = townId + "-S5e" };
            townState.Ints["handC"] = 300; townState.Ints["handCS"] = StableInt("radiantquests hall " + (h + 1)); townState.Ints["handI"] = 0;
            townState.Ints["handS"] = 0; townState.Ints["handTYPE"] = 13;
            var hallZones = hall.Pieces.Select(p => ZoneOf(p.At)).Distinct().OrderBy(z => z).ToList();
            townState.Ints["zones_count"] = hallZones.Count;
            for (int i = 0; i < hallZones.Count; i++) { townState.Ints[$"zone_x_{i}"] = hallZones[i].X; townState.Ints[$"zone_y_{i}"] = hallZones[i].Z; }
            townState.Strings["instance"] = townId;
            townStates.Add(townState);

            // Its buildings, each in the zone file of the zone it stands in (plain level states: the housing lays out the interiors).
            for (int i = 0; i < hall.Pieces.Count; i++)
            {
                var piece = hall.Pieces[i];
                var zone = ZoneOf(piece.At);
                if (!zones.TryGetValue(zone, out var z))
                    zones[zone] = z = (new FcsRecord { RecordType = FcsRecordType.InstanceCollection, Name = "0", StringId = "0-buildinglist" }, []);
                int n = (h + 1) * 1000 + i + 1;
                string id = $"{n}-RadiantQuests-INGAME";
                var inst = new FcsInstance { Id = id, Target = piece.Target, Position = new Vector3(piece.At.X, piece.Y, piece.At.Y), Rotation = piece.Rotation };
                inst.States.Add(id + "-S23");
                z.List.Instances.Add(inst);
                var st = new FcsRecord { RecordType = FcsRecordType.GamestateBuilding, Name = "0", StringId = id + "-S23" };
                st.Bools["is complete"] = true; st.Bools["destroyed"] = false; st.Bools["is public day"] = true; st.Bools["is inside building"] = false;
                st.Bools["foliage"] = false;
                st.Ints["flags"] = 1; st.Ints["floornum"] = 0; st.Ints["version"] = 270;
                st.Ints["handleC"] = zone.Item2 * 64 + zone.Item1 + 1; st.Ints["handleCS"] = 11111; st.Ints["handleI"] = 900000 + n;
                st.Ints["handleS"] = StableInt("radiantquests building " + id); st.Ints["handleTYPE"] = 0;
                st.Floats["player furniture Y offset"] = 0;
                st.Strings["name"] = piece.Name; st.Strings["owner faction ID"] = FactionId;
                st.Strings["residents template"] = ""; st.Strings["squad template"] = "";
                z.States.Add(st);
            }
            report.Add($"{h + 1}\t{hall.Region}\t{hall.Layout}\t{hall.Centre.X:0}\t{hall.Centre.Y:0}\t{hall.Yaw}\t{hall.RoadDistance:0}\t{hall.Worst:0.0}");
        }
        Write(Path.Combine(dir, "leveldata.level"), [list, .. townStates]);
        foreach (var ((zx, zz), z) in zones) Write(Path.Combine(dir, $"zone.{zx}.{zz}.zone"), [z.List, .. z.States]);
        // (For tests and review: where every hall stands. Kept beside the tool, not shipped.)
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "halls.txt"), ["hall\tregion\tsetup\tx\tz\tturn\troad\tworst", .. report]);
        Console.WriteLine($"{halls.Count} halls written");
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
