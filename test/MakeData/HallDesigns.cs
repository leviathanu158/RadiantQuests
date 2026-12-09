// Radiant Quests data file maker: the hall redesign's drafts (his decision #8, 2026-12-09): 5 hall styles and 3 outpost styles, drawn
// top-down for his approval. Each walled hall borrows a base-game wall ring (walls, gate, ramps, lights, turrets: proven in game) and puts
// our houses inside, turned different ways; its unwalled version is the same houses without the ring. GPLv3 or later.
using System.Numerics;
using Meitou.Content;
using Meitou.Data;

static class HallDesigns
{
    const string SmallShack = "4092-TwoStorey.mod", LHouse = "4014-TwoStorey.mod", OldStormHouse = "3793-TwoStorey.mod",
        StormHouse = "3384-TwoStorey.mod", Longhouse = "4028-TwoStorey.mod", SwampDome = "5224-TwoStorey.mod", SwampStore = "5237-D-TwoStorey.mod",
        SwampHouse = "5212-TwoStorey.mod", SwampShack = "5183-TwoStorey.mod", Snailhouse = "4030-TwoStorey.mod", YHouse = "3809-TwoStorey.mod",
        Bughouse = "3795-TwoStorey.mod", DomeI = "48729-rebirth.mod", DomeIII = "727-gamedata.base", DomeII = "48727-rebirth.mod",
        Watchtower = "4104-D-TwoStorey.mod";

    // Yard dressing (his request 2026-12-09: windmills, outdoor storage, small things that make a hall feel alive; vanilla only).
    const string WindGen = "1999-gamedata.base", WindGenII = "42188-rebirth.mod", SmallWind = "40636-Newwworld.mod", StoreBoxes = "5193-TwoStorey.mod",
        StoreMaterials = "2940-gamedata.base", StoreSteel = "2941-gamedata.base", BarrelA = "654-gamedata.base", BarrelB = "869-gamedata.base",
        Dummy = "1896-gamedata.base", Campfire = "16848-nodes_otto1.mod", Well = "1921-gamedata.base", WaterTower = "1950-gamedata.base",
        Outhouse = "40560-Newwworld.mod";

    /// <summary>A house to fit: building, role, size order is the fitter's (biggest first). Fixed = a set spot (X, Z, Turn) kept as is.</summary>
    public record Want(string Building, string Role, string Interior = "", float X = 0, float Z = 0, float Turn = 0, bool Fixed = false);

    /// <summary>A draft: name, the base-game ring it borrows (centre and reach; null = an unwalled outpost), what goes in, a note for him.</summary>
    public record Plan(string Name, Vector2? Ring, float Reach, Want[] Houses, string Note, int Seed = 1, WallKind? Walls = null, Vector2[]? Shape = null, int GateEdge = 0,
        string[]? Props = null);

    /// <summary>A wall family, laid as the base game lays it (MakeData --pitch, measured from every base-game placement): the long piece and
    /// its step (where the next piece starts, along the piece's own +Z), the short filler and its step, the gate (in line with the wall, its
    /// own step) and the connector set at a gate's ends and at the closing corner (none for makeshift walls).</summary>
    public record WallKind(string Name, string Long, float LongStep, string Short, float ShortStep, string Gate, float GateStep, string? Connector);

    static readonly WallKind WallII = new("Defensive Wall II", "3004-Walls.mod", 167, "3014-walls.mod", 42, "3006-Walls.mod", 150, "3015-walls.mod"),
        WallIII = new("Defensive Wall III", "2916-Walls2.mod", 255, "3087-walls.mod", 40, "2932-Walls2.mod", 217, "3088-walls.mod"),
        WallIV = new("Defensive Wall IV", "2939-Walls2.mod", 255, "3025-walls.mod", 40, "2934-Walls2.mod", 217, "3026-walls.mod"),
        Makeshift = new("Makeshift Wall", "3005-Walls.mod", 170, "3082-walls.mod", 42, "3007-Walls.mod", 154, null),
        SwampFence = new("Swamp Fence", "51838-Newwworld.mod", 170, "51841-Newwworld.mod", 42, "3007-Walls.mod", 154, null);

    /// <summary>A regular polygon (counter-clockwise), turned <paramref name="turn"/> degrees, stretched along X by <paramref name="sx"/>.</summary>
    static Vector2[] Poly(int n, float r, float turn = 0, float sx = 1) =>
        [.. Enumerable.Range(0, n).Select(i => { float a = (turn + 360f * i / n) * MathF.PI / 180; return new Vector2(MathF.Cos(a) * r * sx, MathF.Sin(a) * r); })];

    // (Roles: "Guild hall" = the secretary, "Quartermaster" = the store, "Barracks" = the guards, "Cages" = the cage keeper, "Clerk" = an
    // outpost's clerk, an outpost's "Watchtower" = its guards; a hall's watchtower is for the look. Interior = the layout the crew uses there.)
    public static readonly Plan[] Halls =
    [
        new("Hall 1: Waystation compound (today's standard)", new(-71377, 25376), 420,
        [
            new(LHouse, "Guild hall", Fixed: true), new(OldStormHouse, "Quartermaster", Fixed: true),
            new(SmallShack, "Cages", X: -250, Z: -140, Fixed: true), new(SmallShack, "Barracks", X: 110, Z: -50, Fixed: true),
        ], "Unchanged: L-House hall and Old Storm House store where the Waystation has them, in its Wall II ring.", Props: [StoreBoxes, BarrelA, BarrelB, Dummy, Dummy, Campfire]),
        new("Hall 2: Stone keep", null, 670,
        [ new(Snailhouse, "Guild hall", "Bar"), new(StormHouse, "Quartermaster", "Mechanical Shop"), new(Longhouse, "Barracks", "Barracks"),
          new(SmallShack, "Cages", "Cages"), new(Watchtower, "Watchtower") ],
            "Snailhouse hall, Storm House store, Longhouse barracks, a watchtower, inside a tall Wall IV octagon.",
            Walls: WallIV, Shape: Poly(8, 630, 22.5f), GateEdge: 6, Props: [WindGen, WindGen, StoreBoxes, StoreSteel, BarrelA, BarrelA, Dummy, Dummy, Dummy, Campfire]),
        new("Hall 3: Stockade", null, 520,
        [ new(StormHouse, "Guild hall", "Bar"), new(OldStormHouse, "Quartermaster", "Mechanical Shop"), new(Bughouse, "Barracks", "Barracks"),
          new(SmallShack, "Cages", "Cages"), new(Watchtower, "Watchtower") ],
            "Storm House hall, Old Storm House store, Bughouse barracks, a watchtower, inside a scrap-metal pentagon.",
            Walls: Makeshift, Shape: Poly(5, 490, 90), GateEdge: 2, Props: [WindGenII, WindGenII, StoreMaterials, BarrelA, BarrelB, Outhouse, Dummy, Dummy, Campfire]),
        new("Hall 4: Swamp fort", null, 480,
        [ new(SwampDome, "Guild hall", "Bar"), new(SwampStore, "Quartermaster", "Shop"), new(SwampHouse, "Barracks", "Residential"), new(SmallShack, "Cages", "Cages") ],
            "Swamp Dome hall, Swamp Store, Swamp House barracks, inside a round swamp fence (12 sides, a little uneven).",
            Walls: SwampFence, Shape: [.. Poly(12, 440).Select((v, i) => v * (i % 3 == 0 ? 1.06f : i % 3 == 1 ? 0.95f : 1f))], GateEdge: 9, Props: [SmallWind, SmallWind, StoreBoxes, BarrelB, BarrelB, Well, Campfire]),
        new("Hall 5: Dome fort", null, 600,
        [ new(DomeI, "Guild hall", "Bar"), new(DomeIII, "Quartermaster", "General Shop"), new(DomeII, "Barracks", "Barracks"), new(SmallShack, "Cages", "Cages") ],
            "Second Empire domes (hall, store, barracks) inside an L-shaped Wall III fort.",
            Walls: WallIII, Shape: [new(-540, -440), new(540, -440), new(540, 90), new(140, 90), new(140, 460), new(-540, 460)], GateEdge: 1, Props: [WindGen, WindGen, WaterTower, StoreBoxes, StoreSteel, Dummy, Dummy, BarrelA]),
    ];

    public static readonly Plan[] Outposts =
    [
        new("Outpost A: Trail post", null, 330,
        [ new(StormHouse, "Clerk", "Residential Small"), new(OldStormHouse, "Quartermaster", "Mechanical Shop"), new(SmallShack, "Cages", "Cages"),
          new(Watchtower, "Watchtower", "Barracks") ],
            "Storm House clerk, Old Storm House store, cage shack, a watchtower for the guards.", Props: [SmallWind, BarrelA, BarrelB, Campfire, StoreBoxes]),
        new("Outpost B: Swamp post", null, 340,
        [ new(SwampHouse, "Clerk", "Residential"), new(SwampStore, "Quartermaster", "Shop"), new(SmallShack, "Cages", "Cages"), new(Watchtower, "Watchtower", "Barracks") ],
            "Swamp House clerk, Swamp Store, cage shack, a watchtower for the guards.", Props: [SmallWind, BarrelB, Campfire, StoreMaterials]),
        new("Outpost C: Dome post", null, 380,
        [ new(DomeI, "Clerk", "Outpost"), new(DomeIII, "Quartermaster", "General Shop"), new(SmallShack, "Cages", "Cages"), new(Watchtower, "Watchtower", "Barracks") ],
            "Second Empire domes (clerk, store), cage shack, a watchtower for the guards.", Props: [WindGen, BarrelA, Campfire, StoreSteel]),
    ];

    static readonly HashSet<string> Domes = [DomeI, DomeII, DomeIII];

    static readonly string[] RingKinds = ["Wall", "Gate", "Fence", "Walkboard", "Ramp", "Connector", "Turret", "Crossbow", "Light", "Searchlight", "Spotlight"];

    /// <summary>A turned box: its centre in the world, half sizes, and its turn (radians about up).</summary>
    record struct Box(Vector2 C, float Hx, float Hz, float A)
    {
        public Vector2 Ax => new(MathF.Cos(A), -MathF.Sin(A));
        public Vector2 Az => new(MathF.Sin(A), MathF.Cos(A));
        public IEnumerable<Vector2> Corners()
        {
            foreach (var (u, v) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1), (0, -1), (0, 1), (-1, 0), (1, 0) })
                yield return C + Ax * (Hx * u) + Az * (Hz * v);
        }
        public bool Hits(Box o, float gap)
        {
            foreach (var axis in new[] { Ax, Az, o.Ax, o.Az })
            {
                float r1 = Hx * MathF.Abs(Vector2.Dot(Ax, axis)) + Hz * MathF.Abs(Vector2.Dot(Az, axis));
                float r2 = o.Hx * MathF.Abs(Vector2.Dot(o.Ax, axis)) + o.Hz * MathF.Abs(Vector2.Dot(o.Az, axis));
                if (MathF.Abs(Vector2.Dot(o.C - C, axis)) > r1 + r2 + gap) return false;
            }
            return true;
        }
    }

    static Quaternion Yaw(float a) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, a);
    static Vector2 Turn(Vector2 p, Quaternion q) { var v = Vector3.Transform(new Vector3(p.X, 0, p.Y), q); return new(v.X, v.Z); }

    /// <summary>The box a footprint covers stood at <paramref name="at"/>, turned <paramref name="a"/>.</summary>
    static Box BoxOf(List<Vector2> foot, Vector2 at, float a)
    {
        float x0 = foot.Min(p => p.X), x1 = foot.Max(p => p.X), z0 = foot.Min(p => p.Y), z1 = foot.Max(p => p.Y);
        var mid = Turn(new((x0 + x1) / 2, (z0 + z1) / 2), Yaw(a));
        // (Box axes from the same turn as the drawing: Ax/Az are the turned unit X/Z.)
        var ax = Turn(Vector2.UnitX, Yaw(a));
        return new Box(at + mid, (x1 - x0) / 2, (z1 - z0) / 2, MathF.Atan2(-ax.Y, ax.X));
    }

    /// <summary>A fitted draft: its ring pieces (walls, gate) and its houses (building, role, where, turn in radians), or null houses.</summary>
    public record Fitted(Plan Plan, List<PlanDraw.Shape> Ring, List<(Want W, Vector2 At, float A)>? Houses);

    /// <summary>Every draft fitted (seeded: the same every run).</summary>
    public static List<Fitted> FitAll(GameInstall install, GameDatabase db)
    {
        string root = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var level = Meitou.Data.World.WorldLevelData.LoadBaseGame(install);
        var all = level.Buildings().ToList();
        var feet = new Dictionary<string, List<Vector2>>();
        List<Vector2> Foot(string b) => feet.TryGetValue(b, out var f) ? f : feet[b] = HallSites.FootprintOf(db, root, b);
        var results = new List<Fitted>();
        foreach (var plan in Halls.Concat(Outposts))
        {
            // The ring: its walls, gate and fittings (the base game's own pieces round that centre).
            var ring = new List<PlanDraw.Shape>();
            var vanilla = new List<(string Building, Vector2 At, Quaternion Q)>();
            if (plan.Ring is { } c)
                foreach (var b in all)
                {
                    var at = new Vector2(b.Position.X, b.Position.Z) - c;
                    if (at.Length() > plan.Reach || db.Find(b.BuildingId) is not { } r) continue;
                    if (RingKinds.Any(k => r.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        ring.Add(new(r.Name, at, b.Rotation, Foot(b.BuildingId), r.Name.Contains("Gate") ? "gate"
                            : r.Name.Contains("Wall") || r.Name.Contains("Fence") || r.Name.Contains("Walkboard") ? "wall" : "other", b.BuildingId));
                    else vanilla.Add((b.BuildingId, at, b.Rotation));
                }
            Box? gateBox = null;
            if (plan.Walls is { } wk && plan.Shape is { } shape)
            {
                // (Laid as the base game does: each piece starts where the last one ended, turned along the edge; the corners are the shape's
                // own, and only the closing corner can be off by up to half a short piece, where a connector covers it.)
                var pos = shape[0];
                List<Vector2> GateFoot(float len) => [new(-150, 0), new(0, 0), new(-150, len), new(0, len)];
                void Put(string target, string name, string kind, Vector2 dir, List<Vector2>? foot = null) =>
                    ring.Add(new(name, pos, Yaw(MathF.Atan2(dir.X, dir.Y)), foot ?? Foot(target), kind, target));
                void Fill(Vector2 dir, float dist)
                {
                    int longs = (int)MathF.Floor(dist / wk.LongStep);
                    int shorts = (int)MathF.Round((dist - longs * wk.LongStep) / wk.ShortStep);
                    for (int i = 0; i < longs; i++) { Put(wk.Long, wk.Name, "wall", dir); pos += dir * wk.LongStep; }
                    for (int i = 0; i < shorts; i++) { Put(wk.Short, wk.Name + " Short", "wall", dir); pos += dir * wk.ShortStep; }
                }
                for (int e = 0; e < shape.Length; e++)
                {
                    var target = shape[(e + 1) % shape.Length];
                    var dir = Vector2.Normalize(target - pos); float len = Vector2.Distance(pos, target);
                    if (e == plan.GateEdge)
                    {
                        Fill(dir, (len - wk.GateStep) / 2);
                        if (wk.Connector is { } c1) Put(c1, "Connector", "other", dir);
                        var inward = new Vector2(-dir.Y, dir.X);
                        gateBox = new Box(pos + dir * (wk.GateStep / 2) + inward * 75, 75, wk.GateStep / 2, MathF.Atan2(-inward.Y, inward.X));
                        Put(wk.Gate, "Gate", "gate", dir, GateFoot(wk.GateStep)); pos += dir * wk.GateStep;
                        if (wk.Connector is { } c2) Put(c2, "Connector", "other", dir);
                        Fill(dir, Vector2.Distance(pos, target));
                    }
                    else Fill(dir, len);
                }
                if (wk.Connector is { } c3 && Vector2.Distance(pos, shape[0]) > 2) Put(c3, "Connector", "other", Vector2.Normalize(shape[1] - shape[0]));
            }
            var walls = ring.Where(s => s.Kind is "wall" or "gate").ToList();
            if (walls.Count > 0 && plan.Houses.All(h => !h.Fixed))
            {
                // (Centred on the ring itself: a town's centre is not always the middle of its walls.)
                var mid = new Vector2((walls.Min(w => w.At.X) + walls.Max(w => w.At.X)) / 2, (walls.Min(w => w.At.Y) + walls.Max(w => w.At.Y)) / 2);
                ring = [.. ring.Select(r => r with { At = r.At - mid })];
                walls = [.. ring.Where(s => s.Kind is "wall" or "gate")];
            }
            // Inside = within the ring's hull (its wall pieces' centres), at least 45 in from it; no ring: a circle of Reach.
            var hull = Hull(walls.Select(w => w.At).ToList());
            var gate = gateBox?.C ?? ring.FirstOrDefault(s => s.Kind == "gate")?.At;
            if (gateBox is null && ring.FirstOrDefault(s => s.Kind == "gate") is { } gs) gateBox = BoxOf(gs.Foot, gs.At, 2 * MathF.Atan2(gs.Turn.Y, gs.Turn.W));
            bool In(Vector2 p)
            {
                if (plan.Shape is { } poly)
                {
                    // (Inside the drawn shape, at least 45 from every wall.)
                    bool inside = false;
                    for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                        if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) inside = !inside;
                    if (!inside) return false;
                    for (int i = 0; i < poly.Length; i++)
                    {
                        var a0 = poly[i]; var a1 = poly[(i + 1) % poly.Length]; var ab = a1 - a0;
                        float t = Math.Clamp(Vector2.Dot(p - a0, ab) / ab.LengthSquared(), 0, 1);
                        if (Vector2.Distance(p, a0 + ab * t) < 45) return false;
                    }
                    return true;
                }
                if (hull.Count < 3) return p.Length() <= plan.Reach;
                for (int i = 0; i < hull.Count; i++)
                {
                    var e0 = hull[i]; var e1 = hull[(i + 1) % hull.Count];
                    var n = Vector2.Normalize(new Vector2(-(e1 - e0).Y, (e1 - e0).X));   // (inward for a counter-clockwise hull)
                    if (Vector2.Dot(p - e0, n) < 30) return false;
                }
                return true;
            }
            var rnd = new Random(plan.Seed);
            var stuck = new Dictionary<string, int>();
            List<(Want W, Vector2 At, float A)>? best = null; float bestScore = float.MinValue;
            var order = plan.Houses.OrderByDescending(h => h.Fixed).ThenByDescending(h => { var f = Foot(h.Building); return (f.Max(p => p.X) - f.Min(p => p.X)) * (f.Max(p => p.Y) - f.Min(p => p.Y)); }).ToList();
            for (int attempt = 0; attempt < 1500; attempt++)
            {
                var placed = new List<(Want W, Vector2 At, float A)>();
                var boxes = new List<Box>();
                bool ok = true;
                foreach (var w in order)
                {
                    bool done = false;
                    for (int t = 0; t < 3000 && !done; t++)
                    {
                        Vector2 at; float a;
                        if (w.Fixed && w.X == 0 && w.Z == 0)
                        {
                            var v = vanilla.FirstOrDefault(x => x.Building == w.Building);
                            at = v.At; a = 2 * MathF.Atan2(v.Q.Y, v.Q.W);
                        }
                        else if (w.Fixed) { at = new(w.X, w.Z); a = w.Turn * MathF.PI / 180; }
                        else
                        {
                            at = new((float)(rnd.NextDouble() * 2 - 1) * plan.Reach * (plan.Shape is null ? 0.8f : 1f), (float)(rnd.NextDouble() * 2 - 1) * plan.Reach * (plan.Shape is null ? 0.8f : 1f));
                            a = (float)(rnd.NextDouble() * MathF.PI * 2);
                            // (Not facing the same way as one already placed: at least 25 degrees apart.)
                            if (placed.Any(p => !p.W.Fixed && MathF.Abs(MathF.IEEERemainder(p.A - a, MathF.PI * 2)) < 25 * MathF.PI / 180)) continue;
                        }
                        var box = BoxOf(Foot(w.Building), at, a);
                        if (!w.Fixed)
                        {
                            if (!box.Corners().All(In)) continue;
                            // (The domes' entrance ramps reach past their outline: they keep more room - his report 2026-12-09.)
                            float pad = Domes.Contains(w.Building) ? 35 : 0;
                            if (boxes.Select((o, i) => (o, i)).Any(x => box.Hits(x.o, 25 + pad + (Domes.Contains(placed[x.i].W.Building) ? 35 : 0)))) continue;
                            if (gate is { } g && box.Corners().Append(box.C).Any(p => Vector2.Distance(p, g) < 130)) continue;
                            if (gateBox is { } gb && box.Hits(gb, 60)) continue;
                        }
                        placed.Add((w, at, a)); boxes.Add(box); done = true;
                    }
                    if (!done) { ok = false; stuck[w.Role] = stuck.GetValueOrDefault(w.Role) + 1; break; }
                }
                if (!ok) continue;
                // The yard dressing: each beside a random house (40-160 out from it), inside the walls, clear of the rest and the gate; one
                // that finds no room is left out.
                // (Also clear of the ring's own pieces - ramps, lights, connectors - and of a borrowed frame's other buildings.)
                var solid = ring.Where(r => r.Kind != "wall").Select(r => BoxOf(r.Foot, r.At, 2 * MathF.Atan2(r.Turn.Y, r.Turn.W)))
                    .Concat(vanilla.Select(v => BoxOf(Foot(v.Building), v.At, 2 * MathF.Atan2(v.Q.Y, v.Q.W)))).ToList();
                foreach (var prop in plan.Props ?? [])
                {
                    var pf = Foot(prop);
                    for (int t = 0; t < 400; t++)
                    {
                        var host = placed[rnd.Next(placed.Count)];
                        var hb = boxes[placed.IndexOf(host)];
                        float ang = (float)(rnd.NextDouble() * MathF.PI * 2), dist = MathF.Max(hb.Hx, hb.Hz) + 40 + (float)rnd.NextDouble() * 120;
                        var at = hb.C + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * dist;
                        float a = (float)(rnd.NextDouble() * MathF.PI * 2);
                        var box = BoxOf(pf, at, a);
                        if (!box.Corners().All(In) || boxes.Any(o => box.Hits(o, 15)) || solid.Any(o => box.Hits(o, 10))) continue;
                        if (gateBox is { } gb2 && box.Hits(gb2, 40)) continue;
                        placed.Add((new Want(prop, "Prop"), at, a)); boxes.Add(box);
                        break;
                    }
                }
                // Score: the smallest gap between houses (roomy is better), a little spread from the centre.
                float score = 0;
                var free = placed.Where(p => !p.W.Fixed && p.W.Role != "Prop").ToList();
                if (free.Count > 1) score = free.SelectMany((p, i) => free.Skip(i + 1).Select(q => Vector2.Distance(p.At, q.At))).Min();
                if (score > bestScore) { bestScore = score; best = placed; }
            }
            if (best is null) Console.WriteLine($"{plan.Name}: DOES NOT FIT (stuck on " + string.Join(", ", stuck.Select(kv => $"{kv.Key} {kv.Value}")) + ")");
            results.Add(new(plan, ring, best));
        }
        return results;
    }

    public static void Write(GameInstall install, string path)
    {
        string root = Path.GetDirectoryName(install.DataDirectory.TrimEnd(Path.DirectorySeparatorChar))!;
        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        string KindOf(string role) => role == "Cages" ? "cage" : role == "Watchtower" ? "tower" : role == "Prop" ? "prop" : "house";
        var figs = new List<string>();
        foreach (var (plan, ring, best) in FitAll(install, db))
        {
            if (best is null) { figs.Add(PlanDraw.Svg(plan.Name + " - does not fit", ring, 700)); continue; }
            var houses = best.Select(p => new PlanDraw.Shape(p.W.Role, p.At, Yaw(p.A), HallSites.FootprintOf(db, root, p.W.Building), KindOf(p.W.Role))).ToList();
            Console.WriteLine($"{plan.Name}: " + string.Join(", ", best.Select(p => $"{p.W.Role} {p.At.X:0},{p.At.Y:0} turn {p.A * 180 / MathF.PI:0}")));
            figs.Add(PlanDraw.Svg(plan.Name + " - " + plan.Note, [.. ring, .. houses], 700));
            if (plan.Shape is not null) figs.Add(PlanDraw.Svg(plan.Name + " - unwalled version (rough ground)", houses, 700));
        }
        PlanDraw.Page(path, "Guild hall and outpost drafts", figs);
    }

    /// <summary>The convex hull, counter-clockwise (x right, z up).</summary>
    static List<Vector2> Hull(List<Vector2> pts)
    {
        if (pts.Count < 3) return pts;
        var p = pts.OrderBy(v => v.X).ThenBy(v => v.Y).ToList();
        var h = new List<Vector2>();
        float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        foreach (var v in p) { while (h.Count >= 2 && Cross(h[^2], h[^1], v) <= 0) h.RemoveAt(h.Count - 1); h.Add(v); }
        int lower = h.Count + 1;
        for (int i = p.Count - 2; i >= 0; i--) { var v = p[i]; while (h.Count >= lower && Cross(h[^2], h[^1], v) <= 0) h.RemoveAt(h.Count - 1); h.Add(v); }
        h.RemoveAt(h.Count - 1);
        return h;
    }
}
