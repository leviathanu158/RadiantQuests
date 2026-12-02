// Radiant Quests data file maker: the guild halls' candidate spots. GPLv3 or later.
// His rules (2026-12-01): halls are placed in game from the player's own world and mod list (src\Halls\HallPlacer); this tool only finds,
// per region, the best candidate spots on the base game's map (every one fits there: walls on a level ring, houses on flat enough ground,
// clear of roads), using the same rules (src\Halls\HallRules), and writes them with the setups to halls.json. Offline, at build time only.
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using RadiantQuests.Halls;

static class HallSites
{
    /// <summary>A hall's centre this far from a road at least (not on it), and how far out from a road candidates are tried.</summary>
    static readonly float[] RoadOffsets = [600, 1000, 1500];

    /// <summary>A region needs this many land cells (of 4608 x 4608) to get a hall: smaller ones (islands, single valleys) share a neighbour's.</summary>
    const int MinLandCells = 6;

    /// <summary>The most candidate spots kept per region, and how far apart they must be (so a spoiled area still leaves others).</summary>
    const int SpotsPerRegion = 10;
    const float SpotSpacing = 3000;

    /// <summary>The plan: every region with land (busiest first, by road points), each with its best spots on the base game's map.</summary>
    public static HallPlan Plan(GameInstall install, GameDatabase db, List<HallLayout> layouts)
    {
        var level = WorldLevelData.LoadBaseGame(install);
        var map = BiomeMap.Create(db, WeatherAreas.Load(install));
        using var hm = TerrainHeightmap.Open(install);
        var towns = level.Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).ToList();
        var roads = level.Roads().ToList();
        var roadPoints = roads.SelectMany(r => r.Points).Select(p => new Vector2(p.X, p.Z)).ToList();
        var weather = WeatherData.Load(db);

        int GroupAt(Vector2 p) { var (cx, cz) = WeatherAreas.CellOf(p.X, p.Y); return map.GroupOf(cx, cz); }
        float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var r in roadPoints) { float d = Vector2.DistanceSquared(r, p); if (d < best) best = d; }
            return MathF.Sqrt(best);
        }

        var land = new Dictionary<int, List<Vector2>>();
        for (int z = 0; z < WeatherAreas.Cells; z++)
            for (int x = 0; x < WeatherAreas.Cells; x++)
            {
                int g = map.GroupOf(x, z);
                if (g < 0 || map.Groups[g].Name.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;
                var centre = new Vector2((x - WeatherAreas.Cells / 2 + 0.5f) * 4608, (z - WeatherAreas.Cells / 2 + 0.5f) * 4608);
                if (hm.BuildingGroundAt(centre.X, centre.Y) <= HallRules.Water) continue;
                (land.TryGetValue(g, out var l) ? l : land[g] = []).Add(centre);
            }
        var roadCount = new Dictionary<int, int>();
        foreach (var r in roadPoints) { int rg = GroupAt(r); if (rg >= 0) roadCount[rg] = roadCount.GetValueOrDefault(rg) + 1; }

        var regions = new List<HallRegion>();
        foreach (var (g, cells) in land.OrderByDescending(kv => roadCount.GetValueOrDefault(kv.Key)).ThenByDescending(kv => kv.Value.Count)
            .ThenBy(kv => map.Groups[kv.Key].Id, StringComparer.Ordinal))
        {
            string name = map.Groups[g].Name.Trim();
            if (cells.Count < MinLandCells) continue;
            if (!HallRules.WeatherAllows(weather, map.Groups[g].Id)) { Console.WriteLine($"  {name}: harmful weather in the base game: no spots"); continue; }

            // Candidate centres: beside the region's roads (both sides, a few distances out), then a grid over its land.
            var candidates = new List<Vector2>();
            foreach (var road in roads)
                for (int i = 0; i + 1 < road.Points.Count; i += 3)
                {
                    var a = new Vector2(road.Points[i].X, road.Points[i].Z);
                    var b = new Vector2(road.Points[i + 1].X, road.Points[i + 1].Z);
                    if (Vector2.DistanceSquared(a, b) < 1 || GroupAt(a) != g) continue;
                    var side = Vector2.Normalize(new Vector2(b.Y - a.Y, a.X - b.X));
                    foreach (float d in RoadOffsets) { candidates.Add(a + side * d); candidates.Add(a - side * d); }
                }
            foreach (var c in cells)
                for (float dx = -1536; dx <= 1536; dx += 1536)
                    for (float dz = -1536; dz <= 1536; dz += 1536)
                        candidates.Add(c + new Vector2(dx, dz));

            var fits = new List<(HallSpot Spot, float Score)>();
            foreach (var p in candidates)
            {
                if (GroupAt(p) != g || towns.Any(t => Vector2.Distance(t, p) < HallRules.TownClearance)) continue;
                float roadDistance = RoadDistance(p);
                if (roadDistance < RoadOffsets[0] - 100) continue;
                var nearRoads = roadPoints.Where(r => Vector2.DistanceSquared(r, p) < 1500f * 1500f).ToList();
                foreach (var layout in layouts)
                {
                    (HallSpot Spot, float Score)? best = null;
                    for (int yaw = 0; yaw < 360; yaw += 45)
                    {
                        var (placed, _, worst) = HallRules.Fit((x, z) => hm.BuildingGroundAt(x, z), p, layout, yaw, nearRoads);
                        if (placed is null) continue;
                        // Walled first, then near a road, then the walls nearest their ground.
                        float score = (layout.Walled ? 0 : 1000) + MathF.Min(roadDistance, 20000) / 20 + worst;
                        if (best is null || score < best.Value.Score) best = (new HallSpot(p.X, p.Y, yaw, layout.Name, roadDistance), score);
                    }
                    if (best is { } b) fits.Add(b);
                }
            }

            var spots = new List<HallSpot>();
            foreach (var (spot, _) in fits.OrderBy(f => f.Score).ThenBy(f => f.Spot.X).ThenBy(f => f.Spot.Z))
            {
                if (spots.Count >= SpotsPerRegion) break;
                if (spots.Any(s => Vector2.Distance(s.Centre, spot.Centre) < SpotSpacing)) continue;
                spots.Add(spot);
            }
            Console.WriteLine($"  {name}: {spots.Count} spots ({fits.Count} fits of {candidates.Count} candidates)"
                + (spots.Count > 0 ? $", best {spots[0].Layout} at {spots[0].X:0},{spots[0].Z:0}" : ""));
            if (spots.Count > 0) regions.Add(new HallRegion(map.Groups[g].Id, name, spots));
        }
        return new HallPlan(layouts, regions);
    }

    /// <summary>A model's footprint corners and mid-points in its own frame (X and Z of its bounds), from the building's meshes: its own,
    /// else a part's, else its wall master's; a 60-unit square when none can be read.</summary>
    public static List<Vector2> FootprintOf(GameDatabase db, string kenshiRoot, string target)
    {
        var b = db.Find(target);
        if (b is not null)
        {
            var records = new List<GameRecord> { b };
            foreach (var list in new[] { "parts", "wall master", "snaps to" })
                records.AddRange(b.GetReferences(list).Select(g => db.Find(g.TargetStringId)).Where(r => r is not null)!);
            foreach (var r in records)
                foreach (var f in r.Filenames.Values.Where(v => v.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)))
                {
                    string path = Path.Combine(kenshiRoot, f.Replace('/', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar));
                    if (!Meitou.Data.Ogre.OgreMeshReader.TryReadBounds(path, out var bb)) continue;
                    float x0 = bb.Min.X, x1 = bb.Max.X, z0 = bb.Min.Z, z1 = bb.Max.Z, xm = (x0 + x1) / 2, zm = (z0 + z1) / 2;
                    return [new(x0, z0), new(x0, zm), new(x0, z1), new(xm, z0), new(xm, zm), new(xm, z1), new(x1, z0), new(x1, zm), new(x1, z1)];
                }
        }
        return [new(-30, -30), new(-30, 30), new(30, -30), new(30, 30), Vector2.Zero];
    }
}
