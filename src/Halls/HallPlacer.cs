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

/// <summary>A level file a code mod made earlier in the data phase (Meitou's CodeLevelFile, read by reflection: older Meitous have none).</summary>
public sealed record CodeLevel(string Layer, string FileName, byte[] Bytes);

public sealed class HallPlacer
{
    /// <summary>The TOWN type of a nest marker (counted as a nest, not a town that blocks a hall).</summary>
    const int NestMarkerType = 8;

    readonly GameDatabase _db;
    readonly TerrainHeightmap _ground;
    readonly List<(string Name, string? Directory, IReadOnlyList<CodeLevel>? Code)> _layers = [];
    readonly List<Vector2> _towns = [];
    readonly List<Vector2> _nestMarkers = [];
    readonly List<Vector2> _roads = [];
    readonly Dictionary<(int, int), List<Vector2>> _zoneBuildings = [];

    /// <summary>What was decided, for the log.</summary>
    public List<string> Report { get; } = [];

    HallPlacer(GameDatabase db, TerrainHeightmap ground)
    {
        _db = db;
        _ground = ground;
    }

    /// <summary>
    /// The halls for the player's world: the install's level layers (and the level files code mods made before, <see cref="GameDatabase"/>'s
    /// CodeLevels where this Meitou has them (by reflection), <paramref name="codeLevels"/>), its heightmap, weather and regions.
    /// </summary>
    public static (List<HallToWrite> Halls, List<string> Report) Choose(HallPlan plan, GameDatabase db, GameInstall install,
        IReadOnlyList<CodeLevel> codeLevels)
    {
        using var ground = TerrainHeightmap.Open(install);
        var placer = new HallPlacer(db, ground);
        placer.ReadLayers(install, codeLevels);
        var halls = placer.Pick(plan, BiomeMap.Create(db, WeatherAreas.Load(install)), WeatherData.Load(db));
        return (halls, placer.Report);
    }

    /// <summary>Every level layer, in load order (as Meitou lists them), and their town and road lists.</summary>
    void ReadLayers(GameInstall install, IReadOnlyList<CodeLevel> codeLevels)
    {
        string directory = Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory);
        _layers.Add(("", directory, null));
        foreach (var entry in LoadOrder.FromInstall(install).Entries)
        {
            if (entry.Path.Length > 0 && !FcsGameLoader.Opens(entry.Path)) continue;
            string name = Path.GetFileNameWithoutExtension(entry.Name);
            bool core = entry.Path.Length == 0 || LoadOrder.BaseFiles.Contains(entry.Name, StringComparer.OrdinalIgnoreCase);
            var sub = core ? Path.Combine(directory, name) : GameFiles.Resolve(Path.Combine(Path.GetDirectoryName(entry.Path)!, WorldLevelData.ModDirectory));
            if (Directory.Exists(sub)) _layers.Add((name, sub, null));
        }
        foreach (var group in codeLevels.GroupBy(f => f.Layer, StringComparer.OrdinalIgnoreCase))
            _layers.Add((group.Key, null, [.. group]));

        foreach (var layer in _layers)
            if (ReadFile(layer, WorldLevelData.LevelFileName) is { } level) ReadTownsAndRoads(level);
    }

    /// <summary>A layer's level file <paramref name="name"/>, or null when it has none or it can't be read.</summary>
    static FcsFile? ReadFile((string Name, string? Directory, IReadOnlyList<CodeLevel>? Code) layer, string name)
    {
        try
        {
            if (layer.Code is { } code)
                return code.LastOrDefault(f => f.FileName == name) is { } made ? LevelFile.Read(made.Bytes).Data : null;
            var path = GameFiles.Resolve(Path.Combine(layer.Directory!, name));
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
                    else _towns.Add(at);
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

    /// <summary>The halls: regions in plan order, each region's spots in order, the first that passes.</summary>
    List<HallToWrite> Pick(HallPlan plan, BiomeMap map, WeatherData weather)
    {
        var layouts = plan.Layouts.ToDictionary(l => l.Name, StringComparer.Ordinal);
        var halls = new List<HallToWrite>();
        foreach (var region in plan.Regions)
        {
            if (halls.Count >= HallRules.MostHalls) break;
            if (RegionRefusal(region, map, weather) is { } refused)
            {
                Report.Add($"{region.Name}: no hall ({refused})");
                continue;
            }
            var reasons = new Dictionary<string, int>();
            HallToWrite? chosen = null;
            foreach (var spot in region.Spots)
            {
                if (!layouts.TryGetValue(spot.Layout, out var layout)) continue;
                var (reason, placed) = Try(spot, layout, halls);
                if (reason is not null)
                {
                    reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                    continue;
                }
                chosen = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(spot.X, spot.Z), placed!);
                Report.Add($"{region.Name}: {spot.Layout} at {spot.X:0},{spot.Z:0}");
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
        return halls;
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
        if (BuildingNear(at)) return ("another building in the way", null);
        var roads = _roads.Where(r => Vector2.DistanceSquared(r, at) < 1500f * 1500f).ToList();
        var (placed, why, _) = HallRules.Fit((x, z) => _ground.BuildingGroundAt(x, z), at, layout, spot.Yaw, roads);
        return placed is null ? (why, null) : (null, placed);
    }

    /// <summary>Whether any level building of any layer stands within <see cref="HallRules.BuildingClearance"/> of <paramref name="at"/>.</summary>
    bool BuildingNear(Vector2 at)
    {
        float r = HallRules.BuildingClearance;
        var zones = new HashSet<(int, int)>();
        foreach (var dx in new[] { -r, 0, r })
            foreach (var dz in new[] { -r, 0, r })
                zones.Add(HallLevelFiles.ZoneOf(at + new Vector2(dx, dz)));
        return zones.Any(z => BuildingsIn(z).Any(b => Vector2.DistanceSquared(b, at) < r * r));
    }
}
