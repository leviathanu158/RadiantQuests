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
using RadiantQuests.Halls;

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
    static List<HallLayout> Layouts(GameInstall install, GameDatabase db, string kenshiRoot)
    {
        var source = FcsReader.ReadFile(Path.Combine(install.DataDirectory, "newland", "leveldata", "rebirth", "zone.16.37.zone"));
        var origin = new Vector2(-71377.28f, 25375.996f);   // the Waystation's town centre
        var frame = source.Records.First(r => r.StringId == "0-buildinglist").Instances
            .Where(i => i.Target.Length > 0 && (new Vector2(i.Position.X, i.Position.Z) - origin).Length() <= 700).ToList();
        bool IsWall(string target) => db.Find(target) is { } b && (b.Name.Contains("Wall", StringComparison.OrdinalIgnoreCase)
            || b.Name.Contains("Gate", StringComparison.OrdinalIgnoreCase) || b.Bools.GetValueOrDefault("links together"));
        var walls = frame.Where(i => IsWall(i.Target)).ToList();
        List<Vector2> Foot(string target) => HallSites.FootprintOf(db, kenshiRoot, target);

        var compound = new List<HallPiece>();
        foreach (var inst in frame)
        {
            var off = new Vector2(inst.Position.X, inst.Position.Z) - origin;
            string name = inst.Target switch { LHouse => "Adventurers' Guild", StormHouse => "Guild Quartermaster", _ => db.Find(inst.Target)?.Name ?? "" };
            if (IsWall(inst.Target))
                compound.Add(new(inst.Target, off, HallRules.Upright(inst.Rotation), name, HallPieceKind.Wall, Foot(inst.Target),
                    Gate: name.Contains("Gate", StringComparison.OrdinalIgnoreCase)));
            else if (name.Contains("Turret", StringComparison.OrdinalIgnoreCase) && walls.Count > 0)
            {
                var under = walls.OrderBy(w => Vector2.Distance(new Vector2(w.Position.X, w.Position.Z), new Vector2(inst.Position.X, inst.Position.Z))).First();
                compound.Add(new(inst.Target, off, HallRules.Upright(inst.Rotation), name, HallPieceKind.Turret, [Vector2.Zero],
                    OverWall: inst.Position.Y - under.Position.Y));
            }
            else compound.Add(new(inst.Target, off, inst.Rotation, name, HallPieceKind.House, Foot(inst.Target), Nudge: 30, Designed: true));
        }
        // (The shacks stay at the yard spots checked in game: nudged, one went into the wall - his report, 2026-12-01.)
        compound.Add(new(CageShack, new Vector2(-250, -140), Quaternion.Identity, "Guild Cages", HallPieceKind.House, Foot(CageShack), Designed: true));
        compound.Add(new(CageShack, new Vector2(110, -50), Quaternion.Identity, "Guild Barracks", HallPieceKind.House, Foot(CageShack), Designed: true));

        var camp = new List<HallPiece>
        {
            new(LHouse, Vector2.Zero, Quaternion.Identity, "Adventurers' Guild", HallPieceKind.House, Foot(LHouse), Nudge: 120),
            new(StormHouse, new Vector2(300, 40), Quaternion.Identity, "Guild Quartermaster", HallPieceKind.House, Foot(StormHouse), Nudge: 120),
            new(CageShack, new Vector2(-60, 260), Quaternion.Identity, "Guild Cages", HallPieceKind.House, Foot(CageShack), Nudge: 120),
            new(CageShack, new Vector2(240, -220), Quaternion.Identity, "Guild Barracks", HallPieceKind.House, Foot(CageShack), Nudge: 120),
        };
        return [new("Walled compound", true, compound), new("Open camp", false, camp)];
    }

    /// <summary>The records for the data file.</summary>
    public static List<FcsRecord> Records(GameDatabase db)
    {
        var faction = Copy(db, TechHunters, FactionId, "Adventurers' Guild");
        faction.References.Remove("relations");   // neutral to everyone (Tech Hunters' friends and foes are theirs)
        // Its own law (his report, 2026-12-07: stealing at a guild hall gave a United Cities bounty): the Tech Hunters' "legal system" is the
        // United Cities', so crimes against the guild were booked there. The guild books its own bounties now.
        faction.References.Remove("legal system");
        faction.Bools["offers bounties"] = true;

        var secretary = Copy(db, WaystationBar, SecretaryId, "Guild Hall Secretary");
        secretary.Strings["building name"] = "Adventurers' Guild";
        Set(secretary, "faction", FactionId);
        // The guild's own conversation (Talk.cs) on the secretary (the squad leader: SQUAD_TEMPLATE "dialog leader" comes before the character's own).
        Set(secretary, "dialog leader", RadiantQuests.Talk.TalkIds.Package);

        var quartermaster = Copy(db, MechanicalShop, QuartermasterId, "Guild Quartermaster");
        quartermaster.Strings["building name"] = "Guild Quartermaster";
        Set(quartermaster, "faction", FactionId);
        // Guild goods on top of the trading post's general stock (his call, 2026-12-09: keep the general trader, add what adventurers need):
        // bandages and travel gear, travel food, basic arms. Base-game lists only (rebirth.mod is the base game's), so any mod list works and
        // mods that change those lists reach the guild too.
        var vendors = quartermaster.References.TryGetValue("vendors", out var had) ? had.ToList() : [];
        foreach (var (list, weight) in new[] { ("44862-rebirth.mod", 100), ("50980-rebirth.mod", 100), ("2235-gamedata.base", 100) })
            if (db.Find(list) is not null && !vendors.Any(v => v.TargetStringId == list)) vendors.Add(new FcsReference(list, weight, 0, 0));
        quartermaster.References["vendors"] = vendors;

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

        // The outpost (his design, 2026-12-02): the clerk (the secretary's crew and conversation) and two guards, in two small shacks.
        var outClerk = Copy(db, WaystationBar, HallRules.OutpostClerkId, "Guild Outpost Clerk");
        foreach (var (k, v) in secretary.Strings) outClerk.Strings[k] = v;
        foreach (var list in secretary.References.Keys) outClerk.References[list] = [.. secretary.References[list]];
        outClerk.Strings["building name"] = "Guild Outpost";
        outClerk.Strings["layout interior"] = "Residential Small";
        outClerk.Strings["layout exterior"] = "";
        outClerk.References["building"] = [new FcsReference(CageShack, 0, 0, 0)];
        var outGuards = Copy(db, FlotsamGuards, HallRules.OutpostGuardsId, "Guild Outpost Guards");
        foreach (var (k, v) in guards.Strings) outGuards.Strings[k] = v;
        foreach (var list in guards.References.Keys) outGuards.References[list] = [.. guards.References[list]];
        outGuards.Strings["building name"] = "Guild Outpost Barracks";
        outGuards.References["squad"] = [new FcsReference(NinjaGuard, 2, 0, 0)];
        var outpost = Copy(db, Waystation, HallRules.OutpostTownId, "Adventurers' Guild Outpost");
        foreach (var (k, v) in town.Strings) outpost.Strings[k] = v;
        foreach (var (k, v) in town.Bools) outpost.Bools[k] = v;
        foreach (var list in town.References.Keys) outpost.References[list] = [.. town.References[list]];
        outpost.Strings["unexplored name"] = "Adventurers' Guild Outpost";
        outpost.References["residents"] = [new FcsReference(HallRules.OutpostClerkId, 1, 1, 0), new FcsReference(HallRules.OutpostGuardsId, 1, 2, 0)];
        outpost.References.Remove("bar squads");   // a clerk's post, not a bar: no drifters drinking
        // (The hall's lists replaced the Waystation's, but the hall has no "default resident" list, so the outpost kept the Waystation's
        // own - a record of another mod: audit M33. Every style's outpost is made from this one.)
        outpost.References.Remove("default resident");
        return [faction, secretary, quartermaster, cageKeeper, guards, town, outClerk, outGuards, outpost];
    }

    /// <summary>Writes leveldata.level and the zone file into <paramref name="dir"/>.</summary>
    /// <summary>
    /// Writes the halls' plan (halls.json, beside the data file) and prints the halls this install's mod list would get in game
    /// (HallPlacer: the same check the game makes). No level files are shipped: the game makes them (his rule, 2026-12-01).
    /// </summary>
    public static void WritePlan(GameInstall install, GameDatabase db, string dir)
    {
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        // The first hall's setups and the styles' normal halls (his question, 2026-12-02: spots chosen for the styles too).
        var plan = HallSites.Plan(install, db, [.. Layouts(install, db, kenshiRoot), .. HallStyles.SearchLayouts(install, db)]);
        string path = Path.Combine(dir, HallPlan.FileName);
        plan.Save(path);
        Console.WriteLine($"wrote {path}: {plan.Regions.Count} regions, {plan.Regions.Sum(r => r.Spots.Count)} spots");

        // A preview: the halls this install's mod list gets (the game's own check).
        var modded = GameDatabase.Load(LoadOrder.FromInstall(install));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (halls, report) = HallPlacer.Choose(HallPlan.Load(path)!, modded, install, Path.Combine(kenshiRoot, "mods", "RadiantQuests", "leveldata"));
        long ms = watch.ElapsedMilliseconds;
        foreach (var line in report) Console.WriteLine("  in game: " + line);
        Console.WriteLine($"  in game with this mod list: {halls.Count} halls, chosen in {ms} ms");
    }

    /// <summary>The halls and outposts this install's mod list gets in game (the game's own check), printed; nothing written.</summary>
    public static void Preview(GameInstall install, string dir)
    {
        string kenshiRoot = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var modded = GameDatabase.Load(LoadOrder.FromInstall(install));
        var (halls, report) = HallPlacer.Choose(HallPlan.Load(Path.Combine(dir, HallPlan.FileName))!, modded, install,
            Path.Combine(kenshiRoot, "mods", "RadiantQuests", "leveldata"));
        foreach (var line in report) Console.WriteLine("  in game: " + line);
        Console.WriteLine($"  in game with this mod list: {halls.Count} halls and outposts");
        // A map of them over the base game's towns (his check: spread evenly, in spots that make sense): design\halls-map.html.
        string mapPath = Path.GetFullPath(Path.Combine(dir, "..", "design", "halls-map.html"));
        if (Directory.Exists(Path.GetDirectoryName(mapPath)))
        {
            var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(install);
            var towns = level.Towns().Select(t => (At: new System.Numerics.Vector2(t.Position.X, t.Position.Z), Name: modded.Find(t.TownId)?.Name ?? "")).ToList();
            PlanDraw.WorldMap(mapPath, towns, halls.Select(h => (h.Centre, $"{h.Region}: {h.Style} {(h.Outpost ? "outpost" : h.Layout)}", h.Outpost)).ToList());
        }
        if (!Environment.GetCommandLineArgs().Contains("--sticky-test")) return;

        // Sticky halls: again from the picks (all kept, same numbers); then with one hall's spot spoiled (moved into the sea far off).
        var picks = halls.Select(h => h.ToPick()).ToList();
        string Key(HallToWrite h) => $"#{h.Number} {h.Region} {h.Centre.X:0},{h.Centre.Y:0} {h.Layout} {h.TownId}";
        var (again, report2) = HallPlacer.Choose(HallPlan.Load(Path.Combine(dir, HallPlan.FileName))!, modded, install,
            Path.Combine(kenshiRoot, "mods", "RadiantQuests", "leveldata"), picks);
        Console.WriteLine($"  sticky, same list: {again.Count(h => halls.Any(o => Key(o) == Key(h)))} of {halls.Count} identical; "
            + $"{report2.Count(r => r.Contains(" kept at ", StringComparison.Ordinal))} kept");
        var spoiled = picks.Select(p => p.Number == 2 ? p with { Layout = "gone" } : p).ToList();
        var (third, report3) = HallPlacer.Choose(HallPlan.Load(Path.Combine(dir, HallPlan.FileName))!, modded, install,
            Path.Combine(kenshiRoot, "mods", "RadiantQuests", "leveldata"), spoiled);
        foreach (var line in report3.Where(r => !r.Contains(" kept at ", StringComparison.Ordinal))) Console.WriteLine("  sticky, #2 moved: " + line);
        Console.WriteLine($"  sticky, #2 moved: {third.Count(h => halls.Any(o => Key(o) == Key(h)))} of {halls.Count} identical; numbers "
            + string.Join(",", third.Select(h => h.Number).Order()));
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
