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
    public static (List<HallToWrite> Halls, List<string> Report) Choose(HallPlan plan, GameDatabase db, GameInstall install, string ownLevels,
        IReadOnlyList<HallPick>? previous = null, int nextNumber = 1)
    {
        using var ground = TerrainHeightmap.Open(install);
        var placer = new HallPlacer(db, ground);
        placer.ReadLayers(install, ownLevels);
        var halls = placer.Pick(plan, BiomeMap.Create(db, WeatherAreas.Load(install)), WeatherData.Load(db), previous ?? [], nextNumber);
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
    List<HallToWrite> Pick(HallPlan plan, BiomeMap map, WeatherData weather, IReadOnlyList<HallPick> previous, int nextNumber)
    {
        var layouts = plan.Layouts.ToDictionary(l => l.Name, StringComparer.Ordinal);
        var styles = plan.Styles is { Count: > 0 } st ? st
            : [new HallStyle("Traders", HallRules.HallTownId, HallRules.HallTownId, ["Walled compound", "Open camp"], HallRules.OutpostTownId, HallRules.OutpostLayout)];
        var (halls, keptPosts) = KeepPrevious(plan, map, weather, layouts, previous);
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var h in halls) used[h.Style] = used.GetValueOrDefault(h.Style) + 1;
        var bigTowns = styles.Where(s => s.BigTownId != s.TownId).Select(s => s.BigTownId).ToHashSet(StringComparer.Ordinal);
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < plan.Regions.Count; i++) order.TryAdd(plan.Regions[i].Id, i);
        foreach (var region in SpreadOrder(plan.Regions, halls, h => !h.Outpost, HallRules.HallRegionPool, r => Calm(map, r)))
        {
            if (halls.Count >= HallRules.MostHalls) break;
            if (halls.Any(h => h.Region == region.Id)) continue;   // its hall stays as it was
            if (RegionRefusal(region, map, weather) is { } refused)
            {
                Report.Add($"{region.Name}: no hall ({refused})");
                continue;
            }
            // Big: among the BigHalls busiest regions with a hall (kept ones count where their region stands), while fewer than BigHalls are big.
            // (Since the spread order (2026-12-21) halls are no longer placed busiest first: a hall is big when its region is among the
            // 2 x BigHalls busiest of the plan, while fewer than BigHalls are big.)
            bool big = order[region.Id] < 2 * HallRules.BigHalls && halls.Count(h => bigTowns.Contains(h.TownId)) < HallRules.BigHalls;
            var reasons = new Dictionary<string, int>();
            HallToWrite? chosen = null;
            string chosenName = "";
            // (His rules, decision #8: looks spread evenly and never side by side, and walls wherever the ground allows. So the look is chosen
            // first (at the region's best spot), then tried walled at every spot, then unwalled; only a look that fits nowhere gives way.)
            var lookAt = region.Spots.Count > 0 ? region.Spots[0].Centre : Vector2.Zero;
            foreach (var style in StylesFor(plan, styles, lookAt, used, halls, false))
            foreach (bool walledPass in new[] { true, false })
            foreach (var spot in region.Spots)
            {
                if (chosen is not null) break;
                {
                    // (The style's setups in their order: walled first, its unwalled version after. Since the redesign (decision #8) no
                    // setup is big: a big hall's second barracks crew simply finds no house.)
                    var names = style.Layouts.Where(n => layouts.TryGetValue(n, out var l) && l.Walled == walledPass);
                    foreach (var name in names)
                    {
                        if (!layouts.TryGetValue(name, out var layout)) continue;
                        string town = big ? style.BigTownId : style.TownId;
                        // The plan's own setup of the spot at its own turn (found offline); the first style's other plan setup not here (its
                        // spots are the other setup's); a style's own setups at every turn.
                        // (Since the redesign every look is tried at every spot, every turn: looks are spread, not tied to spots.)
                        int[] turns = name == spot.Layout ? [spot.Yaw]
                            : [.. Enumerable.Range(0, 8).Select(i => (spot.Yaw + i * 45) % 360)];
                        foreach (int yaw in turns)
                        {
                            var (reason, placed) = Try(spot with { Yaw = yaw }, layout, halls, keptPosts);
                            if (reason is not null) { reasons[reason] = reasons.GetValueOrDefault(reason) + 1; continue; }
                            chosen = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(spot.X, spot.Z), placed!, town)
                                { Region = region.Id, Yaw = yaw, Layout = name, Style = style.Name };
                            chosenName = $"{style.Name} style, {name}{(big ? ", big" : "")} [votes: {LastVotes}]";
                            used[style.Name] = used.GetValueOrDefault(style.Name) + 1;
                            break;
                        }
                        if (chosen is not null) break;
                    }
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
        halls.AddRange(keptPosts);
        PickOutposts(plan, map, weather, layouts, styles, halls);
        // Numbers: a kept one keeps its own; a new one takes a number never used before (audit H5b: a reused number carried a dropped
        // hall's saved town state to a new place).
        var taken = halls.Where(h => h.Number > 0).Select(h => h.Number).ToHashSet();
        int next = Math.Max(1, nextNumber);
        for (int i = 0; i < halls.Count; i++)
        {
            if (halls[i].Number > 0) continue;
            while (taken.Contains(next)) next++;
            halls[i] = halls[i] with { Number = next };
            taken.Add(next);
        }
        return halls;
    }

    /// <summary>
    /// The regions in spread order (his rule 2026-12-21: 6 halls and 6 outposts over the whole map, not bunched where the busiest regions lie):
    /// the busiest first when nothing counts yet, then always the one whose best spot is farthest from everything placed that counts, among the
    /// <paramref name="pool"/> busiest. Read lazily: what the caller placed since the last region counts for the next.
    /// </summary>
    IEnumerable<HallRegion> SpreadOrder(List<HallRegion> regions, List<HallToWrite> placed, Func<HallToWrite, bool> counts, int pool, Func<HallRegion, float> calm)
    {
        var left = regions.Take(pool).Where(r => r.Spots.Count > 0 && !HallRules.HallRegionsAvoid.Contains(r.Name)).ToList();
        // (The regions that must have one go first - halls only, the pool is theirs.)
        if (pool == HallRules.HallRegionPool)
            foreach (var name in HallRules.HallRegionsFirst)
                if (left.FirstOrDefault(r => r.Name == name) is { } must) { left.Remove(must); yield return must; }
        while (left.Count > 0)
        {
            var anchors = placed.Where(counts).Select(h => h.Centre).ToList();
            // (Far from the rest, but a busier and calmer region counts for more (his rule: spots that make some sense, where people go): the
            // distance is weighed from 1 for the busiest down to a third for the last of the pool, and down for a region's nests.)
            var next = anchors.Count == 0 ? left[0]
                : left.Select(r => (R: r, I: regions.IndexOf(r), D: MathF.Sqrt(anchors.Min(a => Vector2.DistanceSquared(a, r.Spots[0].Centre)))))
                    .OrderByDescending(x => x.D * (1 - 0.67f * x.I / Math.Max(1, pool)) * calm(x.R)).ThenBy(x => x.I).First().R;
            left.Remove(next);
            yield return next;
        }
    }

    /// <summary>
    /// Sticky halls (his OK, 2026-12-02): last time's halls and outposts, each kept exactly as it was (number, spot, turn, setup, town) while
    /// its region still takes one and its spot still passes every check (towns, other buildings, the ground); a spoiled one is dropped and
    /// its region picked again. So a mod list change moves only what it breaks.
    /// </summary>
    (List<HallToWrite> Halls, List<HallToWrite> Outposts) KeepPrevious(HallPlan plan, BiomeMap map, WeatherData weather,
        Dictionary<string, HallLayout> layouts, IReadOnlyList<HallPick> previous)
    {
        var halls = new List<HallToWrite>();
        var posts = new List<HallToWrite>();
        var regions = plan.Regions.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var p in previous.Where(p => p.Number > 0).OrderBy(p => p.Number))
        {
            string what = p.Outpost ? "outpost" : "hall";
            if (!regions.TryGetValue(p.Region, out var region)) { Report.Add($"the {what} at {p.X:0},{p.Z:0}: its region is gone; picked again"); continue; }
            if (RegionRefusal(region, map, weather) is { } refused) { Report.Add($"{region.Name}: the {what} there goes ({refused})"); continue; }
            if (!layouts.TryGetValue(p.Layout, out var layout) || _db.Find(p.TownId) is null)
            {
                Report.Add($"{region.Name}: the {what} there is picked again (its setup or town record is gone)");
                continue;
            }
            if ((p.Outpost ? posts : halls).Count >= (p.Outpost ? HallRules.MostOutposts : HallRules.MostHalls)) continue;
            if (halls.Concat(posts).Any(h => h.Region == p.Region && h.Outpost == p.Outpost)) continue;
            var spot = new HallSpot(p.X, p.Z, p.Yaw, p.Layout, 0);
            var (reason, placed) = p.Outpost ? TryOutpost(spot, layout) : Try(spot, layout, halls, posts);
            if (reason is not null)
            {
                Report.Add($"{region.Name}: the {what} there can't stay ({reason}); picked again");
                continue;
            }
            var kept = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(p.X, p.Z), placed!, p.TownId)
                { Number = p.Number, Region = p.Region, Yaw = p.Yaw, Layout = p.Layout, Style = p.Style, Outpost = p.Outpost };
            (p.Outpost ? posts : halls).Add(kept);
            Report.Add($"{region.Name}: {p.Style} {what} kept at {p.X:0},{p.Z:0} (#{p.Number})");
        }
        return (halls, posts);
    }

    /// <summary>A big hall's setup (its name says so).</summary>
    static bool IsBig(string layout) => layout.EndsWith(" big hall", StringComparison.Ordinal);

    /// <summary>
    /// The styles to try at a spot: by the votes of the towns within StyleReach (their faction's style, nearer towns weigh more), the first
    /// style (the fallback) after the voted ones, every style used MostSameStyle times or more after the rest (his rule: few repeats).
    /// </summary>
    IEnumerable<HallStyle> StylesFor(HallPlan plan, List<HallStyle> styles, Vector2 at, Dictionary<string, int> used, List<HallToWrite> placed, bool outpost)
    {
        // His decision #8 (2026-12-09): no regional looks. Each look is used equally (halls MostSameStyle each, outposts MostSameOutpost
        // each), and never next to itself: a look one of the two nearest halls (outposts) already has comes last.
        string Key(HallStyle s) => outpost ? s.OutpostLayout : s.Name;
        int most = outpost ? HallRules.MostSameOutpost : HallRules.MostSameStyle;
        var near = placed.Where(h => h.Outpost == outpost).OrderBy(h => Vector2.DistanceSquared(h.Centre, at)).Take(2)
            .Select(h => outpost ? h.Layout : h.Style).ToHashSet(StringComparer.Ordinal);
        var list = outpost ? styles.DistinctBy(s => s.OutpostLayout).ToList() : styles;
        LastVotes = "next to: " + string.Join(", ", near);
        return list.Select((s, i) => (Style: s, Order: i))
            .OrderBy(x => used.GetValueOrDefault(Key(x.Style)) >= most ? 1 : 0)
            .ThenBy(x => near.Contains(Key(x.Style)) ? 1 : 0)
            .ThenBy(x => used.GetValueOrDefault(Key(x.Style)))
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
        int placed = halls.Count(h => h.Outpost);
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var h in halls.Where(h => h.Outpost)) used[h.Layout] = used.GetValueOrDefault(h.Layout) + 1;
        foreach (var region in SpreadOrder(plan.Regions, halls, _ => true, plan.Regions.Count, r => Calm(map, r)))
        {
            if (placed >= HallRules.MostOutposts) break;
            if (halls.Any(h => h.Outpost && h.Region == region.Id)) continue;   // its outpost stays as it was
            if (RegionRefusal(region, map, weather) is not null) continue;
            HallToWrite? chosen = null;
            string look = "";
            foreach (var spot in region.Spots)
            {
                if (halls.Any(h => Vector2.Distance(h.Centre, spot.Centre) < HallRules.OutpostGap)) continue;
                foreach (var style in StylesFor(plan, styles, spot.Centre, used, halls, true))
                {
                    if (!layouts.TryGetValue(style.OutpostLayout, out var layout)) continue;
                    for (int turn = 0; turn < 360 && chosen is null; turn += 45)
                    {
                        int yaw = (spot.Yaw + turn) % 360;
                        var (reason, pieces) = TryOutpost(spot with { Yaw = yaw }, layout);
                        if (reason is not null) continue;
                        chosen = new HallToWrite(spot.Centre, _ground.BuildingGroundAt(spot.X, spot.Z), pieces!, style.OutpostTownId)
                            { Region = region.Id, Yaw = yaw, Layout = style.OutpostLayout, Style = style.Name, Outpost = true };
                        look = style.OutpostLayout;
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
        if (MissingBuilding(layout) is { } gone) return (gone, null);
        if (_towns.Any(t => Vector2.Distance(t, at) < HallRules.TownClearance)) return ("a town near", null);
        if (BuildingNear(at, HallRules.ClearanceOf(layout))) return ("another building in the way", null);
        var roads = _roads.Where(r => Vector2.DistanceSquared(r, at) < 1500f * 1500f).ToList();
        var (placed, why, _) = HallRules.Fit((x, z) => _ground.BuildingGroundAt(x, z), at, layout, spot.Yaw, roads);
        return placed is null ? (why, null) : (null, placed);
    }

    /// <summary>
    /// A setup whose building records the player's data no longer has (a building overhaul removed them; the setups are made offline from
    /// the base game): never placed, another setup is tried (audit M30). Null when all are there.
    /// </summary>
    string? MissingBuilding(HallLayout layout) =>
        layout.Pieces.Any(p => p.Target.Length > 0 && _db.Find(p.Target) is null) ? "a building of the setup is missing from the data" : null;

    /// <summary>Why a region gets no hall (harmful weather, overrun), or null.</summary>
    string? RegionRefusal(HallRegion region, BiomeMap map, WeatherData weather)
    {
        int g = -1;
        for (int i = 0; i < map.Groups.Count; i++)
            if (map.Groups[i].Id == region.Id) g = i;
        // (A region the player's map no longer has - a map overhaul - gets no hall: its weather and nests can't be checked - audit M32.)
        if (g < 0) return "the region is not on this map";
        if (!HallRules.WeatherAllows(weather, region.Id)) return "harmful weather";

        double perCell = NestsPerCell(map, g);
        return perCell > HallRules.MostNestsPerCell ? $"overrun, {perCell:0.00} nests a cell" : null;
    }

    /// <summary>A region's nests per land cell (its own nest count and the nest markers standing in it).</summary>
    double NestsPerCell(BiomeMap map, int g)
    {
        int cells = 0;
        for (int z = 0; z < WeatherAreas.Cells; z++)
            for (int x = 0; x < WeatherAreas.Cells; x++)
                if (map.GroupOf(x, z) == g) cells++;
        int markers = _nestMarkers.Count(m => { var (cx, cz) = WeatherAreas.CellOf(m.X, m.Y); return map.GroupOf(cx, cz) == g; });
        return (map.Groups[g].NumNests + markers) / (double)Math.Max(1, cells);
    }

    /// <summary>How much a region's nests count against a hall there (1 none, less the more nests): for the spread order.</summary>
    float Calm(BiomeMap map, HallRegion region)
    {
        for (int i = 0; i < map.Groups.Count; i++)
            if (map.Groups[i].Id == region.Id) return (float)(1 / (1 + 3 * NestsPerCell(map, i)));
        return 1;
    }

    /// <summary>A spot's placed pieces, or why it won't do (near a hall or town, another building in the way, the ground).</summary>
    (string? Reason, List<PlacedPiece>? Placed) Try(HallSpot spot, HallLayout layout, List<HallToWrite> halls, List<HallToWrite> posts)
    {
        var at = spot.Centre;
        if (MissingBuilding(layout) is { } gone) return (gone, null);
        if (halls.Any(h => Vector2.Distance(h.Centre, at) < HallRules.HallSpacing)) return ("near another hall", null);
        // (Outposts kept from last time are there already: a hall re-picked this time keeps the outposts' gap from them - audit H5a.)
        if (posts.Any(p => Vector2.Distance(p.Centre, at) < HallRules.OutpostGap)) return ("near an outpost", null);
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
