// Radiant Quests for Meitou. GPLv3 or later.
// The guild halls' placement rules (his design, 2026-12-01), shared by the offline tool (test\MakeData: the candidate spots it ships) and the
// game (HallPlacer: the halls it places when the game data is read, from the player's own world and mod list):
//   - walls robust on uneven ground: ONE level ring (as near the gate's ground as allowed), every piece checked along its whole footprint: at
//     most WallSink below its ground (walkway reachable), at most WallLift above it (Kenshi's wall models reach ~49 below their placement
//     point, so ~19 stays buried); houses raised so their uphill side meets the ground, at most HouseRise of slope under one (Kenshi's own:
//     a median 41-47); nothing on a road; shacks inside the compound stay at their checked spots;
//   - no hall where the weather harms people more than MostHarmfulWeather of the time (any gas: never; lightning-like strikes only when
//     nearly constant), nor in a region overrun by nests (MostNestsPerCell);
//   - at most MostHalls halls, HallSpacing apart, TownClearance from any town, clear of other mods' buildings.
// Only Meitou.Data is used here (no game state): the rules give the same answer on every machine for the same data.
using System.Numerics;
using Meitou.Data.World;

namespace RadiantQuests.Halls;

/// <summary>What a piece of a hall is: a wall (gate, connector, ramp included), a turret on a wall, or a house.</summary>
public enum HallPieceKind { Wall, Turret, House }

/// <summary>
/// A piece of a hall setup: the BUILDING, where round the centre, its turn, its name, what it is, its footprint points round its own
/// placement point (in its own frame), how far it may be nudged, a turret's height over its wall, whether it is the gate, and whether it
/// stands at a spot checked in game (its spacing is trusted, so only a nudge of it is checked).
/// </summary>
public sealed record HallPiece(string Target, Vector2 Offset, Quaternion Rotation, string Name, HallPieceKind Kind, List<Vector2> Footprint,
    float Nudge = 0, float OverWall = 0, bool Gate = false, bool Designed = false, float Sink = 0)
{
    // Sink: how deep the game itself sets this building into the ground (his report 2026-12-07: the Second Empire domes stood on their
    // tall base with the entrance in the air; the base game buries that base ~130-160 deep). 0 for houses that stand on the ground.
}

/// <summary>A hall setup: its pieces round the centre; walled ones are preferred where they fit.</summary>
public sealed record HallLayout(string Name, bool Walled, List<HallPiece> Pieces);

/// <summary>The records of a hall style, by role (see HallRules.StyleRecord).</summary>
public enum StyleRole { Town, BigTown, Clerk, Store, Cages, Guards, OutpostTown, OutpostClerk, OutpostGuards, OutpostStore }

/// <summary>A placed piece: the BUILDING, its world X and Z, its height above its ground, its turn, its name.</summary>
public sealed record PlacedPiece(string Target, Vector2 At, float Y, Quaternion Rotation, string Name);

public static class HallRules
{
    /// <summary>The least distance between two halls (his rule: not too close) and the most halls (his rule, 2026-12-01: 15).</summary>
    public const float HallSpacing = 40000;   // (2026-12-21: 15 halls spread evenly by HallPlacer.SpreadOrder)

    /// <summary>The most halls on the map (his rule 2026-12-21: 15 again, spread evenly; a guild HQ may come on top later).</summary>
    public const int MostHalls = 15;

    /// <summary>Halls go to the busiest regions only, this many (the spread order picks among them: his rule 2026-12-21).</summary>
    public const int HallRegionPool = 40;

    /// <summary>Regions that always get a hall, placed first (his rule 2026-12-21), by their map names.</summary>
    public static readonly string[] HallRegionsFirst = ["Border Zone", "The Great Desert"];

    /// <summary>Regions that get no hall while another fits (2026-12-21: full of spider camps, which the nest count doesn't see), by map name.</summary>
    public static readonly string[] HallRegionsAvoid = ["Spider Plains"];

    /// <summary>
    /// The outposts (his design, 2026-12-02: a clerk and a couple of guards filling the gaps; as many as the halls for now, more maybe later):
    /// at most MostOutposts, each at least OutpostGap from every hall and outpost. The plan's layout of this name is theirs.
    /// </summary>
    public const int MostOutposts = 0;   // (his rule 2026-12-21: no outposts - 15 halls instead)
    public const float OutpostGap = 35000;   // (2026-12-21, 6 outposts: was 25000)
    public const string OutpostLayout = "Outpost";

    /// <summary>
    /// Hall styles (his design, 2026-12-02: halls that look like their region, a few size tiers, few repeats): style <c>s</c>'s records sit at
    /// ids 100 + 10 s + role (style 0, the first hall, keeps its old ids for what it had). LastRecordId: the highest id this can give.
    /// </summary>
    public static string StyleRecord(int style, StyleRole role) => $"{100 + style * 10 + (int)role}-RadiantQuests.mod";
    public const int LastRecordId = 199;

    /// <summary>The busiest regions' halls are big (more guards, and an extra house where the setup has room).</summary>
    public const int BigHalls = 5;

    /// <summary>A style (or outpost look) used this often is passed over while another fits (his rule: not too many repeats).</summary>
    public const int MostSameStyle = 3;   // (15 halls, 5 looks: 3 each)

    /// <summary>3 outpost looks x 2 = 6 outposts (his rule 2026-12-21; was x 5 = 15).</summary>
    public const int MostSameOutpost = 2;

    /// <summary>How far round a spot towns vote for its style.</summary>
    public const float StyleReach = 40000;

    /// <summary>The hall's and the outpost's TOWN records, and the outpost's clerk and guards (shared by the mod and the data maker).</summary>
    public const string HallTownId = "5-RadiantQuests.mod", OutpostTownId = "95-RadiantQuests.mod", OutpostClerkId = "93-RadiantQuests.mod",
        OutpostGuardsId = "94-RadiantQuests.mod";

    /// <summary>The least distance from a hall's centre to any town (buildings belong to the nearest town by position).</summary>
    public const float TownClearance = 3000;

    /// <summary>How far round a hall's centre no other mod's building may stand (the compound's ~450 and a margin).</summary>
    public const float BuildingClearance = 650;

    /// <summary>
    /// How far round its centre a setup must be clear of other buildings (his question, 2026-12-02: the open styles and big camps spread
    /// wider than the compound the 650 was sized for): its farthest house edge (offset + footprint + nudge) and a 200 margin, at least
    /// BuildingClearance.
    /// </summary>
    public static float ClearanceOf(HallLayout layout) =>
        MathF.Max(BuildingClearance, layout.Pieces.Max(p => p.Offset.Length() + (p.Footprint.Count > 0 ? p.Footprint.Max(f => f.Length()) : 0) + p.Nudge) + 200);

    /// <summary>The most of the time a region's weather may be harmful (acid, burning; any gas: never).</summary>
    public const double MostHarmfulWeather = 0.10;

    /// <summary>Strikes (harmful local effects such as lightning bolts) count only when nearly constant (his rule).</summary>
    public const double MostStrikes = 0.5;

    /// <summary>The most nests a region may hold per map cell (its num nests plus fixed nest markers, over its cells).</summary>
    public const double MostNestsPerCell = 0.6;

    /// <summary>A wall piece at most this far below its ground, at most this far above; the ring at most GateStep from the gate's ground.</summary>
    const float WallSink = 8, WallLift = 30, GateStep = 8;

    /// <summary>The most ground rise under one house.</summary>
    const float HouseRise = 60;

    /// <summary>Building ground at or below this is water (the heightmap's building ground is never below 100).</summary>
    public const float Water = 100.5f;

    /// <summary>
    /// How much of the time a region's weather harms people (acid, burning, gas weathers; any gas: 1) and how much of the time it strikes
    /// (harmful local effects only), from its seasons' weathers by weight and length.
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

    /// <summary>Whether a region's weather allows a hall (see <see cref="HarmfulShare"/>).</summary>
    public static bool WeatherAllows(WeatherData weather, string regionId)
    {
        var (harm, strikes) = HarmfulShare(weather, regionId);
        return harm <= MostHarmfulWeather && strikes <= MostStrikes;
    }

    /// <summary>
    /// A setup at <paramref name="at"/> turned <paramref name="yaw"/> degrees on <paramref name="ground"/> (building ground at X, Z): every piece
    /// placed, or why not, and how far the worst piece is from its ground. <paramref name="roads"/>: road points near the spot.
    /// </summary>
    public static (List<PlacedPiece>? Placed, string Why, float Worst) Fit(Func<float, float, float> ground, Vector2 at, HallLayout layout, int yaw,
        IReadOnlyList<Vector2> roads)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180);
        Vector2 Turn(Vector2 v) { var w = Vector3.Transform(new Vector3(v.X, 0, v.Y), turn); return new Vector2(w.X, w.Z); }
        float G(Vector2 p) => ground(p.X, p.Y);
        Vector2 Point(Vector2 origin, Quaternion rot, Vector2 f) { var w = Vector3.Transform(new Vector3(f.X, 0, f.Y), rot); return origin + new Vector2(w.X, w.Z); }

        // The ring's one height: as near the gate's ground as the walls allow, or no fit.
        float ring = 0;
        var gate = layout.Pieces.FirstOrDefault(p => p.Gate) ?? layout.Pieces.FirstOrDefault(p => p.Kind == HallPieceKind.Wall);
        if (gate is not null)
        {
            float gateGround = G(at + Turn(gate.Offset));
            float lo = gateGround - GateStep, hi = gateGround + GateStep;
            foreach (var piece in layout.Pieces.Where(x => x.Kind == HallPieceKind.Wall))
            {
                var rot = Quaternion.Normalize(turn * piece.Rotation);
                var origin = at + Turn(piece.Offset);
                foreach (var f in piece.Footprint)
                {
                    float g = G(Point(origin, rot, f));
                    if (g <= Water) return (null, "water", 0);
                    lo = MathF.Max(lo, g - WallSink);
                    hi = MathF.Min(hi, g + WallLift);
                }
                if (lo > hi) return (null, "walls on uneven ground", 0);
            }
            ring = Math.Clamp(gateGround, lo, hi);
        }

        // Every wall's whole body, every 20 units (a nudged house keeps clear of it).
        var wallBody = new List<Vector2>();
        foreach (var wp in layout.Pieces.Where(x => x.Kind == HallPieceKind.Wall))
        {
            var rot = Quaternion.Normalize(turn * wp.Rotation);
            var origin = at + Turn(wp.Offset);
            float x0 = wp.Footprint.Min(f => f.X), x1 = wp.Footprint.Max(f => f.X), z0 = wp.Footprint.Min(f => f.Y), z1 = wp.Footprint.Max(f => f.Y);
            for (float x = x0; x <= x1 + 0.1f; x += MathF.Max(1, MathF.Min(20, x1 - x0)))
                for (float z = z0; z <= z1 + 0.1f; z += MathF.Max(1, MathF.Min(20, z1 - z0)))
                    wallBody.Add(Point(origin, rot, new Vector2(x, z)));
        }

        var placed = new List<PlacedPiece>();
        var houses = new List<(Vector2 Centre, float Radius)>();
        float worst = 0;
        foreach (var piece in layout.Pieces)
        {
            var rotation = Quaternion.Normalize(turn * piece.Rotation);
            var foot = piece.Footprint.Select(f => Point(Vector2.Zero, rotation, f)).ToList();
            var pos = at + Turn(piece.Offset);
            switch (piece.Kind)
            {
                case HallPieceKind.Wall:
                    foreach (var f in foot)
                    {
                        float g = G(pos + f);
                        if (roads.Any(r => Vector2.DistanceSquared(r, pos + f) < 120f * 120f)) return (null, "wall on a road", 0);
                        worst = MathF.Max(worst, MathF.Abs(ring - g));
                    }
                    placed.Add(new PlacedPiece(piece.Target, pos, ring - G(pos), rotation, piece.Name));
                    break;
                case HallPieceKind.Turret:
                    placed.Add(new PlacedPiece(piece.Target, pos, ring + piece.OverWall - G(pos), rotation, piece.Name));
                    break;
                default:
                    if (PlaceHouse(G, piece, pos, foot, houses, wallBody, roads) is not { } s) return (null, "house on a slope or crowded", 0);
                    houses.Add((s.P, foot.Max(f => f.Length()) * 0.75f));
                    worst = MathF.Max(worst, s.Rise * 0.25f);
                    // A sunk building (the domes) is set by the ground at its centre, as the base game does whatever the slope (--sunk:
                    // Outpost s-III at ~158 below its centre's ground on slopes of up to ~100). Raising it to the uphill side as a house
                    // left the entrance in the air on a slope (a player's report, 2026-12-23: a dome hall SW of World's End).
                    float y = piece.Sink > 0 ? -piece.Sink : MathF.Max(0, s.Hi - G(s.P) - 5);
                    placed.Add(new PlacedPiece(piece.Target, s.P, y, rotation, piece.Name));
                    break;
            }
        }
        return (placed, "", worst);
    }

    /// <summary>A house's flattest spot within its nudge (its own spot first), clear of the houses placed, the walls and the roads; null: none.</summary>
    static (Vector2 P, float Rise, float Hi)? PlaceHouse(Func<Vector2, float> g, HallPiece piece, Vector2 pos, List<Vector2> foot,
        List<(Vector2 Centre, float Radius)> houses, List<Vector2> wallBody, IReadOnlyList<Vector2> roads)
    {
        float radius = foot.Max(f => f.Length()) * 0.75f;
        float full = foot.Max(f => f.Length()) + 25;
        (Vector2 P, float Rise, float Hi)? best = null;
        foreach (var n in Nudges(piece.Nudge))
        {
            var c = pos + n;
            bool trusted = piece.Designed && n == Vector2.Zero;
            if (!trusted && houses.Any(h => Vector2.Distance(h.Centre, c) < h.Radius + radius)) continue;
            if (!trusted && wallBody.Count > 0)
            {
                var body = foot.Select(f => c + f).Append(c).ToList();
                if (wallBody.Any(wb => Vector2.DistanceSquared(wb, c) < full * full && body.Any(b => Vector2.DistanceSquared(wb, b) < 25 * 25)
                    || Vector2.DistanceSquared(wb, c) < (full - 25) * (full - 25) * 0.5f)) continue;
            }
            if (roads.Any(r => Vector2.DistanceSquared(r, c) < (radius + 150) * (radius + 150))) continue;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var f in foot.Append(Vector2.Zero))
            {
                float h = g(c + f);
                if (h <= Water) { lo = float.MinValue; break; }
                lo = MathF.Min(lo, h);
                hi = MathF.Max(hi, h);
            }
            if (lo == float.MinValue || hi - lo > HouseRise) continue;
            if (best is null || hi - lo < best.Value.Rise - 3) best = (c, hi - lo, hi);
        }
        return best;
    }

    /// <summary>The nudges a house may take: none first, then rings of 8 out to <paramref name="most"/>, every 30.</summary>
    static IEnumerable<Vector2> Nudges(float most)
    {
        yield return Vector2.Zero;
        for (float r = 30; r <= most; r += 30)
            for (int a = 0; a < 8; a++)
                yield return new Vector2(MathF.Cos(a * MathF.PI / 4), MathF.Sin(a * MathF.PI / 4)) * r;
    }

    /// <summary>The turn about the vertical alone.</summary>
    public static Quaternion Upright(Quaternion q)
    {
        var f = Vector3.Transform(Vector3.UnitX, q);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-f.Z, f.X));
    }
}
