// Radiant Quests for Meitou. GPLv3 or later.
// Places the guild halls when the game data is read (his rule, 2026-12-01: from the player's own world and mod list, never fixed in advance;
// "don't spawn the hall if x, find another place"). Walks the plan's regions in order (busiest first) and each region's candidate spots in order
// (best first), and keeps the first spot that passes every check, until MostHalls are placed:
//   - the region: its weather (HallRules.WeatherAllows, the player's weather data, so a weather mod's gas counts) and its nests per cell;
//   - the spot: HallSpacing from the halls placed, TownClearance from every town of every level layer (other mods' included), no other
//     building within BuildingClearance, and the setup still fits the ground (the player's heightmap: a map mod's changed land counts).
// Reads only the level files it needs (every layer's town and road lists; the zone files round the spots it tries), so it is quick. The same
// data and mod list give the same halls on every machine (no randomness, a fixed order).
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;

namespace RadiantQuests.Halls;

public sealed class HallPlacer
{
    /// <summary>The TOWN type of a nest marker (counted as a nest, not a town that blocks a hall).</summary>
    const int NestMarkerType = 8;

    readonly GameDatabase _db;
    readonly TerrainHeightmap _ground;
    readonly List<(string Name, string Directory)> _layers = [];
    readonly List<Vector2> _towns = [];
    /// <summary>Every town's place and faction (its TOWN record's), for the styles' votes.</summary>
    readonly List<(Vector2 At, string Faction)> _townFactions = [];
    readonly List<Vector2> _nestMarkers = [];
    readonly List<Vector2> _roads = [];
    readonly Dictionary<(int, int), List<Vector2>> _zoneBuildings = [];

    /// <summary>The last spot's style votes (for the log).</summary>
    string LastVotes = "";

    /// <summary>What was decided, for the log.</summary>
    public List<string> Report { get; } = [];

    HallPlacer(GameDatabase db, TerrainHeightmap ground)
    {
        _db = db;
        _ground = ground;
    }

    /// <summary>
    /// The halls for the player's world: the install's level layers (all but <paramref name="ownLevels"/>, the folder this mod writes its
    /// halls into, so last time's halls never block this time's), its heightmap, weather and regions.
    /// </summary>
    public static (List<HallToWrite> Halls, List<string> Report) Choose(HallPlan plan, GameDatabase db, GameInstall install, string ownLevels)
    {
        using var ground = TerrainHeightmap.Open(install);
        var placer = new HallPlacer(db, ground);
        placer.ReadLayers(install, ownLevels);
        var halls = placer.Pick(plan, BiomeMap.Create(db, WeatherAreas.Load(install)), WeatherData.Load(db));
        return (halls, placer.Report);
    }

    /// <summary>Every level layer, in load order (as Meitou lists them), and their town and road lists.</summary>
    void ReadLayers(GameInstall install, string ownLevels)
    {
        string directory = Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory);
        string own = Path.GetFullPath(ownLevels).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _layers.Add(("", directory));
        foreach (var entry in LoadOrder.FromInstall(install).Entries)
        {
            if (entry.Path.Length > 0 && !FcsGameLoader.Opens(entry.Path)) continue;
            string name = Path.GetFileNameWithoutExtension(entry.Name);
            bool core = entry.Path.Length == 0 || LoadOrder.BaseFiles.Contains(entry.Name, StringComparer.OrdinalIgnoreCase);
            var sub = core ? Path.Combine(directory, name) : GameFiles.Resolve(Path.Combine(Path.GetDirectoryName(entry.Path)!, WorldLevelData.ModDirectory));
            if (Directory.Exists(sub) && !string.Equals(Path.GetFullPath(sub).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), own, StringComparison.OrdinalIgnoreCase))
                _layers.Add((name, sub));
        }

        foreach (var layer in _layers)
            if (ReadFile(layer, WorldLevelData.LevelFileName) is { } level) ReadTownsAndRoads(level);
    }

    /// <summary>A layer's level file <paramref name="name"/>, or null when it has none or it can't be read.</summary>
    static FcsFile? ReadFile((string Name, string Directory) layer, string name)
    {
        try
        {
            var path = GameFiles.Resolve(Path.Combine(layer.Directory, name));
            return File.Exists(path) ? LevelFile.ReadFile(path).Data : null;
        }
        catch (Exception e) when (e is FcsFormatException or EndOfStreamException or InvalidDataException or IOException)
        {
            return null;   // a file the game's reader refuses too
        }
    }

    /// <summary>The towns (nest markers apart) and road points of one level file.</summary>
    void ReadTownsAndRoads(FcsFile level)
    {
        foreach (var record in level.Records)
        {
            if (record.RecordType == FcsRecordType.GamestateTownInstanceList)
            {
                foreach (var town in record.Instances.Where(i => i.Target.Length > 0))
                {
                    var at = new Vector2(town.Position.X, town.Position.Z);
                    if (_db.Find(town.Target) is { } t && t.Ints.TryGetValue("type", out var type) && type == NestMarkerType) _nestMarkers.Add(at);
                    else
                    {
                        _towns.Add(at);
                        if (_db.Find(town.Target)?.GetReferences("faction").FirstOrDefault().TargetStringId is { Length: > 0 } f) _townFactions.Add((at, f));
                    }
                }
            }
            else if (record.RecordType == FcsRecordType.Road)
            {
                foreach (var point in record.Instances) _roads.Add(new Vector2(point.Position.X, point.Position.Z));
            }
        }
    }

    /// <summary>The buildings placed in a zone by every layer (positions), read once.</summary>
    List<Vector2> BuildingsIn((int X, int Z) zone)
    {
        if (_zoneBuildings.TryGetValue(zone, out var known)) return known;
        var found = new List<Vector2>();
        string name = $"zone.{zone.X}.{zone.Z}.zone";
        foreach (var layer in _layers)
        {
            if (ReadFile(layer, name) is not { } file) continue;
            foreach (var list in file.Records.Where(r => r.RecordType == FcsRecordType.InstanceCollection && r.StringId == "0-buildinglist"))
                foreach (var b in list.Instances.Where(i => i.Target.Length > 0 && i.Position.Y > -1000))
                    found.Add(new Vector2(b.Position.X, b.Position.Z));
        }
        _zoneBuildings[zone] = found;
        return found;
    }

    /// <summary>
    /// The halls: regions in plan order, each region's spots in order, the first that passes. Each spot tries the styles its towns vote for
    /// (his design, 2026-12-02: halls that look like their region), a style already used MostSameStyle times last; the first BigHalls halls
    /// (the busiest regions) are big. A style's own setups are tried at every turn, the plan's setup of the spot at its own.
    /// </summary>
    List<HallToWrite> Pick(HallPlan plan, BiomeMap map, WeatherData weather)
    {
        var layouts = plan.Layouts.ToDictionary(l => l.Name, StringComparer.Ordinal);
        var styles = plan.Styles is { Count: > 0 } st ? st
            : [new HallStyle("Traders", HallRules.HallTownId, HallRules.HallTownId, ["Walled compound", "Open camp"], HallRules.OutpostTownId, HallRules.OutpostLayout)];
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        var halls = new List<HallToWrite>();
        foreach (var region in plan.Regions)
        {
            if (halls.Count >= HallRules.MostHalls) break;
            if (RegionRefusal(region, map, weather) is { } refused)
            {
                Report.Add($"{region.Name}: no hall ({refused})");
                continue;
            }
            bool big = halls.Count < HallRules.BigHalls;
            var reasons = new Dictionary<string, int>();
            HallToWrite? chosen = null;
            string chosenName = "";
            foreach (var spot in region.Spots)
            {
                foreach (var style in StylesFor(plan, styles, spot.Centre, used, region.Id))
                {
                    // A big hall tries its style's big camp first, then its other setups (in a setup without room for more, the big town's
                    // second barracks crew simply finds no house); a normal hall never takes a big setup.
                    // (The walled compound first whatever the size: walls are the nicer look where they fit.)
                    var names = style.Layouts.Where(n => n == "Walled compound")
                        .Concat(style.Layouts.Where(n => n != "Walled compound" && IsBig(n) == big))
                        .Concat(big ? style.Layouts.Where(n => n != "Walled compound" && !IsBig(n)) : Enumerable.Empty<string>());
                    foreach (var name in names)
                    {
                        if (!layouts.TryGetValue(name, out var layout)) continue;
                        string town = big ? style.BigTownId : style.TownId;
                        // The plan's own setup of the spot at its own turn (found offline); the first style's other plan setup not here (its
                        // spots are the other setup's); a style's own setups at every turn.
                        int[] turns = name == spot.Layout ? [spot.Yaw]
                            : name is "Walled compound" or "Open camp" ? []
                            : [.. Enumerable.Range(0, 8).Select(i => (spot.Yaw + i * 45) % 360)];
                        foreach (int yaw in turns)
                        {
                            var (reason, placed) = Try(spot with { Yaw = yaw }, layout, halls);
                            if (reason is not null) { reasons[reason] = reasons.GetValueOrDefault(reason) + 1; continue; }
                            chosen = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(spot.X, spot.Z), placed!, town);
                            chosenName = $"{style.Name} style, {name}{(big ? ", big" : "")} [votes: {LastVotes}]";
                            used[style.Name] = used.GetValueOrDefault(style.Name) + 1;
                            break;
                        }
                        if (chosen is not null) break;
                    }
                    if (chosen is not null) break;
                }
                if (chosen is null) continue;
                Report.Add($"{region.Name}: {chosenName} at {spot.X:0},{spot.Z:0}"
                    + (reasons.Count > 0 ? $" (passed over: {string.Join(", ", reasons.Select(r => $"{r.Key} {r.Value}"))})" : ""));
                break;
            }
            if (chosen is null)
            {
                if (reasons.Count > 0 && !reasons.Keys.All(k => k == "near another hall"))
                    Report.Add($"{region.Name}: no hall ({string.Join(", ", reasons.Select(r => $"{r.Key} {r.Value}"))})");
                continue;
            }
            halls.Add(chosen);
        }
        PickOutposts(plan, map, weather, layouts, styles, halls);
        return halls;
    }

    /// <summary>A big hall's setup (its name says so).</summary>
    static bool IsBig(string layout) => layout.EndsWith(" big hall", StringComparison.Ordinal);

    /// <summary>
    /// The styles to try at a spot: by the votes of the towns within StyleReach (their faction's style, nearer towns weigh more), the first
    /// style (the fallback) after the voted ones, every style used MostSameStyle times or more after the rest (his rule: few repeats).
    /// </summary>
    IEnumerable<HallStyle> StylesFor(HallPlan plan, List<HallStyle> styles, Vector2 at, Dictionary<string, int> used, string regionId)
    {
        // The nearest towns decide (the 6 nearest with a known style, nearer weighing far more), so a hall looks like the place it stands in.
        var votes = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (d, name) in _townFactions.Select(t => (D: Vector2.Distance(t.At, at), Name: plan.FactionStyles?.GetValueOrDefault(t.Faction)))
                     .Where(t => t.D <= HallRules.StyleReach && t.Name is not null).OrderBy(t => t.D).Take(6))
            votes[name!] = votes.GetValueOrDefault(name!) + 1 / (1 + (d / 8000) * (d / 8000));
        // The region's own style (what most of its towns are built from) above the towns' votes.
        if (plan.RegionStyles?.GetValueOrDefault(regionId) is { } regional) votes[regional] = votes.GetValueOrDefault(regional) + 10;
        LastVotes = string.Join(" ", votes.OrderByDescending(v => v.Value).Select(v => $"{v.Key} {v.Value:0.00}"));
        return styles.Select((s, i) => (Style: s, Order: i))
            .OrderBy(x => used.GetValueOrDefault(x.Style.Name) >= HallRules.MostSameStyle ? 1 : 0)
            .ThenByDescending(x => votes.GetValueOrDefault(x.Style.Name))
            .ThenBy(x => x.Order)
            .Select(x => x.Style)
            .ToList();
    }

    /// <summary>
    /// The outposts (his design, 2026-12-02: fill the gaps, as many as the halls for now, at least four looks): regions in plan order (busiest
    /// first) whose spots lie OutpostGap from every hall and outpost, each region's spots in order; the look of the style the towns round it
    /// vote for (a look used MostSameStyle times last), every turn of 45 degrees; the first that fits.
    /// </summary>
    void PickOutposts(HallPlan plan, BiomeMap map, WeatherData weather, Dictionary<string, HallLayout> layouts, List<HallStyle> styles,
        List<HallToWrite> halls)
    {
        int placed = 0;
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var region in plan.Regions)
        {
            if (placed >= HallRules.MostOutposts) break;
            if (RegionRefusal(region, map, weather) is not null) continue;
            HallToWrite? chosen = null;
            string look = "";
            foreach (var spot in region.Spots)
            {
                if (halls.Any(h => Vector2.Distance(h.Centre, spot.Centre) < HallRules.OutpostGap)) continue;
                foreach (var style in StylesFor(plan, styles, spot.Centre, used, region.Id))
                {
                    if (!layouts.TryGetValue(style.OutpostLayout, out var layout)) continue;
                    for (int turn = 0; turn < 360 && chosen is null; turn += 45)
                    {
                        var (reason, pieces) = TryOutpost(spot with { Yaw = (spot.Yaw + turn) % 360 }, layout);
                        if (reason is not null) continue;
                        chosen = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(spot.X, spot.Z), pieces!, style.OutpostTownId);
                        look = style.Name;
                    }
                    if (chosen is not null) break;
                }
                if (chosen is not null) break;
            }
            if (chosen is null) continue;
            halls.Add(chosen);
            used[look] = used.GetValueOrDefault(look) + 1;
            placed++;
            Report.Add($"{region.Name}: {look} outpost at {chosen.Centre.X:0},{chosen.Centre.Y:0}");
        }
    }

    /// <summary>An outpost at a spot: its placed pieces, or why not (a town near, a building in the way, the ground).</summary>
    (string? Reason, List<PlacedPiece>? Placed) TryOutpost(HallSpot spot, HallLayout layout)
    {
        var at = spot.Centre;
        if (_towns.Any(t => Vector2.Distance(t, at) < HallRules.TownClearance)) return ("a town near", null);
        if (BuildingNear(at, HallRules.ClearanceOf(layout))) return ("another building in the way", null);
        var roads = _roads.Where(r => Vector2.DistanceSquared(r, at) < 1500f * 1500f).ToList();
        var (placed, why, _) = HallRules.Fit((x, z) => _ground.BuildingGroundAt(x, z), at, layout, spot.Yaw, roads);
        return placed is null ? (why, null) : (null, placed);
    }

    /// <summary>Why a region gets no hall (harmful weather, overrun), or null.</summary>
    string? RegionRefusal(HallRegion region, BiomeMap map, WeatherData weather)
    {
        int g = -1;
        for (int i = 0; i < map.Groups.Count; i++)
            if (map.Groups[i].Id == region.Id) g = i;
        if (!HallRules.WeatherAllows(weather, region.Id)) return "harmful weather";
        if (g < 0) return null;

        int cells = 0;
        for (int z = 0; z < WeatherAreas.Cells; z++)
            for (int x = 0; x < WeatherAreas.Cells; x++)
                if (map.GroupOf(x, z) == g) cells++;
        int markers = _nestMarkers.Count(m => { var (cx, cz) = WeatherAreas.CellOf(m.X, m.Y); return map.GroupOf(cx, cz) == g; });
        double perCell = (map.Groups[g].NumNests + markers) / (double)Math.Max(1, cells);
        return perCell > HallRules.MostNestsPerCell ? $"overrun, {perCell:0.00} nests a cell" : null;
    }

    /// <summary>A spot's placed pieces, or why it won't do (near a hall or town, another building in the way, the ground).</summary>
    (string? Reason, List<PlacedPiece>? Placed) Try(HallSpot spot, HallLayout layout, List<HallToWrite> halls)
    {
        var at = spot.Centre;
        if (halls.Any(h => Vector2.Distance(h.Centre, at) < HallRules.HallSpacing)) return ("near another hall", null);
        if (_towns.Any(t => Vector2.Distance(t, at) < HallRules.TownClearance)) return ("a town near", null);
        if (BuildingNear(at, HallRules.ClearanceOf(layout))) return ("another building in the way", null);
        var roads = _roads.Where(r => Vector2.DistanceSquared(r, at) < 1500f * 1500f).ToList();
        var (placed, why, _) = HallRules.Fit((x, z) => _ground.BuildingGroundAt(x, z), at, layout, spot.Yaw, roads);
        return placed is null ? (why, null) : (null, placed);
    }

    /// <summary>Whether any level building of any layer stands within <paramref name="r"/> of <paramref name="at"/> (HallRules.ClearanceOf).</summary>
    bool BuildingNear(Vector2 at, float r)
    {
        var zones = new HashSet<(int, int)>();
        foreach (var dx in new[] { -r, 0, r })
            foreach (var dz in new[] { -r, 0, r })
                zones.Add(HallLevelFiles.ZoneOf(at + new Vector2(dx, dz)));
        return zones.Any(z => BuildingsIn(z).Any(b => Vector2.DistanceSquared(b, at) < r * r));
    }
}
