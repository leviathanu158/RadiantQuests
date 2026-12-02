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

    /// <summary>The prototype's spot near the Hub, chosen by FindSpot, set by WriteLevel.</summary>
    static Vector2 Spot;

    // WALLS ON UNEVEN GROUND (his report, 2026-12-01: pieces each on their own ground sank, and their walkways could not be walked; his
    // rule: walls must work, robustly). Kenshi's own walls (4215 placed pieces in the base level data, measured) sit mostly ABOVE their ground
    // (median 10 units, a quarter 28 or more, 1 in 20 over 64): their deep foundations hide the gap. So the wall ring is LEVEL: every wall
    // piece, the gate, its connectors and ramps stand at one height (the ground at the gate, so the gate meets the ground), their walkways
    // meet as on flat land, and a spot is used only when no piece ends up sunk more than WallSink (walkway still reachable) or raised more
    // than WallLift (foundation still covers the gap, well inside what Kenshi's own walls do). Turrets keep their height over their wall.
    // Houses each stand on their own ground, on a patch flat enough (HouseRise across HouseRadius).

    /// <summary>
    /// How far a wall piece may sit below its ground (units: its walkway still reachable) and how far above it. Kenshi's wall models reach
    /// about 49 below the point they are placed at (Defensive Wall II, Short, Gate, Ramp: bounds -49 to -52), so a piece raised at most 30
    /// keeps about 19 in the ground (his rule, 2026-12-01: walls must stand IN the ground). Both are checked along each piece's whole
    /// footprint (from its model's bounds), not only at its centre.
    /// </summary>
    const float WallSink = 8, WallLift = 30;

    /// <summary>How much the ground may rise under one house (units, across <see cref="HouseRadius"/>): Kenshi's own houses (L-House, Old
    /// Storm House, Small Shack: 355 placed, measured) stand on a median 41-47 and three in four on up to 66-71.</summary>
    const float HouseRise = 60, HouseRadius = 130;

    enum Kind { Wall, Turret, House }

    /// <summary>A piece of the compound: what it is, where round the centre, its turn (walls: upright, turned only), and for a turret its
    /// height over its wall.</summary>
    sealed record Piece(string Target, Vector2 Offset, Quaternion Rotation, string Name, Kind Kind, float OverWall, bool Gate)
    {
        /// <summary>The footprint points round the piece's own placement point (its model's bounds, turned as it stands); the point alone
        /// when the model can't be read.</summary>
        public List<Vector2> Footprint { get; init; } = [Vector2.Zero];
    }

    /// <summary>A model's footprint corners and mid-points in its own frame (X and Z of its bounds), from the building's meshes: its own,
    /// else a part's, else its wall master's.</summary>
    static List<Vector2>? FootprintOf(GameDatabase db, string target)
    {
        var b = db.Find(target);
        if (b is null) return null;
        var records = new List<GameRecord> { b };
        foreach (var list in new[] { "parts", "wall master", "snaps to" })
            records.AddRange(b.GetReferences(list).Select(g => db.Find(g.TargetStringId)).Where(r => r is not null)!);
        foreach (var r in records)
            foreach (var f in r.Filenames.Values.Where(v => v.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(KenshiRoot, f.Replace('/', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar));
                if (!Meitou.Data.Ogre.OgreMeshReader.TryReadBounds(path, out var bb)) continue;
                float x0 = bb.Min.X, x1 = bb.Max.X, z0 = bb.Min.Z, z1 = bb.Max.Z, xm = (x0 + x1) / 2, zm = (z0 + z1) / 2;
                return [new(x0, z0), new(x0, zm), new(x0, z1), new(xm, z0), new(xm, zm), new(xm, z1), new(x1, z0), new(x1, zm), new(x1, z1)];
            }
        return null;
    }

    /// <summary>The Kenshi folder (set by WriteLevel), for reading models.</summary>
    static string KenshiRoot = "";

    /// <summary>The compound's pieces round its centre: the Waystation's frame (walls, gate, ramps, turrets, generator), its two houses as the
    /// hall and store, and two small shacks (cages, guards) in its yard.</summary>
    static List<Piece> Plan(GameInstall install, GameDatabase db)
    {
        var source = FcsReader.ReadFile(Path.Combine(install.DataDirectory, "newland", "leveldata", "rebirth", "zone.16.37.zone"));
        var origin = new Vector2(-71377.28f, 25375.996f);   // the Waystation's town centre
        var pieces = source.Records.First(r => r.StringId == "0-buildinglist").Instances
            .Where(i => i.Target.Length > 0 && (new Vector2(i.Position.X, i.Position.Z) - origin).Length() <= 700).ToList();
        bool IsWall(string target) => db.Find(target) is { } b && (b.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase)
            || b.Name.Contains("Gate", StringComparison.OrdinalIgnoreCase) || b.Bools.GetValueOrDefault("links together"));
        var walls = pieces.Where(i => IsWall(i.Target)).ToList();
        var plan = new List<Piece>();
        foreach (var inst in pieces)
        {
            var off = new Vector2(inst.Position.X, inst.Position.Z) - origin;
            string name = inst.Target switch { LHouse => "Adventurers' Guild", StormHouse => "Guild Quartermaster", _ => db.Find(inst.Target)?.Name ?? "" };
            if (IsWall(inst.Target))
            {
                var turn = Upright(inst.Rotation);
                var local = FootprintOf(db, inst.Target) ?? [Vector2.Zero];
                var foot = local.Select(v => { var w = Vector3.Transform(new Vector3(v.X, 0, v.Y), turn); return new Vector2(w.X, w.Z); }).ToList();
                plan.Add(new Piece(inst.Target, off, turn, name, Kind.Wall, 0, name.Contains("Gate", StringComparison.OrdinalIgnoreCase)) { Footprint = foot });
            }
            else if (name.Contains("Turret", StringComparison.OrdinalIgnoreCase) && walls.Count > 0)
            {
                var under = walls.OrderBy(w => Vector2.Distance(new Vector2(w.Position.X, w.Position.Z), new Vector2(inst.Position.X, inst.Position.Z))).First();
                plan.Add(new Piece(inst.Target, off, Upright(inst.Rotation), name, Kind.Turret, inst.Position.Y - under.Position.Y, false));
            }
            else plan.Add(new Piece(inst.Target, off, inst.Rotation, name, Kind.House, 0, false));
        }
        plan.Add(new Piece(CageShack, new Vector2(-250, -140), Quaternion.Identity, "Guild Cages", Kind.House, 0, false));
        plan.Add(new Piece(CageShack, new Vector2(110, -50), Quaternion.Identity, "Guild Barracks", Kind.House, 0, false));
        return plan;
    }

    /// <summary>The turn about the vertical alone (a wall on a level ring stands upright).</summary>
    static Quaternion Upright(Quaternion q)
    {
        var f = Vector3.Transform(Vector3.UnitX, q);
        float yaw = MathF.Atan2(-f.Z, f.X);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    }

    /// <summary>
    /// Every piece's height above its own ground at <paramref name="at"/> (the files' instance Y), or why the spot won't do: water, a wall
    /// sunk or raised too far, a house on a slope.
    /// </summary>
    static (List<float>? Heights, string Why, float Worst) Heights(Meitou.Data.World.TerrainHeightmap hm, Vector2 at, List<Piece> plan)
    {
        float G(Vector2 off) => hm.BuildingGroundAt(at.X + off.X, at.Y + off.Y);
        var gate = plan.FirstOrDefault(p => p.Gate) ?? plan.First(p => p.Kind == Kind.Wall);
        float ring = G(gate.Offset);
        var heights = new List<float>();
        float worst = 0;
        foreach (var p in plan)
        {
            float ground = G(p.Offset);
            if (ground <= 100.5f) return (null, "water", float.MaxValue);   // building ground is never below 100: that is water
            switch (p.Kind)
            {
                case Kind.Wall:
                    foreach (var f in p.Footprint)
                    {
                        float g = G(p.Offset + f);
                        if (g <= 100.5f) return (null, "water", float.MaxValue);
                        if (ring - g < -WallSink) return (null, $"{p.Name} sunk {g - ring:0}", float.MaxValue);
                        if (ring - g > WallLift) return (null, $"{p.Name} raised {ring - g:0}", float.MaxValue);
                        worst = Math.Max(worst, Math.Abs(ring - g));
                    }
                    heights.Add(ring - ground);
                    break;
                case Kind.Turret:
                    heights.Add(ring + p.OverWall - ground);
                    break;
                default:
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (float dx = -HouseRadius; dx <= HouseRadius; dx += HouseRadius / 3)
                        for (float dz = -HouseRadius; dz <= HouseRadius; dz += HouseRadius / 3)
                        {
                            float h = G(p.Offset + new Vector2(dx, dz));
                            if (h <= 100.5f) return (null, "water", float.MaxValue);
                            lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                        }
                    if (hi - lo > HouseRise) return (null, $"{p.Name} on a slope of {hi - lo:0}", float.MaxValue);
                    // Raised so its uphill side meets the ground, as Kenshi's own houses are (median 10-15 above the ground at the centre).
                    heights.Add(Math.Max(0, hi - ground - 5));
                    worst = Math.Max(worst, (hi - lo) * 0.25f);
                    break;
            }
        }
        return (heights, "", worst);
    }

    /// <summary>The best spot 4000-14000 from <paramref name="near"/>, at least 3000 from every placed town: every piece fits (Heights), the
    /// walls nearest their ground.</summary>
    static Vector2 FindSpot(GameInstall install, Meitou.Data.World.TerrainHeightmap hm, Vector2 near, List<Piece> plan)
    {
        var towns = Meitou.Data.World.WorldLevelData.LoadBaseGame(install).Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).ToList();
        (Vector2 P, float Worst) best = (near, float.MaxValue);
        int tried = 0, fit = 0;
        var why = new Dictionary<string, int>();
        for (float r = 4000; r <= 14000; r += 250)
            for (int a = 0; a < 72; a++)
            {
                var p = near + new Vector2(MathF.Cos(a * MathF.PI / 36), MathF.Sin(a * MathF.PI / 36)) * r;
                if (towns.Any(t => Vector2.Distance(t, p) < 3000)) continue;
                tried++;
                var (h, w, worst) = Heights(hm, p, plan);
                if (h is null) { string k = w.Contains("sunk") ? "sunk" : w.Contains("raised") ? "raised" : w.Contains("slope") ? "slope" : w; why[k] = why.GetValueOrDefault(k) + 1; continue; }
                fit++;
                if (worst < best.Worst) best = (p, worst);
            }
        Console.WriteLine("  refused: " + string.Join(", ", why.Select(k => $"{k.Key} {k.Value}")));
        Console.WriteLine($"  spots tried {tried}, fit {fit}; best {best.P.X:0},{best.P.Y:0} (walls at most {best.Worst:0.0} off their ground)");
        if (fit == 0) throw new InvalidOperationException("no spot fits the guild hall");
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
        KenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        float ground;   // the town's instance Y is absolute in the base files
        using (var hm0 = Meitou.Data.World.TerrainHeightmap.Open(install))
        {
            Spot = FindSpot(install, hm0, new Vector2(-50979, 2932), Plan(install, db));   // near the Hub (the test save's start)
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
        // Heights: the level wall ring and houses on their own ground (Heights; the spot was chosen so that every piece fits).
        using var hm = Meitou.Data.World.TerrainHeightmap.Open(install);
        var pieces = Plan(install, db);
        var heights = Heights(hm, Spot, pieces).Heights!;
        var plan = pieces.Select((p, i) => (p.Target, p.Offset, heights[i], p.Rotation, p.Name)).ToList();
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
