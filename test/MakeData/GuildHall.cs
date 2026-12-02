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

    /// <summary>The prototype's spot: the flattest open ground 4000-9000 from the Hub (FindSpot), set by WriteLevel.</summary>
    static Vector2 Spot;

    /// <summary>The most the ground may rise or fall across a compound (units): more and walls step or float.</summary>
    const float MostRise = 40;

    /// <summary>The compound's pieces round its centre: the Waystation's frame (walls, gate, ramps, turrets, generator), its two houses as the
    /// hall and store, and our cage shack and watchtower in its yard.</summary>
    static List<(string Target, Vector2 Offset, float Y, Quaternion Rotation, string Name)> Plan(GameInstall install, GameDatabase db)
    {
        var source = FcsReader.ReadFile(Path.Combine(install.DataDirectory, "newland", "leveldata", "rebirth", "zone.16.37.zone"));
        var origin = new Vector2(-71377.28f, 25375.996f);   // the Waystation's town centre
        var pieces = source.Records.First(r => r.StringId == "0-buildinglist").Instances
            .Where(i => i.Target.Length > 0 && (new Vector2(i.Position.X, i.Position.Z) - origin).Length() <= 700).ToList();
        var walls = pieces.Where(i => db.Find(i.Target)?.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase) == true).ToList();
        var plan = new List<(string, Vector2, float, Quaternion, string)>();
        foreach (var inst in pieces)
        {
            var off = new Vector2(inst.Position.X, inst.Position.Z) - origin;
            string name = inst.Target switch { LHouse => "Adventurers' Guild", StormHouse => "Guild Quartermaster", _ => db.Find(inst.Target)?.Name ?? "" };
            float y = 0;
            if (name.Contains("Turret", StringComparison.OrdinalIgnoreCase) && walls.Count > 0)
            {
                var under = walls.OrderBy(w => Vector2.Distance(new Vector2(w.Position.X, w.Position.Z), new Vector2(inst.Position.X, inst.Position.Z))).First();
                y = inst.Position.Y - under.Position.Y;
            }
            plan.Add((inst.Target, off, y, inst.Rotation, name));
        }
        plan.Add((CageShack, new Vector2(-250, -140), 0, Quaternion.Identity, "Guild Cages"));
        plan.Add((CageShack, new Vector2(110, -50), 0, Quaternion.Identity, "Guild Barracks"));   // a small shack: the watchtower filled the yard
        return plan;
    }

    /// <summary>How much the ground rises and falls across a compound of radius 450 at <paramref name="at"/> (every 50 units); null over water.</summary>
    static float? Rise(Meitou.Data.World.TerrainHeightmap hm, Vector2 at)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (float dx = -450; dx <= 450; dx += 50)
            for (float dz = -450; dz <= 450; dz += 50)
            {
                if (dx * dx + dz * dz > 450 * 450) continue;
                float h = hm.BuildingGroundAt(at.X + dx, at.Y + dz);
                if (h <= 100.5f) return null;   // building ground is never below 100: that is water
                lo = Math.Min(lo, h); hi = Math.Max(hi, h);
            }
        return hi - lo;
    }

    /// <summary>The flattest dry spot 4000-14000 from <paramref name="near"/>, at least 3000 from every placed town.</summary>
    static Vector2 FindSpot(GameInstall install, Meitou.Data.World.TerrainHeightmap hm, Vector2 near)
    {
        var towns = Meitou.Data.World.WorldLevelData.LoadBaseGame(install).Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).ToList();
        (Vector2 P, float Rise) best = (near, float.MaxValue);
        for (float r = 4000; r <= 14000; r += 250)
            for (int a = 0; a < 72; a++)
            {
                var p = near + new Vector2(MathF.Cos(a * MathF.PI / 36), MathF.Sin(a * MathF.PI / 36)) * r;
                if (towns.Any(t => Vector2.Distance(t, p) < 3000)) continue;
                if (Rise(hm, p) is { } rise && rise < best.Rise) best = (p, rise);
            }
        Console.WriteLine($"  spot {best.P.X:0},{best.P.Y:0}: ground rises {best.Rise:0.0} across the compound (most allowed {MostRise})");
        if (best.Rise > MostRise) throw new InvalidOperationException("no spot flat enough for the guild hall");
        return best.P;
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
        float ground;   // the town's instance Y is absolute in the base files
        using (var hm0 = Meitou.Data.World.TerrainHeightmap.Open(install))
        {
            Spot = FindSpot(install, hm0, new Vector2(-50979, 2932));   // near the Hub (the test save's start)
            ground = hm0.BuildingGroundAt(Spot.X, Spot.Y);
        }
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

        // The compound (his choice, 2026-12-01: walled, with a gate and guild guards; compact). The frame is the base game's Waystation outpost
        // (walls, gate, ramps, turrets, wind generator, about 700 across) as it stands round its own centre; its two houses become the hall (the
        // secretary's bar) and the quartermaster's store; a cage shack (the cage keeper) and a watchtower (the guards' barracks) stand in its yard.
        // Heights (his rule: nothing may float or clip into the ground): every piece stands on its own ground (height above ground 0); a
        // turret stands on top of the wall it stood on at the Waystation (its height over that wall kept). The spot must be flat across the
        // whole compound for that to look right: Plan() and FlatSpot() pick it.
        using var hm = Meitou.Data.World.TerrainHeightmap.Open(install);
        var plan = Plan(install, db);
        var buildings = new FcsRecord { RecordType = FcsRecordType.InstanceCollection, Name = "0", StringId = "0-buildinglist" };
        var states = new List<FcsRecord>();
        int n = 0;
        foreach (var (target, offset, y, rotation, name) in plan)
        {
            n++;
            string id = $"{n + 1}-RadiantQuests-INGAME";
            var inst = new FcsInstance { Id = id, Target = target, Position = new Vector3(Spot.X + offset.X, y, Spot.Y + offset.Y), Rotation = rotation };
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
            Console.WriteLine($"  {name,-38} at {offset.X,6:0},{offset.Y,6:0} height over ground {y,6:0.0}");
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
