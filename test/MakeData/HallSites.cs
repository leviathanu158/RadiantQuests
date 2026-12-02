// Radiant Quests data file maker: where the guild halls stand. GPLv3 or later.
// His rules (2026-12-01): one hall per region (Kenshi's BIOME_GROUPs), near a road when it can be, never too close to another hall or a town;
// walls robust on uneven ground (a level ring, every piece in the ground); nothing floats or clips; several setups so rough land still gets
// a hall. Everything here runs offline over the BASE GAME's map (heightmap, level placements, roads, region map): the halls are written as
// ordinary level data. Map mods that change the land are a runtime matter (the mod checks each hall when it loads; later).
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;

static class HallSites
{
    /// <summary>The least distance between two halls (his rule: not too close to each other) and the most halls (his rule, 2026-12-01: "only
    /// like 8-10"): with the spacing, about that many fit across the map.</summary>
    public const float HallSpacing = 42000;
    public const int MostHalls = 15;   // (he first said 8-10, then 15; a guild HQ comes later on top)

    /// <summary>The least distance from a hall's centre to any placed town (theirs: buildings belong to the nearest town by position).</summary>
    const float TownClearance = 3000;

    /// <summary>A hall's centre this far from a road at least (not on it), and how far out from a road candidates are tried.</summary>
    static readonly float[] RoadOffsets = [600, 1000, 1500];

    /// <summary>
    /// The most of the time a region's weather may be harmful (his rule, 2026-12-01: "there cannot be a guild hall in the fog, the fog kills
    /// people over time"): acid rain, burning, strikes. Poison gas: never. Measured over the base game and his mods: gas regions are gassed
    /// all the time; acid regions 6-50%; a weather mod's lightning 2-9% almost everywhere (allowed, like Kenshi's occasional storms); Venge's
    /// beams 98%. Read from the weather data, so modded weather counts the same way (and the mod checks it again in game).
    /// </summary>
    public const double MostHarmfulWeather = 0.10;

    /// <summary>Strikes (a weather's local effects such as lightning bolts) count only when nearly constant (his rule: "lightning is only an
    /// issue in some places where it strikes consistently"): Venge's beams 98% of the time; a weather mod's storms 2-9%.</summary>
    public const double MostStrikes = 0.5;

    /// <summary>
    /// How much of the time a region's weather harms people (acid, burning, gas weathers; any gas at all: 1) and how much of the time it
    /// strikes (harmful local effects only, such as lightning), from its seasons' weathers by weight and length.
    /// </summary>
    public static (double Harmful, double Strikes) HarmfulShare(WeatherData weather, string regionId)
    {
        var region = weather.Regions.FirstOrDefault(r => r.StringId == regionId);
        if (region is null) return (0, 0);
        static bool Harms(WeatherAffecting a) => a is WeatherAffecting.Acid or WeatherAffecting.Burning or WeatherAffecting.Gas;
        double harmful = 0, strikes = 0, total = 0;
        foreach (var rs in region.Seasons)
        {
            double all = rs.Season.Weathers.Sum(x => x.Weight * (x.MinMinutes + x.MaxMinutes) / 2.0);
            if (all <= 0 || rs.Share <= 0) continue;
            total += rs.Share;
            foreach (var x in rs.Season.Weathers)
            {
                var w = x.Weather;
                if (w.AffectType == WeatherAffecting.Gas || w.Effects.Any(e => e.Effect.AffectType == WeatherAffecting.Gas)) return (1, 0);
                double share = rs.Share * x.Weight * (x.MinMinutes + x.MaxMinutes) / 2.0 / all;
                if (Harms(w.AffectType)) harmful += share;
                else if (w.Effects.Any(e => Harms(e.Effect.AffectType))) strikes += share;
            }
        }
        return total > 0 ? (harmful / total, strikes / total) : (0, 0);
    }

    /// <summary>
    /// The most nests a region may hold per map cell (its BIOME_GROUP "num nests" plus the fixed nest markers placed in it, over its cells):
    /// his rule, 2026-12-01, leave out places overrun by hostiles (a hall there would be under constant attack). Measured: most regions
    /// 0.3-0.4; Fog Islands 0.82, Raptor Island 0.86, Arach 1.0, Unwanted Zone / Go Around 1.1-1.3, Watcher's Rim 2.7.
    /// </summary>
    public const double MostNestsPerCell = 0.6;

    /// <summary>A region needs this many land cells (of 4608 x 4608) to get a hall: smaller ones (islands, single valleys) share a neighbour's.</summary>
    const int MinLandCells = 6;

    const float WallSink = 8, WallLift = 30;   // see GuildHall: a wall piece at most 8 below its ground, at most 30 above (keeps ~19 buried)
    const float GateStep = 8;                  // the ring at most this far from the ground under the gate
    const float HouseRise = 60;                // Kenshi's own houses stand on a median 41-47 of ground rise, three in four on up to 66-71

    public enum Kind { Wall, Turret, House }

    /// <summary>A piece of a setup: what, where round the centre, how turned, its footprint points round its own placement point (in its own
    /// frame), how far it may be nudged, and for a turret its height over its wall.</summary>
    public sealed record Piece(string Target, Vector2 Offset, Quaternion Rotation, string Name, Kind Kind, List<Vector2> Footprint,
        float Nudge = 0, float OverWall = 0, bool Gate = false, bool Designed = false);
    // (Designed: a house at the spot Kenshi's own layout gives it: its spacing from the others is known good, so only a nudged one is checked.)

    /// <summary>A hall setup: its pieces round the centre; walled ones are preferred where they fit.</summary>
    public sealed record Layout(string Name, bool Walled, List<Piece> Pieces);

    /// <summary>A placed piece: its world position (X, Z), height above its ground, turn.</summary>
    public sealed record Placed(string Target, Vector2 At, float Y, Quaternion Rotation, string Name);

    /// <summary>A chosen hall.</summary>
    public sealed record Hall(string Region, Vector2 Centre, string Layout, int Yaw, float Worst, float RoadDistance, List<Placed> Pieces);

    /// <summary>Chooses the halls over the whole map.</summary>
    public static List<Hall> Choose(GameInstall install, GameDatabase db, List<Layout> layouts)
    {
        var level = WorldLevelData.LoadBaseGame(install);
        var map = BiomeMap.Create(db, WeatherAreas.Load(install));
        using var hm = TerrainHeightmap.Open(install);
        var towns = level.Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).ToList();
        var roads = level.Roads().ToList();
        var roadPoints = roads.SelectMany(r => r.Points).Select(p => new Vector2(p.X, p.Z)).ToList();

        int GroupAt(Vector2 p) { var (cx, cz) = WeatherAreas.CellOf(p.X, p.Y); return map.GroupOf(cx, cz); }
        float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var r in roadPoints) { float d = Vector2.DistanceSquared(r, p); if (d < best) best = d; }
            return MathF.Sqrt(best);
        }

        // Busiest regions first (most road: where people travel), so the few halls stand where they are used; spacing keeps them apart.
        var land = new Dictionary<int, List<Vector2>>();
        for (int z = 0; z < WeatherAreas.Cells; z++)
            for (int x = 0; x < WeatherAreas.Cells; x++)
            {
                int g = map.GroupOf(x, z);
                if (g < 0 || map.Groups[g].Name.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;
                var centre = new Vector2((x - WeatherAreas.Cells / 2 + 0.5f) * 4608, (z - WeatherAreas.Cells / 2 + 0.5f) * 4608);
                if (hm.BuildingGroundAt(centre.X, centre.Y) <= 100.5f) continue;
                (land.TryGetValue(g, out var l) ? l : land[g] = []).Add(centre);
            }

        // Weather from the base game AND the installed mod list (a region harmful in either gets no hall: his Fog Islands are gassed by a mod);
        // the mod checks each hall against the player's own weather again in game.
        var weather = WeatherData.Load(db);
        WeatherData? modded = null;
        BiomeMap? moddedMap = null;
        try
        {
            var moddedDb = GameDatabase.Load(LoadOrder.FromInstall(install));
            modded = WeatherData.Load(moddedDb);
            moddedMap = BiomeMap.Create(moddedDb, WeatherAreas.Load(install));
        }
        catch { }
        // Nests per cell, base game and installed mods (the larger).
        var cellCount = new Dictionary<int, int>();
        for (int z = 0; z < WeatherAreas.Cells; z++)
            for (int x = 0; x < WeatherAreas.Cells; x++) { int cg = map.GroupOf(x, z); if (cg >= 0) cellCount[cg] = cellCount.GetValueOrDefault(cg) + 1; }
        var markers = new Dictionary<int, int>();
        foreach (var t in level.Towns())
            if (db.Find(t.TownId) is { } tr && tr.Ints.TryGetValue("type", out var ty) && ty == 8 && GroupAt(new Vector2(t.Position.X, t.Position.Z)) is var mg && mg >= 0)
                markers[mg] = markers.GetValueOrDefault(mg) + 1;
        double NestsPerCell(int g)
        {
            int nests = map.Groups[g].NumNests;
            if (moddedMap?.Groups.FirstOrDefault(x => x.Id == map.Groups[g].Id) is { } mgr) nests = Math.Max(nests, mgr.NumNests);
            return (nests + markers.GetValueOrDefault(g)) / (double)Math.Max(1, cellCount.GetValueOrDefault(g));
        }
        var halls = new List<Hall>();
        var roadCount = new Dictionary<int, int>();
        foreach (var r in roadPoints) { int rg = GroupAt(r); if (rg >= 0) roadCount[rg] = roadCount.GetValueOrDefault(rg) + 1; }
        foreach (var (g, cells) in land.OrderByDescending(kv => roadCount.GetValueOrDefault(kv.Key)).ThenByDescending(kv => kv.Value.Count)
            .ThenBy(kv => map.Groups[kv.Key].Id, StringComparer.Ordinal))
        {
            if (halls.Count >= MostHalls) break;
            string name = map.Groups[g].Name.Trim();
            if (cells.Count < MinLandCells) continue;
            double nestsPerCell = NestsPerCell(g);
            if (nestsPerCell > MostNestsPerCell) { Console.WriteLine($"  {name}: overrun ({nestsPerCell:0.00} nests a cell): no hall"); continue; }
            var (harm, strikes) = HarmfulShare(weather, map.Groups[g].Id);
            if (modded is not null) { var (mh, ms) = HarmfulShare(modded, map.Groups[g].Id); harm = Math.Max(harm, mh); strikes = Math.Max(strikes, ms); }
            if (harm > MostHarmfulWeather || strikes > MostStrikes)
            {
                Console.WriteLine($"  {name}: harmful weather {harm:P0} of the time, strikes {strikes:P0}: no hall");
                continue;
            }
            if (cells.All(c => halls.Any(h => Vector2.Distance(h.Centre, c) < HallSpacing - 3000))) continue;
            // Candidate centres: beside the region's roads first (both sides, a few distances out), then a grid over its land.
            var candidates = new List<(Vector2 P, bool Road)>();
            foreach (var road in roads)
                for (int i = 0; i + 1 < road.Points.Count; i += 3)
                {
                    var a = new Vector2(road.Points[i].X, road.Points[i].Z);
                    var b = new Vector2(road.Points[i + 1].X, road.Points[i + 1].Z);
                    if (Vector2.DistanceSquared(a, b) < 1) continue;
                    if (GroupAt(a) != g) continue;
                    var side = Vector2.Normalize(new Vector2(b.Y - a.Y, a.X - b.X));
                    foreach (float d in RoadOffsets) { candidates.Add((a + side * d, true)); candidates.Add((a - side * d, true)); }
                }
            foreach (var c in cells)
                for (float dx = -1536; dx <= 1536; dx += 1536)
                    for (float dz = -1536; dz <= 1536; dz += 1536)
                        candidates.Add((c + new Vector2(dx, dz), false));

            Hall? best = null; float bestScore = float.MaxValue;
            int tried = 0;
            var refused = new Dictionary<string, int>();
            foreach (var (p, road) in candidates)
            {
                if (GroupAt(p) != g) continue;
                if (towns.Any(t => Vector2.Distance(t, p) < TownClearance)) { refused["town"] = refused.GetValueOrDefault("town") + 1; continue; }
                if (halls.Any(h => Vector2.Distance(h.Centre, p) < HallSpacing)) { refused["near a hall"] = refused.GetValueOrDefault("near a hall") + 1; continue; }
                float roadDistance = RoadDistance(p);
                if (roadDistance < RoadOffsets[0] - 100) { refused["on a road"] = refused.GetValueOrDefault("on a road") + 1; continue; }
                var nearRoads = roadPoints.Where(r => Vector2.DistanceSquared(r, p) < 1200f * 1200f).ToList();
                foreach (var layout in layouts)
                    for (int yaw = 0; yaw < 360; yaw += 45)
                    {
                        tried++;
                        var (placed, why, worst) = Fit(hm, p, layout, yaw, nearRoads);
                        if (placed is null) { refused[why] = refused.GetValueOrDefault(why) + 1; continue; }
                        // Walled first, then near a road, then the walls nearest their ground.
                        float score = (layout.Walled ? 0 : 1000) + MathF.Min(roadDistance, 20000) / 20 + worst;
                        if (score < bestScore) { bestScore = score; best = new Hall(name, p, layout.Name, yaw, worst, roadDistance, placed); }
                    }
            }
            if (best is null)
            {
                Console.WriteLine($"  {name}: NO HALL ({tried} tries; " + string.Join(", ", refused.OrderByDescending(k => k.Value).Take(5).Select(k => $"{k.Key} {k.Value}")) + ")");
                continue;
            }
            halls.Add(best);
            Console.WriteLine($"  {name}: {best.Layout} at {best.Centre.X:0},{best.Centre.Y:0} turned {best.Yaw}, {best.RoadDistance:0} from a road, worst {best.Worst:0.0} ({tried} tries)");
        }
        return halls;
    }

    /// <summary>
    /// A setup at <paramref name="at"/>, turned <paramref name="yaw"/> degrees: every piece placed (walls on one level ring checked along their
    /// footprints, turrets on their walls, houses each nudged to its flattest patch and raised so the uphill side meets the ground, no house on
    /// another or on a road), or why not.
    /// </summary>
    public static (List<Placed>? Placed, string Why, float Worst) Fit(TerrainHeightmap hm, Vector2 at, Layout layout, int yaw, List<Vector2> roadPoints)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180);
        Vector2 Turn(Vector2 v) { var w = Vector3.Transform(new Vector3(v.X, 0, v.Y), turn); return new Vector2(w.X, w.Z); }
        float G(Vector2 p) => hm.BuildingGroundAt(p.X, p.Y);

        var gate = layout.Pieces.FirstOrDefault(p => p.Gate) ?? layout.Pieces.FirstOrDefault(p => p.Kind == Kind.Wall);
        // The ring's one height: as near the gate's ground as the walls allow. Every wall point must lie at most WallLift below it and at most
        // WallSink above it, and the gate stays within GateStep of its own ground (a step people still walk through); none such: no fit.
        float ring = 0;
        if (gate is not null)
        {
            float gateGround = G(at + Turn(gate.Offset));
            float lo = gateGround - GateStep, hi = gateGround + GateStep;
            foreach (var piece in layout.Pieces.Where(x => x.Kind == Kind.Wall))
            {
                var rot = Quaternion.Normalize(turn * piece.Rotation);
                var pos0 = at + Turn(piece.Offset);
                foreach (var f in piece.Footprint)
                {
                    var w = Vector3.Transform(new Vector3(f.X, 0, f.Y), rot);
                    float g = G(pos0 + new Vector2(w.X, w.Z));
                    if (g <= 100.5f) return (null, "water", 0);
                    lo = MathF.Max(lo, g - WallSink);
                    hi = MathF.Min(hi, g + WallLift);
                }
                if (lo > hi) return (null, hi < gateGround - GateStep + 0.01f ? "wall raised" : "wall sunk", 0);
            }
            ring = Math.Clamp(gateGround, lo, hi);
        }
        var placed = new List<Placed>();
        var houses = new List<(Vector2 Centre, float Radius)>();
        // Every wall's whole body, sampled every 20 units (his report: the guards' shack, nudged, went into the wall).
        var wallBody = new List<Vector2>();
        foreach (var wp in layout.Pieces.Where(x => x.Kind == Kind.Wall))
        {
            var rot = Quaternion.Normalize(turn * wp.Rotation);
            var origin = at + Turn(wp.Offset);
            float x0 = wp.Footprint.Min(f => f.X), x1 = wp.Footprint.Max(f => f.X), z0 = wp.Footprint.Min(f => f.Y), z1 = wp.Footprint.Max(f => f.Y);
            for (float x = x0; x <= x1 + 0.1f; x += MathF.Max(1, MathF.Min(20, x1 - x0)))
                for (float z = z0; z <= z1 + 0.1f; z += MathF.Max(1, MathF.Min(20, z1 - z0)))
                {
                    var w = Vector3.Transform(new Vector3(x, 0, z), rot);
                    wallBody.Add(origin + new Vector2(w.X, w.Z));
                }
        }
        float worst = 0;
        foreach (var piece in layout.Pieces)
        {
            var rotation = Quaternion.Normalize(turn * piece.Rotation);
            var foot = piece.Footprint.Select(f => { var w = Vector3.Transform(new Vector3(f.X, 0, f.Y), rotation); return new Vector2(w.X, w.Z); }).ToList();
            var pos = at + Turn(piece.Offset);
            switch (piece.Kind)
            {
                case Kind.Wall:
                    foreach (var f in foot)
                    {
                        float g = G(pos + f);
                        if (g <= 100.5f) return (null, "water", 0);
                        if (roadPoints.Any(r => Vector2.DistanceSquared(r, pos + f) < 120f * 120f)) return (null, "wall on a road", 0);
                        if (ring - g < -WallSink) return (null, "wall sunk", 0);
                        if (ring - g > WallLift) return (null, "wall raised", 0);
                        worst = MathF.Max(worst, MathF.Abs(ring - g));
                    }
                    placed.Add(new Placed(piece.Target, pos, ring - G(pos), rotation, piece.Name));
                    break;
                case Kind.Turret:
                    placed.Add(new Placed(piece.Target, pos, ring + piece.OverWall - G(pos), rotation, piece.Name));
                    break;
                default:
                    // The flattest patch within its nudge (the setup's own spot first), clear of the houses already placed and of roads.
                    float radius = foot.Max(f => f.Length()) * 0.75f;
                    (Vector2 P, float Rise, float Hi)? bestSpot = null;
                    foreach (var n in Nudges(piece.Nudge))
                    {
                        var c = pos + n;
                        if (!(piece.Designed && n == Vector2.Zero) && houses.Any(h => Vector2.Distance(h.Centre, c) < h.Radius + radius)) continue;
                        if (!(piece.Designed && n == Vector2.Zero) && wallBody.Count > 0)
                        {
                            // Its whole footprint at least 25 from every part of every wall.
                            var body = foot.Select(f => c + f).Append(c).ToList();
                            float full = foot.Max(f => f.Length()) + 25;
                            if (wallBody.Any(wb => Vector2.DistanceSquared(wb, c) < full * full
                                && body.Any(b => Vector2.DistanceSquared(wb, b) < 25 * 25)
                                || Vector2.DistanceSquared(wb, c) < (full - 25) * (full - 25) * 0.5f)) continue;
                        }
                        if (roadPoints.Any(r => Vector2.DistanceSquared(r, c) < (radius + 150) * (radius + 150))) continue;
                        float lo = float.MaxValue, hi = float.MinValue;
                        foreach (var f in foot.Append(Vector2.Zero))
                        {
                            float h = G(c + f);
                            if (h <= 100.5f) { lo = float.MinValue; break; }
                            lo = MathF.Min(lo, h); hi = MathF.Max(hi, h);
                        }
                        if (lo == float.MinValue || hi - lo > HouseRise) continue;
                        if (bestSpot is null || hi - lo < bestSpot.Value.Rise - 3) bestSpot = (c, hi - lo, hi);
                    }
                    if (bestSpot is not { } s) return (null, "house on a slope or crowded", 0);
                    houses.Add((s.P, radius));
                    worst = MathF.Max(worst, s.Rise * 0.25f);
                    placed.Add(new Placed(piece.Target, s.P, MathF.Max(0, s.Hi - G(s.P) - 5), rotation, piece.Name));
                    break;
            }
        }
        return (placed, "", worst);
    }

    /// <summary>The nudges a house may take: none first, then rings out to <paramref name="most"/>.</summary>
    static IEnumerable<Vector2> Nudges(float most)
    {
        yield return Vector2.Zero;
        for (float r = 30; r <= most; r += 30)
            for (int a = 0; a < 8; a++)
                yield return new Vector2(MathF.Cos(a * MathF.PI / 4), MathF.Sin(a * MathF.PI / 4)) * r;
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

    /// <summary>The turn about the vertical alone.</summary>
    public static Quaternion Upright(Quaternion q)
    {
        var f = Vector3.Transform(Vector3.UnitX, q);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-f.Z, f.X));
    }
}
