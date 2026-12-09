// Radiant Quests for Meitou. GPLv3 or later.
// The ONE place the mod reads or changes Meitou's world (groups, people, spawning, regions, relations, money). Every other part goes through
// here, so a Meitou update that renames something touches this file only. Each area is guarded on its own: the first exception in it is logged
// once and that area switches itself off for the session (its methods then answer "nothing"), while the rest of the mod keeps running.
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Economy;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace RadiantQuests;

/// <summary>One roaming group (a platoon) as the mod sees it.</summary>
/// <param name="Standing">Members able to fight now: for a loaded group, those alive, not down, not carried and not locked up; for one off screen,
/// its size.</param>
/// <param name="Age">The mean age of its standing animals (Kenshi's age is their stat multiplier: under 0.4 a pup, up to 1.1 adult, above that
/// an elder); 1 when it has none or isn't loaded.</param>
/// <param name="Strength">What their ages do to their fighter strength: the square root of the mean of age^1.5, so a fight's score (strength
/// squared) is the SUM of each animal's age^1.5 share - adding a pup never makes a herd easier; 1 as above.</param>
public sealed record GroupInfo(int Id, ulong Key, string TemplateId, int Faction, string? FactionId, Vector2 At, int Size, int Standing, string Tag,
    bool ModSpawned, float Age = 1, float Strength = 1)
{
    /// <summary>Where it is walking to (Meitou's squad: its patrol's next point, else the town it travels to; null: it waits).</summary>
    public Vector2? Going { get; init; }
    /// <summary>A town's or camp's own people (Meitou's pinned platoon: residents, bar squads; they never travel). Never a roaming "real
    /// group" for a quest: a camp's people are its Clear quest's, and the camp's danger is counted as a camp (audit M6).</summary>
    public bool Pinned { get; init; }
}

/// <summary>What the mod needs to know about one person.</summary>
public readonly record struct PersonFacts(CharacterId Id, ulong Lasting, int Faction, string Record, bool Down, bool Taken, string? GroupTag,
    int HomeSite = -1, ulong GroupKey = 0);

/// <summary>A place on the map (a town site) as it is now: its current TOWN record (a camp wiped out is replaced by another version).</summary>
/// <summary>A place: TownId is the TOWN version in place NOW (a takeover or replacement shows; Meitou keeps the place's own id on Town - audit H7).</summary>
public sealed record SiteInfo(int Index, string TownId, string Name, Vector2 At, float Radius = 0);

/// <summary>One person living at a camp: lasting id, still standing, distance from the camp, distance to the nearest of yours.</summary>
public readonly record struct CampPerson(ulong Id, bool Standing, float FromCamp, float FromYou, int Faction = -1, string Record = "", string Template = "");


public sealed class WorldAccess(PopulationData data, PopulationSystem? population)
{
    /// <summary>The areas, each switched off on its first failure.</summary>
    public enum Area { Groups, Spawning, People, Regions, Relations, Ground, Items, Orders, Towns }

    static readonly HashSet<Area> s_off = [];

    public static bool IsOff(Area a) => s_off.Contains(a);

    public PopulationData Data => data;

    /// <summary>Runs <paramref name="f"/> for <paramref name="area"/>; on its first failure the area is switched off for the session.</summary>
    T Guard<T>(Area area, T fallback, Func<T> f)
    {
        if (s_off.Contains(area)) return fallback;
        try { return f(); }
        catch (Exception e)
        {
            s_off.Add(area);
            // (The whole error: it may be a bug of the mod's own, not a Meitou change - audit M28.)
            RadiantQuestsMod.Log($"{area} turned OFF after an error (the rest keeps running; quests that need it wait): {e}");
            if (area is Area.Groups) Notices.Post("Radiant Quests hit an error reading the world: quests are paused until the game is restarted. "
                + "Please report it with the game's log.");
            return fallback;
        }
    }

    #region Groups

    /// <summary>This tick's group list (built once per tick: it walks every platoon and every loaded member), and its tick.</summary>
    List<GroupInfo>? _groups;
    long _groupsTick = long.MinValue;

    /// <summary>
    /// Every living roaming group in the world (loaded or off screen), as of this tick. Built once per tick and shared by every caller (read
    /// only); spawning, tagging or removing a group renews it.
    /// </summary>
    public IReadOnlyList<GroupInfo> Groups(World world)
    {
        if (_groups is not null && _groupsTick == world.Tick) return _groups;
        _groups = BuildGroups(world);
        _groupsTick = world.Tick;
        return _groups;
    }

    /// <summary>The group list must be built again (a group was added, tagged or removed).</summary>
    void Changed() => _groups = null;

    List<GroupInfo> BuildGroups(World world) => Guard(Area.Groups, [], () =>
    {
        var list = new List<GroupInfo>();
        foreach (var p in world.Platoons.All)
        {
            if (p.Dead) continue;
            int standing = Math.Max(1, p.Size);
            var at = p.Position;
            float ages = 0, strength = 0;
            int animals = 0;
            if (p.SquadId >= 0 && world.Squads.Find(p.SquadId) is { } squad)
            {
                standing = 0;
                Vector2? firstStanding = null;
                foreach (var m in squad.Members)
                {
                    if (Person(world, m) is not { Down: false, Taken: false }) continue;
                    standing++;
                    if (firstStanding is null && world.Characters.TryResolveNext(m, out int ms))
                        firstStanding = new Vector2(world.Characters.Next[ms].Position.X, world.Characters.Next[ms].Position.Z);
                    if (AgeOf(world, m) is { } age)
                    {
                        animals++;
                        ages += age;
                        // Each animal's share of the fight (the score goes with strength squared): age^1.5 (his Garru report, 2026-11-24: the
                        // mean of age^1.5, squared, let two pups pull two adults down a rank; a young adult still bites hard).
                        strength += MathF.Pow(Math.Max(0, age), 1.5f);
                    }
                }
                // Where the group is: its leader while standing, else one still standing (a beaten leader marks nothing), else the leader.
                if (world.Characters.TryResolveNext(squad.Leader, out int slot)
                    && (Person(world, squad.Leader) is { Down: false, Taken: false } || firstStanding is null))
                    at = new Vector2(world.Characters.Next[slot].Position.X, world.Characters.Next[slot].Position.Z);
                else if (firstStanding is { } fs) at = fs;
            }
            list.Add(new GroupInfo(p.Id, p.Key, p.TemplateId, p.Faction, p.Faction >= 0 ? data.FactionId(p.Faction) : null, at, Math.Max(1, p.Size),
                standing, TagOf(p), p.ModSpawned, animals > 0 ? ages / animals : 1, animals > 0 ? MathF.Sqrt(strength / animals) : 1)
            {
                Pinned = p.Pinned,
                Going = p.Point ?? (p.Target >= 0 && p.Target < data.Sites.Count
                    ? new Vector2(data.Sites[p.Target].Position.X, data.Sites[p.Target].Position.Z) : null),
            });
        }
        return list;
    });

    /// <summary>Tags the living group with key <paramref name="key"/> for a quest (only an untagged group the game made); false if gone.</summary>
    public bool TagGroup(World world, ulong key, string tag) => Guard(Area.Groups, false, () =>
    {
        var p = world.Platoons.All.FirstOrDefault(x => x.Key == key && !x.Dead && TagOf(x).Length == 0 && !x.ModSpawned);
        if (p is null) return false;
        SetTag(p, tag);
        Changed();
        return true;
    });

    /// <summary>
    /// How one of your characters stands to group <paramref name="platoonId"/>'s standing members: one within <paramref name="near"/> of any, one
    /// within <paramref name="reach"/> of any (in the fight). False, false when the group isn't loaded.
    /// </summary>
    public (bool Near, bool Contact) Contact(World world, int platoonId, float near, float reach) => Guard(Area.Groups, (false, false), () =>
    {
        if (world.Platoons.Find(platoonId) is not { } p || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) return (false, false);
        var table = world.Characters;
        var yours = new List<Vector2>();
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true }) yours.Add(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z));
        bool isNear = false, contact = false;
        foreach (var m in squad.Members)
        {
            if (Person(world, m) is not { Down: false, Taken: false } || !table.TryResolveNext(m, out int slot)) continue;
            var at = new Vector2(table.Next[slot].Position.X, table.Next[slot].Position.Z);
            foreach (var y in yours)
            {
                float d = Vector2.Distance(y, at);
                if (d <= near) isNear = true;
                if (d <= reach) contact = true;
            }
        }
        return (isNear, contact);
    });

    /// <summary>The people of group <paramref name="platoonId"/> in the world now (empty when it isn't loaded).</summary>
    public List<PersonFacts> Members(World world, int platoonId) => Guard(Area.People, new List<PersonFacts>(), () =>
    {
        var list = new List<PersonFacts>();
        if (world.Platoons.Find(platoonId) is not { } p || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) return list;
        foreach (var m in squad.Members)
            if (Person(world, m) is { } person) list.Add(person);
        return list;
    });

    /// <summary>Gives back the groups the game made that were only tagged for a quest (those the mod spawned keep the tag: they are cleared up later).</summary>
    public void ReleaseNatural(World world, string tag) => Guard(Area.Groups, 0, () =>
    {
        foreach (var p in world.Platoons.All)
            if (TagOf(p) == tag && !p.ModSpawned) SetTag(p, "");
        Changed();
        return 0;
    });

    /// <summary>
    /// Removes a group the mod spawned from the world. One with a member carried off or locked up by you (or being made) is given back to the
    /// game instead, so nothing you hold vanishes. True when it is gone or given back.
    /// </summary>
    public bool Despawn(World world, int platoonId) => Guard(Area.Spawning, false, () =>
    {
        if (population is null || world.Platoons.Find(platoonId) is not { ModSpawned: true } p) return false;
        bool held = p.SquadId >= 0 && world.Squads.Find(p.SquadId) is { } squad && squad.Members.Any(m => Person(world, m) is { Taken: true });
        if (!held)
        {
            // The game may refuse a removal at this moment (its phase rules): not a broken Meitou, just try again later.
            try
            {
                if (population.DespawnPlatoon(world, p.Id))
                {
                    Changed();
                    return true;
                }
            }
            catch (InvalidOperationException) { return false; }
        }
        if (!held) return false;   // being made, or a fight is being settled: try again later
        p.ModSpawned = false;
        SetTag(p, "");
        // (Given back: the mod's hold goes too, or the game would never move or clear it - audit L18.)
        try { PopulationSystem.HoldPlatoon(world, p.Id, ModId, false); } catch (InvalidOperationException) { }
        Changed();
        return true;
    });


    #endregion

    #region Spawning

    /// <summary>The faction a template spawns for (its own, a roaming list's, else wildlife); -1 when the data can't say.</summary>
    public int SpawnFaction(string template) => Guard(Area.Spawning, -1, () =>
        data.Db.Find(template) is { Type: FcsRecordType.SquadTemplate } rec ? data.SpawnFactionOf(SquadTemplate.From(rec)) : -1);

    /// <summary>
    /// Spawns one ordinary group of <paramref name="template"/> at <paramref name="at"/>, tagged; returns its size (0: not spawned). With
    /// <paramref name="most"/> &gt; 0 and a Meitou that has the size cap (its SpawnPlatoon's maxMembers, merged 2026-11-24), the group holds at
    /// most that many; an older Meitou spawns the group whole (the quest then fits its count to the group).
    /// </summary>
    public (int Size, ulong Key) Spawn(World world, int faction, string template, int homeSite, Vector2 at, string tag, int most = 0) =>
        Guard(Area.Spawning, (0, 0UL), () =>
    {
        if (population is null || homeSite < 0) return (0, 0UL);
        // A tight ring round the spot the mod checked (GoodSpot): the group stands where it was judged dry, open and reachable.
        int id = most > 0 && CapSpawn is { } capped
            ? (int)capped.Invoke(population, [world, faction, template, homeSite, at, 0f, SpawnSpread, 0L, most])!
            : population.SpawnPlatoon(world, faction, template, homeSite, at, 0, SpawnSpread);
        if (id < 0 || world.Platoons.Find(id) is not { } p) return (0, 0UL);
        SetTag(p, tag);
        Changed();
        return (Math.Max(1, p.Size), p.Key);
    });

    /// <summary>How far from the checked spot the game may place the group (units).</summary>
    const float SpawnSpread = 120;

    /// <summary>
    /// Whether a group can be put at <paramref name="at"/> (his rules, 2026-11-23): walkable; dry ground, at the spot and all round it (no
    /// water, no island or shore); not steep; and an unbroken walkable surface from it toward <paramref name="toward"/> (the town you come from),
    /// so it can be reached and fought, not stuck on a cliff top or in a closed-off pocket. Cheap: ground heights and Meitou's navmesh straight
    /// line test, the one fights use every tick (a route search may not run inside a tick, Meitou's rule). Null when good, else why not.
    /// </summary>
    public string? SpotProblem(World world, Vector2 at, Vector2 toward) => Guard<string?>(Area.Ground, null, () =>
    {
        var w = world.Walkability;
        if (!w.IsWalkable(at.X, at.Y)) return "not walkable";
        const float dry = Meitou.Data.World.WorldWater.Height + 3;
        float h0 = w.TerrainHeight(at.X, at.Y);
        if (h0 <= dry) return "water";
        float lo = h0, hi = h0;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4;
            float h = w.TerrainHeight(at.X + MathF.Cos(a) * SpotReach, at.Y + MathF.Sin(a) * SpotReach);
            if (h <= dry) return "water near";
            lo = MathF.Min(lo, h);
            hi = MathF.Max(hi, h);
        }
        if (hi - lo > SteepRise) return "steep";
        var dir = toward - at;
        if (dir.LengthSquared() > 1)
        {
            var to = at + Vector2.Normalize(dir) * MathF.Min(ReachTest, dir.Length());
            if (!w.IsWalkable(to.X, to.Y)) return "cut off";
            if (!w.LineOfSight(new Vector3(at.X, w.GroundHeight(at.X, at.Y), at.Y), new Vector3(to.X, w.GroundHeight(to.X, to.Y), to.Y))) return "cut off";
        }
        return null;
    });

    /// <summary>How far round a spot the ground must be dry and not steep, the most it may rise within that, and how far toward the town the
    /// surface must run unbroken (units; mod choices).</summary>
    const float SpotReach = 150, SteepRise = 110, ReachTest = 800;

    static System.Reflection.MethodInfo? s_capSpawn;
    static bool s_capLooked;

    /// <summary>Meitou's SpawnPlatoon with a member cap (9 parameters: ..., long money, int maxMembers), or null in a Meitou that hasn't got it.</summary>
    static System.Reflection.MethodInfo? CapSpawn
    {
        get
        {
            if (s_capLooked) return s_capSpawn;
            s_capLooked = true;
            s_capSpawn = typeof(PopulationSystem).GetMethods().FirstOrDefault(m => m.Name == "SpawnPlatoon" && m.GetParameters() is { Length: 9 } ps
                && ps[^1].ParameterType == typeof(int) && ps[^2].ParameterType == typeof(long) && ps[0].ParameterType == typeof(World));
            RadiantQuestsMod.Log(s_capSpawn is null
                ? "group size cap: not in this Meitou yet (brought-in groups come whole; quests fit their count to them)"
                : "group size cap: on (brought-in groups are spawned at the size the quest asks for)");
            return s_capSpawn;
        }
    }

    /// <summary>Whether this Meitou can spawn a group capped to a size.</summary>
    public static bool CanCap => CapSpawn is not null;

    /// <summary>
    /// The age of <paramref name="c"/> if it is an animal (its stat multiplier), else null. Read only.
    /// </summary>
    public static float? AgeOf(World world, CharacterId c) =>
        world.Characters.TryResolveNext(c, out int s) && world.Characters.Cold(s) is { Animal: not null } cold ? cold.Age : null;

    /// <summary>
    /// Sets every animal of group <paramref name="platoonId"/> to <paramref name="age"/> through the game's own growth path (stats and body size
    /// follow). Returns how many were set; 0 when the group isn't loaded.
    /// </summary>
    public int SetAges(World world, int platoonId, float age) => Guard(Area.Spawning, 0, () =>
    {
        if (world.Platoons.Find(platoonId) is not { } p || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) return 0;
        int n = 0;
        foreach (var m in squad.Members)
            if (world.Characters.TryResolveNext(m, out int s) && world.Characters.Cold(s) is { Animal: not null } cold
                && Meitou.Simulation.Bodies.BodySystem.SetAnimalAge(cold, age, refreshLook: true)) n++;
        return n;
    });

    /// <summary>
    /// What is wrong with a freshly brought-in, loaded group (null: nothing): none of its people in the world, most of them missing, or one
    /// under the ground or high in the air. Read only.
    /// </summary>
    public string? GroupProblem(World world, int platoonId) => Guard<string?>(Area.Ground, null, () =>
    {
        if (world.Platoons.Find(platoonId) is not { } p || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) return null;
        var table = world.Characters;
        var w = world.Walkability;
        int there = 0;
        foreach (var m in squad.Members)
        {
            if (!table.TryResolveNext(m, out int s)) continue;
            there++;
            var at = table.Next[s].Position;
            float ground = w.TerrainHeight(at.X, at.Z);
            if (at.Y < ground - 30) return "a member is under the ground";
            if (at.Y > w.GroundHeight(at.X, at.Z) + 200) return "a member is high in the air";
        }
        if (there == 0) return "none of its members is in the world";
        if (p.Size > 0 && there * 2 < p.Size) return $"only {there} of {p.Size} members are in the world";
        return null;
    });

    /// <summary>Test channel: sets group <paramref name="platoonId"/>'s animals to <paramref name="ages"/> in order (the last repeats); how many.</summary>
    public int SetAgesEach(World world, int platoonId, IReadOnlyList<float> ages) => Guard(Area.Spawning, 0, () =>
    {
        if (ages.Count == 0 || world.Platoons.Find(platoonId) is not { } p || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) return 0;
        int n = 0;
        foreach (var m in squad.Members)
            if (world.Characters.TryResolveNext(m, out int s) && world.Characters.Cold(s) is { Animal: not null } cold
                && Meitou.Simulation.Bodies.BodySystem.SetAnimalAge(cold, ages[Math.Min(n, ages.Count - 1)], refreshLook: true)) n++;
        Changed();
        return n;
    });

    /// <summary>Whether group <paramref name="platoonId"/>'s members are in the world now (loaded), so their ages can be read.</summary>
    public bool Loaded(World world, int platoonId) => Guard(Area.Groups, false, () =>
        world.Platoons.Find(platoonId) is { SquadId: >= 0 } p && world.Squads.Find(p.SquadId) is { Members.Count: > 0 });

    #endregion

    #region People

    /// <summary>What the mod needs to know about <paramref name="c"/>, or null when they are not in the world.</summary>
    public PersonFacts? Person(World world, CharacterId c)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(c, out int s) || table.Cold(s) is not { } cold) return null;
        bool down = cold.Medical is { Incapacitated: true } || !table.Next[s].Alive;
        bool taken = cold.IsImprisoned || (cold.CarriedBy != CharacterId.None && IsYours(world, cold.CarriedBy));
        string? tag = null;
        int home = -1;
        ulong groupKey = 0;
        if (cold.SquadId >= 0 && world.Squads.Find(cold.SquadId) is { } squad)
        {
            home = squad.Town;
            if (squad.PlatoonId >= 0 && world.Platoons.Find(squad.PlatoonId) is { } platoon && TagOf(platoon).StartsWith("radiantquests:", StringComparison.Ordinal))
            {
                tag = TagOf(platoon);
                groupKey = platoon.Key;
            }
        }
        return new PersonFacts(c, cold.LastingId.Value, cold.Faction, cold.RecordId, down, taken, tag, home, groupKey);
    }

    /// <summary>One of yours: a player character or a member of your faction (your animals too).</summary>
    public bool IsYours(World world, CharacterId c) =>
        world.Characters.TryResolveNext(c, out int s) && world.Characters.Cold(s) is { } cold
        && (cold.IsPlayer || (data.PlayerFaction >= 0 && cold.Faction == data.PlayerFaction));

    /// <summary>Gives <paramref name="c"/> a lasting id (serial phases only), so a defeat counts once even after a load.</summary>
    public void Remember(World world, CharacterId c) => Guard(Area.People, 0, () => { world.LastingIds.GetOrGive(c); return 0; });

    /// <summary>A person's lasting id, given now if they have none (serial phases only); 0 when not in the world.</summary>
    public ulong LastingOf(World world, CharacterId c) => Guard(Area.People, 0UL, () =>
        world.Characters.TryResolveNext(c, out _) ? world.LastingIds.GetOrGive(c).Value : 0UL);

    /// <summary>Whether <paramref name="c"/> stands within <paramref name="range"/> of <paramref name="at"/>.</summary>
    public bool Within(World world, CharacterId c, Vector2 at, float range) => Guard(Area.People, false, () =>
        world.Characters.TryResolveNext(c, out int s)
        && Vector2.Distance(new Vector2(world.Characters.Next[s].Position.X, world.Characters.Next[s].Position.Z), at) <= range);

    /// <summary>Whether one of your characters stands within <paramref name="reach"/> of <paramref name="at"/> (ground distance).</summary>
    public bool YoursNearPoint(World world, Vector2 at, float reach) => Guard(Area.People, true, () =>
    {
        var table = world.Characters;
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true }
                && Vector2.Distance(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z), at) <= reach) return true;
        return false;
    });

    /// <summary>Whether one of your characters stands within <paramref name="reach"/> of <paramref name="c"/> (ground distance).</summary>
    public bool YoursNear(World world, CharacterId c, float reach) => Guard(Area.People, false, () =>
    {
        var table = world.Characters;
        if (!table.TryResolveNext(c, out int cs)) return false;
        var at = table.Next[cs].Position;
        var next = table.Next;
        for (int s = 0; s < next.Length; s++)
        {
            if (!next[s].Alive || table.Cold(s) is not { IsPlayer: true }) continue;
            var d = new Vector2(next[s].Position.X - at.X, next[s].Position.Z - at.Z);
            if (d.LengthSquared() <= reach * reach) return true;
        }
        return false;
    });

    #endregion

    #region Sites

    /// <summary>The sites within <paramref name="range"/> of <paramref name="at"/>, as they are now.</summary>
    public List<SiteInfo> SitesNear(Vector2 at, float range) => Guard<List<SiteInfo>>(Area.Groups, [], () =>
        [.. data.Sites.Select(s => new SiteInfo(s.Index, s.Replacement?.Id ?? s.Town.Id, s.Town.Name, new Vector2(s.Position.X, s.Position.Z), s.Town.Radius))
            .Where(s => Vector2.Distance(s.At, at) <= range)]);

    /// <summary>The site <paramref name="index"/> as it is now, or null.</summary>
    public SiteInfo? Site(int index) => Guard<SiteInfo?>(Area.Groups, null, () =>
        index >= 0 && index < data.Sites.Count && data.Sites[index] is { } s
            ? new SiteInfo(s.Index, s.Replacement?.Id ?? s.Town.Id, s.Town.Name, new Vector2(s.Position.X, s.Position.Z), s.Town.Radius) : null);

    /// <summary>
    /// The people who live at site <paramref name="index"/> (their squads' home is that site) and are in the world now: lasting id (given here,
    /// serial phases only), standing or not, and distance from <paramref name="at"/>; plus the distances of your characters from it.
    /// </summary>
    public (List<CampPerson> People, List<float> Yours) CampPeople(World world, int index, Vector2 at) => Guard(Area.Groups, (new List<CampPerson>(), new List<float>()), () =>
    {
        var table = world.Characters;
        var yours = new List<(Vector2 P, float D)>();
        var next = table.Next;
        for (int s = 0; s < next.Length; s++)
            if (next[s].Alive && table.Cold(s) is { IsPlayer: true })
            {
                var p = new Vector2(next[s].Position.X, next[s].Position.Z);
                yours.Add((p, Vector2.Distance(p, at)));
            }
        var people = new List<CampPerson>();
        foreach (var squad in world.Squads.All)
        {
            if (squad.Town != index) continue;
            foreach (var m in squad.Members)
            {
                // (Your own people are never "living there", whatever town their squad is counted in.)
                if (table.TryResolveNext(m, out int own) && table.Cold(own) is { IsPlayer: true }) continue;
                if (!table.TryResolveNext(m, out int slot) || Person(world, m) is not { } person) continue;
                ulong id = person.Lasting != 0 ? person.Lasting : world.LastingIds.GetOrGive(m).Value;
                var p = new Vector2(table.Next[slot].Position.X, table.Next[slot].Position.Z);
                float nearest = yours.Count == 0 ? float.MaxValue : yours.Min(y => Vector2.Distance(y.P, p));
                people.Add(new CampPerson(id, !person.Down && !person.Taken, Vector2.Distance(p, at), nearest, person.Faction, person.Record, squad.TemplateId ?? ""));
            }
        }
        return (people, yours.Select(y => y.D).ToList());
    });


    #endregion

    #region Items

    // The item layer (his framework, 2026-11-24): every item quest counts, takes, gives and finds items through these, never by reading
    // inventories itself. Items a quest hands out (a parcel, a recover quest's item) carry the quest's tag as their ModTag: saved with the item,
    // copied with it, never stacked with untagged ones, and ignored by the game if the mod is removed (the item stays an ordinary item).

    /// <summary>Your characters (player characters, alive) within <paramref name="reach"/> of <paramref name="at"/>, by slot.</summary>
    /// <summary>
    /// The shops whose trader stands within <paramref name="reach"/> of one of your characters, with how many units of <paramref name="need"/>
    /// their real stock holds now (a squad shop's goods, or a building shop's stock containers that are loaded): town (site), trader, units.
    /// Shops far away aren't loaded, so only the town you are in (and its neighbours) is ever seen.
    /// </summary>
    public List<(int Site, string Trader, int Units)> ShopsStocking(World world, ItemNeed need, float reach) => Guard(Area.Items, new List<(int, string, int)>(), () =>
    {
        var table = world.Characters;
        var yours = new List<Vector2>();
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true })
                yours.Add(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z));
        var found = new List<(int, string, int)>();
        if (yours.Count == 0) return found;
        foreach (var squad in world.Squads.All)
        {
            if (squad.Shop is not { } shop || squad.Dead || squad.Town < 0 || !table.TryResolveNext(squad.Leader, out int ls)) continue;
            var at = new Vector2(table.Next[ls].Position.X, table.Next[ls].Position.Z);
            if (!yours.Any(y => Vector2.Distance(y, at) <= reach)) continue;
            var boxes = shop.Building is null ? [shop.Stock]
                : shop.Containers.Select(id => world.Fixtures.Find(id)?.Contents).OfType<Meitou.Simulation.Items.Inventory>().ToList();
            int units = 0;
            foreach (var box in boxes)
                foreach (var item in box.All())
                    if (Fits(item, need)) units += Math.Max(1, item.Quantity);
            if (units > 0) found.Add((squad.Town, table.NameOf(squad.Leader), units));
        }
        return found;
    });

    /// <summary>
    /// Makes sure the shops of town <paramref name="site"/> hold <paramref name="units"/> of <paramref name="record"/> between them: what is short
    /// goes into one shop's stock (a squad shop's goods, or the first loaded stock container of a building shop that takes it), the shop whose
    /// trader stands nearest the town first. -1: no shop of the town is loaded yet (try again later); else the units added (0: they had enough).
    /// </summary>
    /// <summary>Whether one of your characters stands within <paramref name="reach"/> of site <paramref name="site"/>'s centre.</summary>
    public bool YoursAtSite(World world, int site, float reach) => Site(site) is { } s && YoursNearPoint(world, s.At, reach);

    public int SeedStock(World world, int site, string record, int units, bool add = true) => Guard(Area.Items, -1, () =>
    {
        if (Site(site) is not { } where) return -1;
        var table = world.Characters;
        // The town's trade stock as it lies now: squad shops' goods, building shops' containers, and the stock containers of a trader's home
        // (a housed trader has no shop until a trade opens, but its home's containers hold what it will sell). Each box once.
        var seen = new HashSet<Meitou.Simulation.Items.Inventory>(ReferenceEqualityComparer.Instance);
        var boxes = new List<(Meitou.Simulation.Items.Inventory Box, bool Sells)>();
        foreach (var squad in world.Squads.All)
        {
            if (squad.Dead || !table.TryResolveNext(squad.Leader, out int ls)
                || Vector2.Distance(new Vector2(table.Next[ls].Position.X, table.Next[ls].Position.Z), where.At) > where.Radius + 500) continue;
            bool trader = squad.Shop is not null || RadiantQuestsMod.Items.TemplateChance.ContainsKey(squad.TemplateId);
            if (!trader) continue;
            bool sells = RadiantQuestsMod.Items.TemplateChance.TryGetValue(squad.TemplateId, out var at) && at.ContainsKey(record);
            var mine = new List<Meitou.Simulation.Items.Inventory>();
            if (squad.Shop is { Building: null } own) mine.Add(own.Stock);
            if (squad.Shop is { Building: not null } bs)
                mine.AddRange(bs.Containers.Select(id => world.Fixtures.Find(id)?.Contents).OfType<Meitou.Simulation.Items.Inventory>());
            if (squad.HomeBuilding is { } home)
                mine.AddRange(home.Fixtures.Where(f => f.HoldsShopStock).Select(f => world.Fixtures.Find(f.Id)?.Contents).OfType<Meitou.Simulation.Items.Inventory>());
            foreach (var box in mine)
                if (seen.Add(box)) boxes.Add((box, sells));
        }
        if (boxes.Count == 0) return -1;
        int have = 0;
        foreach (var (box, _) in boxes)
            foreach (var item in box.All())
                if (item.Record == record) have += Math.Max(1, item.Quantity);
        int missing = units - have;
        if (!add || missing <= 0) return 0;
        RadiantQuestsMod.Detail($"stock check at {where.Name.Trim()} (site {site}): {boxes.Count} stock box(es), {have} of {units} {record} there");
        // One unit at a time, into a box of a trader that sells it if there is one, so a full box or a stack limit doesn't lose the rest.
        var order = boxes.OrderByDescending(b => b.Sells).Select(b => b.Box).ToList();
        int added = 0;
        for (int u = 0; u < missing; u++)
        {
            if (data.Items.Create(record, 1) is not { } one) { RadiantQuestsMod.Log($"stock check: can't make {record}"); break; }
            if (!order.Any(b => b.Add(one))) break;
            added++;
        }
        if (added < missing) RadiantQuestsMod.Detail($"stock check at site {site}: only {added} of {missing} fitted in the shops");
        return added;
    });

    /// <summary>Your characters within <paramref name="reach"/> of <paramref name="at"/> who are on their feet (a quest's party), in slot order.</summary>
    public List<CharacterId> YoursStanding(World world, Vector2 at, float reach) => Guard(Area.People, new List<CharacterId>(), () =>
        [.. YoursWithin(world, at, reach).Where(y => Person(world, y.Id) is { Down: false, Taken: false }).Select(y => y.Id)]);

    List<(int Slot, CharacterId Id)> YoursWithin(World world, Vector2 at, float reach)
    {
        var table = world.Characters;
        var list = new List<(int, CharacterId)>();
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true }
                && Vector2.Distance(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z), at) <= reach)
                list.Add((s, table.IdOf(s)));
        return list;
    }

    /// <summary>Whether <paramref name="item"/> counts for a hand-in: the record and tag, and not stolen from <paramref name="refuseStolenFrom"/>.</summary>
    static bool Counts(Meitou.Simulation.Items.ItemInstance item, string record, string tag, int refuseStolenFrom) =>
        item.Record == record && TagOf(item) == tag && (refuseStolenFrom < 0 || item.StolenFrom != refuseStolenFrom);

    /// <summary>
    /// How many units of <paramref name="record"/> (with tag <paramref name="tag"/>, "" for ordinary ones) your characters within
    /// <paramref name="reach"/> of <paramref name="at"/> carry, bags included; units stolen from <paramref name="refuseStolenFrom"/> (a faction
    /// index; -1 none) don't count (that faction knows them as its own; goods stolen from anyone else are fine, his rule 2026-11-24).
    /// </summary>
    public int Carried(World world, Vector2 at, float reach, string record, string tag = "", int refuseStolenFrom = -1) => Guard(Area.Items, 0, () =>
    {
        int n = 0;
        foreach (var (s, _) in YoursWithin(world, at, reach))
            if (world.Characters.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All())
                    if (Counts(item, record, tag, refuseStolenFrom)) n += Math.Max(1, item.Quantity);
        return n;
    });

    /// <summary>
    /// How many units of <paramref name="record"/> (with <paramref name="tag"/>) all your characters carry, wherever they are (a quest's
    /// progress); the same stolen rule.
    /// </summary>
    public int CarriedAnywhere(World world, string record, string tag = "", int refuseStolenFrom = -1) =>
        Carried(world, Vector2.Zero, float.MaxValue, record, tag, refuseStolenFrom);

    /// <summary>
    /// Takes <paramref name="count"/> units of <paramref name="record"/> (with <paramref name="tag"/>) from your characters within
    /// <paramref name="reach"/> of <paramref name="at"/> (a hand-in), never more; nothing at all unless all of them are there. True when taken.
    /// </summary>
    public bool TakeCarried(World world, Vector2 at, float reach, string record, int count, string tag = "", int refuseStolenFrom = -1) =>
        Guard(Area.Items, false, () =>
    {
        if (Carried(world, at, reach, record, tag, refuseStolenFrom) < count) return false;
        int left = count;
        foreach (var (s, _) in YoursWithin(world, at, reach))
        {
            if (world.Characters.Cold(s)?.Inventory is not { } inv) continue;
            foreach (var item in inv.All().Where(i => Counts(i, record, tag, refuseStolenFrom)).ToList())
                while (left > 0 && inv.RemoveOne(item)) left--;
            if (left == 0) break;
        }
        return left == 0;
    });

    /// <summary>
    /// Gives <paramref name="quantity"/> of <paramref name="record"/> to <paramref name="to"/>, tagged <paramref name="tag"/>: into the inventory,
    /// and what does not fit on the ground at the character's feet (never lost). False when the record or the character is not there.
    /// </summary>
    public bool Give(World world, CharacterId to, string record, int quantity, string tag = "", int level = -1) => Guard(Area.Items, false, () =>
    {
        var table = world.Characters;
        if (!table.TryResolveNext(to, out int s) || table.Cold(s)?.Inventory is not { } inv) return false;
        if (data.Items.Create(record, Math.Max(1, quantity), Math.Max(0, level)) is not { } item) return false;
        SetTag(item, tag);
        if (level >= 0) item.Level = level;   // gear's grade (a rank reward)
        if (!inv.Add(item)) world.GroundItems.Drop(item, table.Next[s].Position, 0);
        return true;
    });

    /// <summary>
    /// Lays one <paramref name="record"/> tagged <paramref name="tag"/> on the ground at or near <paramref name="at"/> (the first walkable spot on
    /// small rings out from it: a camp's middle may be a building). False when the record is not there.
    /// </summary>
    public bool PlaceItem(World world, string record, Vector2 at, string tag) => Guard(Area.Items, false, () =>
    {
        if (data.Items.Create(record, 1) is not { } item) return false;
        SetTag(item, tag);
        var w = world.Walkability;
        var spot = at;
        for (float r = 0; r <= 400; r += 50)
        {
            bool found = false;
            for (int i = 0; i < 8 && !found; i++)
            {
                var p = at + new Vector2(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4)) * r;
                if (w.IsWalkable(p.X, p.Y)) { spot = p; found = true; }
            }
            if (found) break;
        }
        world.GroundItems.Drop(item, new Vector3(spot.X, w.TerrainHeight(spot.X, spot.Y) + 2, spot.Y), 0);
        return true;
    });

    /// <summary>One of your characters within <paramref name="reach"/> of <paramref name="at"/> (the nearest), or none.</summary>
    public CharacterId NearestYours(World world, Vector2 at, float reach) => Guard(Area.Items, CharacterId.None, () =>
    {
        var table = world.Characters;
        return YoursWithin(world, at, reach)
            .OrderBy(y => Vector2.Distance(new Vector2(table.Next[y.Slot].Position.X, table.Next[y.Slot].Position.Z), at))
            .Select(y => y.Id).DefaultIfEmpty(CharacterId.None).First();
    });

    /// <summary>Where an item tagged for a quest is now: who holds it (none on the ground), where, whether that is one of yours and alive.</summary>
    public readonly record struct TaggedItem(CharacterId Holder, Vector2 At, bool Yours, bool HolderAlive, bool OnGround);

    /// <summary>
    /// Finds the item tagged <paramref name="tag"/>: on your characters first, then on anyone in the world, then on the ground, then in containers. Null when it is
    /// nowhere (destroyed, or on someone not in the world now).
    /// </summary>
    public TaggedItem? FindTagged(World world, string tag) => Guard<TaggedItem?>(Area.Items, null, () =>
    {
        var table = world.Characters;
        TaggedItem? other = null;
        for (int s = 0; s < table.Next.Length; s++)
        {
            if (table.Cold(s) is not { Inventory: { } inv } cold || !inv.All().Any(i => TagOf(i) == tag)) continue;
            var at = new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z);
            bool yours = cold.IsPlayer || (data.PlayerFaction >= 0 && cold.Faction == data.PlayerFaction);
            var found = new TaggedItem(table.IdOf(s), at, yours, table.Next[s].Alive, false);
            if (yours) return found;
            other ??= found;
        }
        if (other is not null) return other;
        foreach (var g in world.GroundItems.All)
            if (TagOf(g.Item) == tag) return new TaggedItem(CharacterId.None, new Vector2(g.Position.X, g.Position.Z), false, false, true);
        // In a container (a chest, a storage box, a machine's storage; jail and shop stores too - audit M9): found, not in your hands, so
        // it is marked where it lies and never counted as lost.
        foreach (var f in world.Fixtures.All)
            if (f.Contents is { } box && box.All().Any(i => TagOf(i) == tag))
                return new TaggedItem(CharacterId.None, new Vector2(f.Position.X, f.Position.Z), false, false, false);
        foreach (var m in world.Machines.All)
            if (m.Storage is { } store && store.All().Any(i => TagOf(i) == tag))
                return new TaggedItem(CharacterId.None, new Vector2(m.Position.X, m.Position.Z), false, false, false);
        return null;
    });

    /// <summary>
    /// Takes from your characters (bags included) every item tagged with <paramref name="prefix"/> whose tag is not in <paramref name="live"/>:
    /// a quest item left over from a job the guild has no record of (his report, 2026-11-29: a parcel and no quest after a load). The count.
    /// </summary>
    public int RemoveOrphans(World world, string prefix, IReadOnlySet<string> live) => Guard(Area.Items, 0, () =>
    {
        var table = world.Characters;
        int n = 0;
        int Sweep(Meitou.Simulation.Items.Inventory inv, int depth)
        {
            int k = 0;
            foreach (var item in inv.All().ToList())
            {
                if (TagOf(item).StartsWith(prefix, StringComparison.Ordinal) && !live.Contains(TagOf(item)))
                {
                    while (inv.RemoveOne(item)) k++;
                    if (inv.All().Contains(item) && inv.Remove(item)) k++;
                    continue;
                }
                if (depth < 3 && item.Contents is { } inner) k += Sweep(inner, depth + 1);
            }
            return k;
        }
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true, Inventory: { } inv }) n += Sweep(inv, 0);
        return n;
    });

    /// <summary>Debug: what became of the platoon with key <paramref name="key"/>.</summary>
    public string PlatoonState(World world, ulong key) => Guard(Area.Groups, "?", () =>
        world.Platoons.All.FirstOrDefault(p => p.Key == key) is { } p
            ? $"id {p.Id} dead {p.Dead} tag '{TagOf(p)}' spawned {p.ModSpawned} size {p.Size} squad {p.SquadId} at {p.Position.X:0},{p.Position.Y:0}"
            : "no such platoon");

    /// <summary>A random name from the game's own name lists (null: the install has none).</summary>
    public string? RandomName(ulong roll, bool female) => Guard<string?>(Area.People, null, () => data.Appearances?.RandomName(female, roll));

    /// <summary>Gives <paramref name="c"/> the name <paramref name="name"/> (a courier's recipient the mod placed).</summary>
    public bool SetName(World world, CharacterId c, string name) => Guard(Area.People, false, () =>
    {
        if (!world.Characters.TryResolveNext(c, out int s) || world.Characters.Cold(s) is not { } cold) return false;
        cold.Name = name;
        return true;
    });

    /// <summary>Removes every item tagged <paramref name="tag"/> from everyone in the world and the ground (a quest's items when it ends).</summary>
    public int RemoveTagged(World world, string tag) => Guard(Area.Items, 0, () =>
    {
        var table = world.Characters;
        int n = 0;
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All().Where(i => TagOf(i) == tag).ToList())
                    if (inv.Remove(item)) n++;
        foreach (var g in world.GroundItems.All.Where(g => TagOf(g.Item) == tag).ToList())
            if (world.GroundItems.Take(g.Id) is not null) n++;
        return n;
    });

    // Targets judged by worth (his rule, 2026-11-24: "a katana worth at least X", judged by the game's own price for the item: its grade and,
    // for a weapon, its maker). The same price the game shows in an item's tooltip (Market.BaseValue: ItemValue at the item's gear level).

    PriceConstants? _prices;

    /// <summary>What the game says an item is worth (one of it): its record at its gear level, a weapon's maker included. 0 if unknown.</summary>
    public int WorthOf(Meitou.Simulation.Items.ItemInstance item) => Guard(Area.Items, 0, () =>
    {
        if (data.Db.Find(item.Record) is not { } record) return 0;
        _prices ??= PriceConstants.FromDatabase(data.Db);
        var maker = item.CompanyId.Length > 0 && data.Db.Find(item.CompanyId) is { Type: FcsRecordType.WeaponManufacturer } m ? m : null;
        return ItemValue.Of(data.Db, record, item.GearLevel, true, _prices, maker);
    });

    /// <summary>
    /// What counts for a hand-in: one of <paramref name="Records"/>, worth at least <paramref name="MinWorth"/> (0: any), tagged
    /// <paramref name="Tag"/> ("" ordinary), and not stolen from <paramref name="RefuseStolenFrom"/> (a faction index, -1 none).
    /// </summary>
    public sealed record ItemNeed(IReadOnlySet<string> Records, int MinWorth = 0, string Tag = "", int RefuseStolenFrom = -1);

    bool Fits(Meitou.Simulation.Items.ItemInstance item, ItemNeed need) =>
        need.Records.Contains(item.Record) && TagOf(item) == need.Tag && (need.RefuseStolenFrom < 0 || item.StolenFrom != need.RefuseStolenFrom)
        && (need.MinWorth <= 0 || WorthOf(item) >= need.MinWorth);

    /// <summary>How many units that fit <paramref name="need"/> your characters within <paramref name="reach"/> of <paramref name="at"/> carry.</summary>
    public int Carried(World world, Vector2 at, float reach, ItemNeed need) => Guard(Area.Items, 0, () =>
    {
        int n = 0;
        foreach (var (s, _) in YoursWithin(world, at, reach))
            if (world.Characters.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All())
                    if (Fits(item, need)) n += Math.Max(1, item.Quantity);
        return n;
    });

    /// <summary>The same, wherever your characters are.</summary>
    public int CarriedAnywhere(World world, ItemNeed need) => Carried(world, Vector2.Zero, float.MaxValue, need);

    /// <summary>
    /// The worth of the best item of <paramref name="records"/> your characters carry (worth ignored in the match), 0 for none: the journal's
    /// "your best: X" for a worth target.
    /// </summary>
    public int BestCarried(World world, ItemNeed need) => Guard(Area.Items, 0, () =>
    {
        int best = 0;
        var any = need with { MinWorth = 0 };
        foreach (var (s, _) in YoursWithin(world, Vector2.Zero, float.MaxValue))
            if (world.Characters.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All())
                    if (Fits(item, any)) best = Math.Max(best, WorthOf(item));
        return best;
    });

    /// <summary>
    /// Takes <paramref name="count"/> units that fit <paramref name="need"/> from your characters within <paramref name="reach"/> of
    /// <paramref name="at"/>, the least worth first (so a better one you carry is kept), all or nothing. Returns the worth of each unit taken
    /// (empty when nothing was taken).
    /// </summary>
    public List<int> TakeCarried(World world, Vector2 at, float reach, ItemNeed need, int count) => Guard(Area.Items, new List<int>(), () =>
    {
        var worths = new List<int>();
        var found = new List<(Meitou.Simulation.Items.Inventory Inv, Meitou.Simulation.Items.ItemInstance Item, int Worth)>();
        foreach (var (s, _) in YoursWithin(world, at, reach))
            if (world.Characters.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All().Where(i => Fits(i, need) && !Worn(inv, i)).ToList())
                    found.Add((inv, item, WorthOf(item)));
        if (found.Sum(f => Math.Max(1, f.Item.Quantity)) < count) return worths;
        foreach (var (inv, item, worth) in found.OrderBy(f => f.Worth))
            while (worths.Count < count && inv.RemoveOne(item)) worths.Add(worth);
        return worths;
    });

    /// <summary>
    /// Items one of yours carries that a hand-in could take, alike ones together (the same item, holder, worth and marks: one line of the pick
    /// window): who has them, the items, their worth (one), units in all, worn, stolen mark.
    /// </summary>
    public sealed record Offered(CharacterId Who, IReadOnlyList<Meitou.Simulation.Items.ItemInstance> Items, string Name, string Holder, int Worth,
        int Units, bool Worn, int StolenFrom)
    {
        /// <summary>Where its items sit in the holder's inventory window (Inventory.Shown's index, the cell's InventoryItemView.Index).</summary>
        public IReadOnlyList<int> Cells { get; init; } = [];

        /// <summary>
        /// Where each of its items lies (section and square): the inventory screen marks a cell only when the item there is still this one
        /// (his report: moving an item over a marked one moved the mark to the newcomer).
        /// </summary>
        public IReadOnlyList<(string Section, int X, int Y)> Spots { get; init; } = [];

        /// <summary>A key that stays the same while the item stays where it is (holder, item, square): picks keep to it across refreshes.</summary>
        public string Id => $"{Who.Slot}.{Who.Generation}|{Items[0].Record}|{Items[0].Section}|{Items[0].X}|{Items[0].Y}";
    }

    /// <summary>Every item of <paramref name="records"/> (untagged) your characters within <paramref name="reach"/> of <paramref name="at"/> carry, bags included, alike ones together.</summary>
    public List<Offered> Offer(World world, Vector2 at, float reach, IReadOnlySet<string> records) => Guard(Area.Items, new List<Offered>(), () =>
    {
        var list = new List<Offered>();
        foreach (var (s, id) in YoursWithin(world, at, reach))
            if (world.Characters.Cold(s) is { Inventory: { } inv } cold)
            {
                var cells = new Dictionary<Meitou.Simulation.Items.ItemInstance, int>(ReferenceEqualityComparer.Instance);
                foreach (var (index, item) in inv.Shown()) cells.TryAdd(item, index);
                // One line per item (a stack is one): each is picked on its own (partial hand-ins, his rule 2026-11-25).
                foreach (var g in inv.All().Where(i => records.Contains(i.Record) && TagOf(i).Length == 0 && i.ModTag.Length == 0)   // (not ours, nor another mod's marked item)
                    .GroupBy(i => (Item: i, i.Record, Worth: WorthOf(i), Worn: Worn(inv, i), i.StolenFrom)))
                    list.Add(new Offered(id, [.. g], data.Db.Find(g.Key.Record)?.Name?.Trim() ?? g.Key.Record, cold.Name, g.Key.Worth,
                        g.Sum(i => Math.Max(1, i.Quantity)), g.Key.Worn, g.Key.StolenFrom)
                    {
                        Cells = [.. g.Where(cells.ContainsKey).Select(i => cells[i])],
                        Spots = [.. g.Select(i => (i.Section, i.X, i.Y))],
                    });
            }
        return list;
    });


    /// <summary>Whether <paramref name="item"/> is worn (in one of <paramref name="inv"/>'s equipment slots, the backpack itself aside).</summary>
    static bool Worn(Meitou.Simulation.Items.Inventory inv, Meitou.Simulation.Items.ItemInstance item) =>
        inv.Items.Contains(item) && item.Section != "backpack_attach" && Meitou.Simulation.Items.InventoryCommands.IsEquipmentSection(item.Section);

    /// <summary>
    /// Takes <paramref name="count"/> units from the picked items, in the order picked (never a worn one), all or nothing. Returns the worth
    /// of each unit taken (empty when not all could be).
    /// </summary>
    public List<int> TakePicked(World world, IReadOnlyList<Offered> picked, int count) => Guard(Area.Items, new List<int>(), () =>
    {
        var worths = new List<int>();
        var live = new List<(Meitou.Simulation.Items.Inventory Inv, Meitou.Simulation.Items.ItemInstance Item, int Worth)>();
        foreach (var o in picked)
            if (world.Characters.TryResolveNext(o.Who, out int s) && world.Characters.Cold(s)?.Inventory is { } inv)
            {
                var all = inv.All().ToHashSet();
                foreach (var item in o.Items)
                    if (all.Contains(item) && !Worn(inv, item)) live.Add((inv, item, o.Worth));
            }
        if (live.Sum(l => Math.Max(1, l.Item.Quantity)) < count) return worths;
        foreach (var (inv, item, worth) in live)
            while (worths.Count < count && inv.RemoveOne(item)) worths.Add(worth);
        return worths;
    });

    #endregion

    #region Regions, relations, money

    /// <summary>The region (BIOME_GROUP id) at a point, or null.</summary>
    public string? Region(Vector2 at) => Guard(Area.Regions, null, () => data.BiomeGroupAt(at));

    public bool Hostile(int a, int b) => Guard(Area.Relations, false, () => a >= 0 && b >= 0 && data.Relations.IsHostile(a, b));

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> are the same faction or allies now (the game's ally line).</summary>
    public bool Ally(int a, int b) => Guard(Area.Relations, false, () => a >= 0 && b >= 0 && data.Relations.IsAlly(a, b));

    public float Relation(int a, int b) => Guard(Area.Relations, 0f, () => a >= 0 && b >= 0 ? data.Relations.Get(a, b) : 0f);

    /// <summary>Changes <paramref name="faction"/>'s relation with you through the game's own path (its threshold messages included).</summary>
    public void ChangeRelation(World world, int faction, int delta, string why) => Guard(Area.Relations, 0, () =>
    {
        if (delta == 0 || faction < 0 || data.PlayerFaction < 0) return 0;
        Meitou.Simulation.Factions.PlayerRelations.Add(world, data.Relations, faction, data.PlayerFaction, delta,
            new Meitou.Simulation.Factions.RelationCause(Meitou.Simulation.Factions.RelationCauseType.Dialogue, CharacterId.None), why);
        return 0;
    });

    public void Pay(World world, long cats) => world.Player.Money += cats;

    #endregion

    #region Ambush orders

    // A courier's ambush (his rules, 2026-11-24): the group is held in the mod's name (saved with its goal; released by Meitou if the mod is
    // gone), its stand-in follows the courier off screen, and once loaded its members are ordered to run to the courier and attack, or to
    // search the last place they knew of a sneaking courier they cannot see. Serial phases only (the guild's Schedule).

    const string ModId = "radiantquests";

    /// <summary>
    /// The mod's own tag on a group (Meitou's per-mod tags, audit M29: the shared ModTag is every mod's, so another could overwrite ours); a
    /// save from before keeps the shared tag, which counts while it is one of ours.
    /// </summary>
    static string TagOf(Meitou.Simulation.Factions.Platoon p) =>
        p.ModTags.TryGetValue(ModId, out string? t) ? t : p.ModTag.StartsWith("radiantquests:", StringComparison.Ordinal) ? p.ModTag : "";

    /// <summary>Sets the mod's own tag on a group ("" removes it), and clears an old shared tag of ours.</summary>
    static void SetTag(Meitou.Simulation.Factions.Platoon p, string tag)
    {
        if (tag.Length == 0) p.ModTags.Remove(ModId);
        else p.ModTags[ModId] = tag;
        if (p.ModTag.StartsWith("radiantquests:", StringComparison.Ordinal)) p.ModTag = "";
    }

    /// <summary>The mod's own tag on an item (per-mod, audit M29); an old shared tag of ours still counts.</summary>
    static string TagOf(Meitou.Simulation.Items.ItemInstance item) =>
        item.TagOf(ModId) is { Length: > 0 } t ? t : item.ModTag.StartsWith("radiantquests:", StringComparison.Ordinal) ? item.ModTag : "";

    /// <summary>Sets the mod's own tag on an item ("" removes it), and clears an old shared tag of ours.</summary>
    static void SetTag(Meitou.Simulation.Items.ItemInstance item, string tag)
    {
        item.SetTag(ModId, tag);
        if (item.ModTag.StartsWith("radiantquests:", StringComparison.Ordinal)) item.ModTag = "";
    }

    Meitou.Simulation.Aggro.AggroSystem? _aggro;

    /// <summary>Takes or gives back the mod's hold on a group. True when done.</summary>
    public bool Hold(World world, int platoonId, bool held) => Guard(Area.Orders, false, () =>
        PopulationSystem.HoldPlatoon(world, platoonId, ModId, held));

    /// <summary>Sends a held group's stand-in after <paramref name="c"/> (off screen; Meitou follows the character's last position).</summary>
    public bool SendAfter(World world, int platoonId, CharacterId c) => Guard(Area.Orders, false, () =>
        PopulationSystem.SendPlatoon(world, platoonId, ModId, c));

    /// <summary>The standing members of a group (not down, not carried), none when it is not loaded.</summary>
    public List<CharacterId> StandingIds(World world, int platoonId) => Guard(Area.Orders, new List<CharacterId>(), () =>
    {
        var list = new List<CharacterId>();
        if (world.Platoons.Find(platoonId) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } squad) return list;
        foreach (var m in squad.Members)
            if (world.Characters.TryResolveNext(m, out int s) && world.Characters.Next[s].Alive && world.Characters.Cold(s) is { } cold
                && cold.Medical is not { Incapacitated: true } && cold.CarriedBy == CharacterId.None)
                list.Add(m);
        return list;
    });

    /// <summary>Whether <paramref name="c"/> is fighting now.</summary>
    public bool Fighting(World world, CharacterId c) =>
        world.Characters.TryResolveNext(c, out int s) && world.Characters.Cold(s) is { InCombat: true };

    /// <summary>Where <paramref name="c"/> stands (ground X, Z), or null.</summary>
    public Vector2? At(World world, CharacterId c) =>
        world.Characters.TryResolveNext(c, out int s) ? new Vector2(world.Characters.Next[s].Position.X, world.Characters.Next[s].Position.Z) : null;

    /// <summary>
    /// Whether <paramref name="c"/> is sneaking and no one has spotted them (the game's own stealth: no looker's spot meter on them), so an
    /// ambush has lost sight of them.
    /// </summary>
    public bool Hidden(World world, CharacterId c) => Guard(Area.Orders, false, () =>
    {
        if (!world.Characters.TryResolveNext(c, out int s) || world.Characters.Cold(s) is not { } cold) return false;
        if ((cold.Orders & Meitou.Simulation.Player.CharacterOrders.Sneak) == 0) return false;
        _aggro ??= world.Systems.OfType<Meitou.Simulation.Aggro.AggroSystem>().FirstOrDefault();
        return _aggro?.Unseen(world.Characters, c) ?? false;
    });

    /// <summary>Whether <paramref name="c"/> is down (knocked out, dying, dead) or being carried off.</summary>
    public bool DownOrCarried(World world, CharacterId c) =>
        world.Characters.TryResolveNext(c, out int s) && world.Characters.Cold(s) is { } cold
        && (cold.Medical is { Incapacitated: true } || !world.Characters.Next[s].Alive || cold.CarriedBy != CharacterId.None);

    /// <summary>Orders <paramref name="who"/> to attack <paramref name="target"/> (the game's own attack order); returns Meitou's answer.</summary>
    public string OrderAttack(World world, CharacterId who, CharacterId target) => Guard(Area.Orders, "off", () =>
        world.GiveOrder(who, Meitou.Data.Gameplay.Ai.TaskType.FocusedMeleeAttack, target).ToString());

    /// <summary>Orders <paramref name="who"/> to walk to a point (closing in, or a search); returns Meitou's answer.</summary>
    public string OrderMove(World world, CharacterId who, Vector2 point) => Guard(Area.Orders, "off", () =>
    {
        float y = world.Characters.TryResolveNext(who, out int s) ? world.Characters.Next[s].Position.Y : 0;
        return world.GiveOrder(who, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: new Vector3(point.X, y, point.Y)).ToString();
    });

    /// <summary>Orders <paramref name="who"/> to loot <paramref name="target"/> (the game's own loot: the animation).</summary>
    public void OrderLoot(World world, CharacterId who, CharacterId target) => Guard(Area.Orders, 0, () =>
    {
        world.GiveOrder(who, Meitou.Data.Gameplay.Ai.TaskType.LootTarget, target);
        return 0;
    });

    /// <summary>Moves every item tagged <paramref name="tag"/> into <paramref name="to"/>'s inventory (the ground if it does not fit).</summary>
    public bool MoveTagged(World world, string tag, CharacterId to) => Guard(Area.Items, false, () =>
    {
        var table = world.Characters;
        if (!table.TryResolveNext(to, out int dest) || table.Cold(dest)?.Inventory is not { } into) return false;
        var moved = new List<Meitou.Simulation.Items.ItemInstance>();
        for (int s = 0; s < table.Next.Length; s++)
            if (s != dest && table.Cold(s)?.Inventory is { } inv)
                foreach (var item in inv.All().Where(i => TagOf(i) == tag).ToList())
                    if (inv.Remove(item)) moved.Add(item);
        foreach (var item in moved)
            if (!into.Add(item)) world.GroundItems.Drop(item, table.Next[dest].Position, 0);
        return moved.Count > 0;
    });

    #endregion

    /// <summary>Test channel only: <paramref name="count"/> new recruits of your squad leader's kind, beside them. How many came.</summary>
    public int TestRecruit(World world, int count) => Guard(Area.Spawning, 0, () =>
    {
        if (population is null) return 0;
        var table = world.Characters;
        for (int s = 0; s < table.Next.Length; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true } cold || cold.SquadId < 0) continue;
            var at = table.Next[s].Position;
            int made = 0;
            for (int i = 0; i < count; i++)
                if (!population.SpawnIntoPlayerSquad(world, cold.SquadId, cold.RecordId, new Vector2(at.X + 30 + 25 * i, at.Z + 20)).IsNone) made++;
            return made;
        }
        return 0;
    });

    /// <summary>Test channel only: how many living characters you have (every squad).</summary>
    public int TestYoursCount(World world) => Guard(Area.People, 0, () =>
    {
        var table = world.Characters;
        int n = 0;
        for (int s = 0; s < table.Next.Length; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true }) n++;
        return n;
    });

    #region Big missions (his design, 2026-11-30)

    /// <summary>A site's kind, owner (faction string id, "" none) and roughly how many fighters live there (its residents' squads), as it is now.</summary>
    public (Meitou.Data.Gameplay.TownType Type, string Owner, int Defenders)? SiteFacts(int index) =>
        Guard<(Meitou.Data.Gameplay.TownType, string, int)?>(Area.Towns, null, () =>
    {
        if (index < 0 || index >= data.Sites.Count) return null;
        var town = data.Sites[index].Town;
        int n = 0;
        foreach (var link in town.Residents)
        {
            if (data.Db.Find(link.Id) is not { Type: FcsRecordType.SquadTemplate } rec) continue;
            SquadTemplate t;
            try { t = SquadTemplate.From(rec); } catch { continue; }
            if (t.IsTrader) continue;
            // A squad's usual size: its leader plus the middle of each member line's count range (v0..v1), both halves; the town's link may
            // ask for several such squads (its v0).
            double size = (t.Leader is null ? 0 : 1) + t.Squad.Concat(t.Squad2).Sum(m => (Math.Max(0, m.V0) + Math.Max(m.V0, m.V1)) / 2.0);
            n += (int)Math.Round(Math.Max(1, size) * Math.Max(1, link.V0));
        }
        return (town.Type, town.Faction ?? "", n);
    });

    /// <summary>The standing people of group <paramref name="platoonId"/> (ids), for orders.</summary>
    public List<CharacterId> Standing(World world, int platoonId) => Guard(Area.People, new List<CharacterId>(), () =>
        [.. Members(world, platoonId).Where(m => !m.Down && !m.Taken).Select(m => m.Id)]);

    /// <summary>
    /// Big missions: each of <paramref name="fighters"/> is told to attack the nearest of <paramref name="targets"/> (lasting ids), with the
    /// player's own attack order (TaskType.MeleeAttack through World.GiveOrder). How many were ordered.
    /// </summary>
    public int OrderAttack(World world, IReadOnlyList<CharacterId> fighters, IReadOnlyList<ulong> targets, int side, bool force = false) => Guard(Area.Orders, 0, () =>
    {
        var table = world.Characters;
        // Never one of yours, and only someone the allies' faction is at war with (his report, 2026-11-30: an ally was sent at one of your
        // recruits): checked here, right before every order, whatever the list says.
        var foes = targets.Select(l => world.LastingIds.Find(new LastingId(l)))
            .Where(c => !c.IsNone && table.TryResolveNext(c, out int s) && table.Next[s].Alive && table.Cold(s) is { IsPlayer: false } cold
                && cold.Faction != data.PlayerFaction && side >= 0 && data.Relations.IsHostile(side, cold.Faction))
            .ToList();
        if (foes.Count == 0) return 0;
        // Spread out (his rule, 2026-11-30: never all on one man, they would bunch up): each takes the nearest defender with the fewest of
        // them on him already (at most 2 while others are free); one already within reach of a defender is left to his fight.
        // (One pass per ally over positions read once: the same picks as the sorted search, without sorting every defender for every ally -
        // his report: a frame spike at each wave of orders in the Stack battle.)
        var pos = foes.Select(c => table.TryResolveNext(c, out int s) ? table.Next[s].Position : new Vector3(float.MaxValue)).ToArray();
        var on = new int[foes.Count];
        var verdicts = new Dictionary<string, int>(StringComparer.Ordinal);
        float engaged2 = Engaged * Engaged;
        int n = 0;
        foreach (var f in fighters.OrderBy(c => c.Slot))
        {
            if (!table.TryResolveNext(f, out int fs)) continue;
            var at = table.Next[fs].Position;
            // One already carrying out an order is left to it (his Stack test: re-ordering every look restarted their long walk, and they
            // stood far out); only the idle (an empty order queue: done, or their target down) get a new one.
            if (!force && table.Cold(fs) is { } fc && fc.OrderQueue.Count > 0) continue;
            if (!force)
            {
                bool busy = false;
                for (int i = 0; i < pos.Length && !busy; i++) busy = Vector3.DistanceSquared(pos[i], at) <= engaged2;
                if (busy) continue;
            }
            int least = int.MaxValue;
            bool allTwo = true;
            for (int i = 0; i < on.Length; i++) { least = Math.Min(least, on[i]); allTwo &= on[i] >= 2; }
            int pick = -1;
            float best = float.MaxValue;
            for (int i = 0; i < foes.Count; i++)
            {
                if (!(on[i] <= Math.Max(least, 1) && on[i] < 2 || allTwo)) continue;
                float d = Vector3.DistanceSquared(pos[i], at);
                if (pick < 0 || on[i] < on[pick] || on[i] == on[pick] && (d < best || d == best && foes[i].Slot < foes[pick].Slot)) { pick = i; best = d; }
            }
            if (pick < 0) continue;
            on[pick]++;
            var check = world.GiveOrder(f, Meitou.Data.Gameplay.Ai.TaskType.MeleeAttack, foes[pick]);
            string v = check.Verdict + (check.Why is { Length: > 0 } why ? ": " + why : "");
            verdicts[v] = verdicts.GetValueOrDefault(v) + 1;
            n++;
        }
        if (verdicts.Count > 0) RadiantQuestsMod.Detail("ally attack orders: " + string.Join(", ", verdicts.Select(kv => $"{kv.Value} {kv.Key}")));
        return n;
    });

    /// <summary>
    /// Ends any contract a squad tagged <paramref name="tag"/> runs against one of your characters (the game's EndContract command) and drops
    /// its members' picked assaults on yours. How many squads were calmed.
    /// </summary>
    public int CalmAllies(World world, string tag) => Guard(Area.Orders, 0, () =>
    {
        var table = world.Characters;
        bool Yours(CharacterId c) => !c.IsNone && table.TryResolveNext(c, out int s) && table.Cold(s) is { } cold
            && (cold.IsPlayer || cold.Faction == data.PlayerFaction);
        var combat = world.Systems.OfType<Meitou.Simulation.Combat.CombatSystem>().FirstOrDefault();
        var talk = world.Systems.OfType<Meitou.Simulation.Dialogue.DialogueSystem>().FirstOrDefault();
        var mine = new List<(int Slot, CharacterId Id)>();
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true }) mine.Add((s, table.IdOf(s)));
        bool Fights(CharacterId c) => combat is not null && combat.StateOf(c) is { Fighting: true } st
            && st.TargetSlot >= 0 && st.TargetSlot < table.Next.Length && table.Cold(st.TargetSlot) is { } tc && (tc.IsPlayer || tc.Faction == data.PlayerFaction);
        int n = 0;
        foreach (var p in world.Platoons.All)
        {
            if (TagOf(p) != tag || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) continue;
            bool calmed = false;
            if (squad.Ai is { } board && Yours(board.MissionTarget))
            {
                world.Defer(new Meitou.Simulation.Ai.EndContract(squad.Id) { Tick = world.Tick + 1 });
                calmed = true;
            }
            foreach (var m in squad.Members)
            {
                if (!table.TryResolveNext(m, out int ms) || table.Cold(ms) is not { } mc) continue;
                if (mc.Ai is { } mind && Yours(mind.AssaultTarget))
                {
                    mind.AssaultTarget = CharacterId.None;
                    calmed = true;
                }
                // An order aimed at one of yours (the "ordered assault" a greeting from the game data puts in the queue): replaced by a stop
                // where they stand; the raid sends them back at the defenders right after.
                // An order aimed at one of yours, or a fight with one of yours under way (however it began: a greeting's assault, a stray
                // blow, "protect allies"): stopped where they stand; the raid sends them back at the defenders right after.
                if (mc.OrderQueue.Any(o => Yours(o.Target)) || Fights(m))
                {
                    var at = table.Next[ms].Position;
                    world.GiveOrder(m, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: at);
                    calmed = true;
                }
            }
            // ... and the grudge is dropped both ways (the game's own forgiving, as a cage release does: the TEMP_ENEMY, criminal and
            // aggressor marks cleared in the memory of the squad, its faction's squads and allies in sight), so neither side's "attacking
            // enemies" or "protect allies" keeps it going (his report: the Outlaws aggroed again after the order was cancelled).
            if (calmed && talk is not null)
            {
                int observer = squad.Members.Select(m => table.TryResolveNext(m, out int os) ? os : -1).FirstOrDefault(x => x >= 0, -1);
                foreach (var (slot, id) in mine)
                {
                    if (observer >= 0) talk.Forgive(world, observer, id);
                    foreach (var m in squad.Members) talk.Forgive(world, slot, m);
                }
            }
            if (calmed) { n++; RadiantQuestsMod.Log($"allies of {tag}: a squad turned on your people (a contract or assault from the game data); called off"); }
        }
        return n;
    });

    /// <summary>Holds (or lets go) every group tagged <paramref name="tag"/> in this mod's name: off screen they stay put (Meitou's named hold, saved).</summary>
    public void HoldTagged(World world, string tag, bool held) => Guard(Area.Groups, 0, () =>
    {
        string mod = RadiantQuestsMod.Context?.Id ?? "radiantquests";
        foreach (var p in world.Platoons.All.Where(p => TagOf(p) == tag).ToList())
            PopulationSystem.HoldPlatoon(world, p.Id, mod, held);
        return 0;
    });

    /// <summary>
    /// A few orders a tick (his rule, 2026-11-30: a wave of hundreds of orders in one tick spiked the frame; spread them): the idle allies of
    /// <paramref name="tag"/> (an empty order queue), taken in turn from a point that moves each tick, at most <paramref name="budget"/>:
    /// each is sent at the nearest of <paramref name="foes"/> with the fewest allies already on him (at most 2 while others are free; the count
    /// read from the allies' own orders), or, with no defender seen yet, walked into the place. Never one of yours, only a foe its faction is at
    /// war with. How many orders were given.
    /// </summary>
    public int OrderAlliesTick(World world, string tag, IReadOnlyList<ulong> foeIds, Vector2 place, float inside, int budget) => Guard(Area.Orders, 0, () =>
    {
        var table = world.Characters;
        var allies = new List<(CharacterId Id, int Slot, int Faction)>();
        foreach (var p in world.Platoons.All)
        {
            if (TagOf(p) != tag || p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) continue;
            foreach (var m in squad.Members)
                if (table.TryResolveNext(m, out int s) && table.Next[s].Alive && table.Cold(s) is { IsPlayer: false, Medical.Incapacitated: false } c
                    && c.CarriedBy.IsNone)
                    allies.Add((m, s, c.Faction));
        }
        if (allies.Count == 0) return 0;
        allies.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        var foes = foeIds.Select(l => world.LastingIds.Find(new LastingId(l)))
            .Where(c => !c.IsNone && table.TryResolveNext(c, out int s) && table.Next[s].Alive && table.Cold(s) is { IsPlayer: false } cold
                && cold.Faction != data.PlayerFaction)
            .ToList();
        var pos = foes.Select(c => table.TryResolveNext(c, out int s) ? table.Next[s].Position : new Vector3(float.MaxValue)).ToArray();
        var fac = foes.Select(c => table.TryResolveNext(c, out int s) && table.Cold(s) is { } fc ? fc.Faction : -1).ToArray();
        // How many allies are already on each foe (their orders' targets).
        var on = new int[foes.Count];
        var index = new Dictionary<CharacterId, int>();
        for (int i = 0; i < foes.Count; i++) index[foes[i]] = i;
        foreach (var a in allies)
            if (table.Cold(a.Slot) is { } ac && ac.OrderQueue.Count > 0 && index.TryGetValue(ac.OrderQueue[0].Target, out int fi)) on[fi]++;
        float engaged2 = Engaged * Engaged, inside2 = inside * inside;
        var combat = world.Systems.OfType<Meitou.Simulation.Combat.CombatSystem>().FirstOrDefault();
        int given = 0, start = (int)(world.Tick % allies.Count);
        for (int k = 0; k < allies.Count && given < budget; k++)
        {
            var (id, slot, faction) = allies[(start + k) % allies.Count];
            // Each ally is looked at once a second (his Stack test: re-ordering the same men every tick re-planned their paths and the frame
            // time climbed to 265 ms), and one the game has fighting someone is left to it.
            if ((slot + world.Tick) % LookEvery != 0) continue;
            if (table.Cold(slot) is not { } me || me.OrderQueue.Count > 0) continue;   // carrying out an order: left to it
            if (combat is not null && combat.StateOf(id).Fighting) continue;
            var at = table.Next[slot].Position;
            if (foes.Count == 0)
            {
                // None seen yet: into the place (once there, they wait for the defenders to show).
                if (Vector2.DistanceSquared(new Vector2(at.X, at.Z), place) <= inside2) continue;
                double a = slot * 2.399;
                var p = place + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * (60 + slot % 40 * 15);
                world.GiveOrder(id, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: new Vector3(p.X, at.Y, p.Y));
                given++;
                continue;
            }
            bool busy = false;
            for (int i = 0; i < pos.Length && !busy; i++) busy = Vector3.DistanceSquared(pos[i], at) <= engaged2;
            if (busy) continue;   // in a fight already
            int least = int.MaxValue;
            bool allTwo = true;
            for (int i = 0; i < on.Length; i++) { least = Math.Min(least, on[i]); allTwo &= on[i] >= 2; }
            int pick = -1;
            float best = float.MaxValue;
            for (int i = 0; i < foes.Count; i++)
            {
                if (faction < 0 || fac[i] < 0 || !data.Relations.IsHostile(faction, fac[i])) continue;
                if (!(on[i] <= Math.Max(least, 1) && on[i] < 2 || allTwo)) continue;
                float d = Vector3.DistanceSquared(pos[i], at);
                if (pick < 0 || on[i] < on[pick] || on[i] == on[pick] && (d < best || d == best && foes[i].Slot < foes[pick].Slot)) { pick = i; best = d; }
            }
            if (pick < 0) continue;
            on[pick]++;
            world.GiveOrder(id, Meitou.Data.Gameplay.Ai.TaskType.MeleeAttack, foes[pick]);
            given++;
        }
        return given;
    });

    /// <summary>Tells <paramref name="who"/> to walk to <paramref name="to"/> (the player's move command, spread round the point).</summary>
    public void OrderMove(World world, IReadOnlyList<CharacterId> who, Vector2 to) => Guard(Area.Orders, 0, () =>
    {
        var table = world.Characters;
        var moves = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        foreach (var c in who)
        {
            if (!table.TryResolveNext(c, out int s) || table.Cold(s) is not { IsPlayer: false }) continue;
            double a = i++ * 2.399;   // spread out (golden angle), not one heap
            var p = to + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * (60 + 15 * i);
            var check = world.GiveOrder(c, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: new Vector3(p.X, table.Next[s].Position.Y, p.Y));
            string v = check.Verdict + (check.Why is { Length: > 0 } why ? ": " + why : "");
            moves[v] = moves.GetValueOrDefault(v) + 1;
        }
        if (moves.Count > 0) RadiantQuestsMod.Detail("ally move orders: " + string.Join(", ", moves.Select(kv => $"{kv.Value} {kv.Key}")));
        return 0;
    });

    /// <summary>How often (ticks) each ally is looked at for a new order.</summary>
    const int LookEvery = 30;

    /// <summary>How near a defender an ally counts as already in a fight (left to it).</summary>
    const float Engaged = 250;

    /// <summary>How many buildings Meitou knows at site <paramref name="index"/> (0: not laid out yet).</summary>
    public int SiteBuildings(int index) => Guard(Area.Groups, 0, () => index >= 0 && index < data.Sites.Count ? data.Sites[index].Buildings.Count : 0);

    readonly Dictionary<string, bool> _armed = new(StringComparer.Ordinal);

    /// <summary>Whether a CHARACTER record carries a weapon (its "weapons" list): a fighter, not a civilian (cached; the data doesn't change).</summary>
    public bool Armed(string record)
    {
        lock (_armed)
        {
            if (_armed.TryGetValue(record, out bool a)) return a;
            a = false;
            try { a = data.Db.Find(record) is { } r && r.GetReferences("weapons").Any(w => w.Values.Value0 > 0); } catch { }
            return _armed[record] = a;
        }
    }

    /// <summary>The armed people a squad template usually holds: its leader, the middle of each member line's range, and its random picks.</summary>
    double ArmedIn(SquadTemplate t)
    {
        // (The data's count range: v0 alone when v1 is 0 or 100 - "100" is no upper end, not a hundred people; else the middle.)
        static double Count(RecordLink l) => l.V1 == 0 || l.V1 == 100 ? Math.Max(1, l.V0) : (Math.Max(1, l.V0) + Math.Max(1, l.V1)) / 2.0;
        double n = t.Leader is { } l && Armed(l.Id) ? 1 : 0;
        foreach (var m in t.Squad.Concat(t.Squad2))
            if (Armed(m.Id)) n += Count(m);
        if (t.ChooseFrom.Count > 0 && t.NumRandomChars + t.NumRandomCharsMax > 0)
            n += (t.NumRandomChars + Math.Max(t.NumRandomChars, t.NumRandomCharsMax)) / 2.0
                * t.ChooseFrom.Count(c => Armed(c.Id)) / t.ChooseFrom.Count;
        return n;
    }

    /// <summary>
    /// How many armed people live at site <paramref name="index"/> on the side of <paramref name="defends"/> (his rule, 2026-11-30: count the place's
    /// defenders accurately): the town's resident entries housed in its REAL buildings by the game's own rule (ResidentHomes.Assign, as a load
    /// does), each home's squad and housemates, counting those of factions <paramref name="defends"/> says fight for the place. Civilians
    /// (no weapon) are left out: they may join a fight but needn't be beaten.
    /// </summary>
    /// <summary>
    /// A loaded town's ROAMING POOL, as Meitou keeps it (PopulationSystem.FillPools, his report 2026-11-30: Deadcat's 127 bandits): squads of
    /// its TOWN "roaming squads" list (each at most its v0 at once), of the town's faction, topped up to RoamingShare x the faction's roaming
    /// population x the population multiplier members. Armed people per template, when the town's faction defends the place.
    /// </summary>
    Dictionary<string, double> RoamingDefenders(int index, Func<int, bool> defends)
    {
        var by = new Dictionary<string, double>(StringComparer.Ordinal);
        if (population is null || index < 0 || index >= data.Sites.Count) return by;
        var town = data.Sites[index].Town;
        int f = index < data.SiteFactions.Count ? data.SiteFactions[index] : -1;
        if (town.RoamingSquads.Count == 0 || f < 0 || f >= data.Factions.Count || !defends(f)) return by;
        var set = population.Settings;
        double cap = Math.Floor(set.RoamingShare * data.Factions[f].RoamingPopulation * set.PopulationMultiplier);
        var entries = new List<(string Id, double Members, double ArmedShare)>();
        foreach (var e in town.RoamingSquads)
        {
            if (e.V0 <= 0 || data.Db.Find(e.Id) is not { Type: FcsRecordType.SquadTemplate } rec) continue;
            SquadTemplate t;
            try { t = SquadTemplate.From(rec); } catch { continue; }
            int size = Math.Max(1, Meitou.Simulation.Factions.SquadFactory.ExpectedSize(t, set.SquadSizeMultiplier));
            // (Roaming squads are fighting squads: all counted; their weapons often come from loadouts, not the record's list - his Deadcat
            // test found 127 where the record lists said fewer were armed.)
            entries.Add((e.Id, e.V0 * (double)size, 1.0));
        }
        double possible = entries.Sum(e => e.Members);
        if (possible > 0 && cap > 0)
        {
            double scale = Math.Min(1, cap / possible);
            foreach (var e in entries) by[e.Id] = by.GetValueOrDefault(e.Id) + e.Members * scale * e.ArmedShare;
        }
        // A place with a nest population keeps a share of it around too (Meitou's nest pool: NestShare x "nest resident population").
        if (town.NestResidentPopulation > 0 && entries.Count > 0)
        {
            double nest = set.NestShare * town.NestResidentPopulation, total = entries.Sum(e => e.Members);
            foreach (var e in entries) by[e.Id] = by.GetValueOrDefault(e.Id) + nest * (total > 0 ? e.Members / total : 1.0 / entries.Count) * e.ArmedShare;
        }
        return by;
    }

    /// <summary>
    /// A town's BAR SQUADS, as Meitou makes them (PopulationSystem.BarEntries; per entry floor(v0 x v1 / 200) when v0 &gt; 2, then one more per
    /// roll of 0..100 at most v1, stopping at the first miss, at most v0): the expected people per template, when the town's faction defends it
    /// (his Cannibal Village test: 34 bar people the prediction missed).
    /// </summary>
    Dictionary<string, double> BarDefenders(int index, Func<int, bool> defends)
    {
        var by = new Dictionary<string, double>(StringComparer.Ordinal);
        if (population is null || index < 0 || index >= data.Sites.Count) return by;
        var town = data.Sites[index].Town;
        int f = index < data.SiteFactions.Count ? data.SiteFactions[index] : -1;
        if (f < 0 || !defends(f)) return by;
        var faction = town.Faction is { } fid && data.Db.Find(fid) is { Type: FcsRecordType.Faction } fr ? FactionData.From(fr) : null;
        foreach (var e in PopulationSystem.BarEntries(town, faction))
        {
            if (data.Db.Find(e.Id) is not { Type: FcsRecordType.SquadTemplate } rec) continue;
            SquadTemplate t;
            try { t = SquadTemplate.From(rec); } catch { continue; }
            double baseCount = e.V0 > 2 ? Math.Floor(e.V0 * e.V1 / 200.0) : 0;
            double p = Math.Clamp((e.V1 + 1) / 101.0, 0, 1), extra = 0, chance = 1;
            for (int k = 0; k < e.V0 - baseCount; k++) { chance *= p; extra += chance; }
            double squads = Math.Min(e.V0, baseCount + extra);
            int size = Math.Max(1, Meitou.Simulation.Factions.SquadFactory.ExpectedSize(t, population.Settings.SquadSizeMultiplier));
            by[e.Id] = by.GetValueOrDefault(e.Id) + squads * size;
        }
        return by;
    }

    /// <summary>The prediction of <see cref="Defenders"/> per squad template (armed people), for checks.</summary>
    public Dictionary<string, double> DefendersBy(int index, Func<int, bool> defends) => Guard(Area.Towns, new Dictionary<string, double>(), () =>
    {
        var by = new Dictionary<string, double>(StringComparer.Ordinal);
        if (index < 0 || index >= data.Sites.Count) return by;
        var site = data.Sites[index];
        var town = site.Town;
        var faction = town.Faction is { } fid && data.Db.Find(fid) is { Type: FcsRecordType.Faction } fr ? FactionData.From(fr) : null;
        string? player = data.PlayerFaction >= 0 ? data.FactionId(data.PlayerFaction) : null;
        foreach (var (_, t) in Meitou.Data.World.ResidentHomes.Assign(data.Db, town, faction, site.Buildings, player))
        {
            if (!defends(data.FactionIndex(t.Faction ?? town.Faction ?? ""))) continue;
            by[t.Id] = by.GetValueOrDefault(t.Id) + ArmedIn(t);
        }
        foreach (var (id, n) in RoamingDefenders(index, defends)) by[id] = by.GetValueOrDefault(id) + n;
        foreach (var (id, n) in BarDefenders(index, defends)) by[id] = by.GetValueOrDefault(id) + n;
        return by;
    });

    public int Defenders(int index, Func<int, bool> defends) => Guard(Area.Towns, 0, () =>
    {
        if (index < 0 || index >= data.Sites.Count) return 0;
        var site = data.Sites[index];
        var town = site.Town;
        var faction = town.Faction is { } fid && data.Db.Find(fid) is { Type: FcsRecordType.Faction } fr ? FactionData.From(fr) : null;
        string? player = data.PlayerFaction >= 0 ? data.FactionId(data.PlayerFaction) : null;
        double n = 0;
        foreach (var (_, t) in Meitou.Data.World.ResidentHomes.Assign(data.Db, town, faction, site.Buildings, player))
        {
            int f = data.FactionIndex(t.Faction ?? town.Faction ?? "");
            if (!defends(f)) continue;
            n += ArmedIn(t);
            foreach (var mate in t.Housemates)
                if (data.Db.Find(mate.Id) is { Type: FcsRecordType.SquadTemplate } mr)
                {
                    try { n += ArmedIn(SquadTemplate.From(mr)) * (mate.V1 > mate.V0 ? (mate.V0 + mate.V1) / 2.0 : Math.Max(0, mate.V0)); } catch { }
                }
        }
        n += RoamingDefenders(index, defends).Values.Sum() + BarDefenders(index, defends).Values.Sum();
        return (int)Math.Round(n);
    });

    /// <summary>The average fighting strength of a place's armed defenders (as <see cref="Defenders"/> counts them); 0 when it can't say.</summary>
    public double DefendersUnit(int index, Func<int, bool> defends) => Guard(Area.Towns, 0.0, () =>
    {
        if (index < 0 || index >= data.Sites.Count) return 0.0;
        var site = data.Sites[index];
        var town = site.Town;
        var faction = town.Faction is { } fid && data.Db.Find(fid) is { Type: FcsRecordType.Faction } fr ? FactionData.From(fr) : null;
        string? player = data.PlayerFaction >= 0 ? data.FactionId(data.PlayerFaction) : null;
        double sum = 0, n = 0;
        foreach (var (_, t) in Meitou.Data.World.ResidentHomes.Assign(data.Db, town, faction, site.Buildings, player))
        {
            if (!defends(data.FactionIndex(t.Faction ?? town.Faction ?? ""))) continue;
            double armed = ArmedIn(t), unit = Catalog.TemplateUnit(data.Db, t.Id);
            if (armed <= 0 || unit <= 0) continue;
            sum += unit * armed;
            n += armed;
        }
        return n > 0 ? sum / n : 0.0;
    });

    /// <summary>
    /// The version of site <paramref name="index"/> the game's data has for <paramref name="faction"/> (an "override town" of its own record or
    /// of the version in place whose owner is that faction), or null: a raid only. Data-driven, so a mod's versions count.
    /// </summary>
    public string? OccupyVersion(int index, string faction) => Guard<string?>(Area.Towns, null, () =>
    {
        if (index < 0 || index >= data.Sites.Count || faction.Length == 0) return null;
        var site = data.Sites[index];
        foreach (var link in site.Record.OverrideTown.Concat(site.Town.OverrideTown).OrderBy(l => l.Id, StringComparer.Ordinal))
        {
            if (link.Id == site.Town.Id || data.Db.Find(link.Id) is not { Type: FcsRecordType.Town } rec) continue;
            try { if (Meitou.Data.Gameplay.TownData.From(rec).Faction == faction) return link.Id; } catch { }
        }
        return null;
    });

    /// <summary>Whether <paramref name="template"/> is a fighting squad of people a big mission may send: the data's "roaming military" first.</summary>
    public (bool Usable, bool Military) TemplateKind(string template) => Guard(Area.Spawning, (false, false), () =>
    {
        if (data.Db.Find(template) is not { Type: FcsRecordType.SquadTemplate } rec) return (false, false);
        SquadTemplate t;
        try { t = SquadTemplate.From(rec); } catch { return (false, false); }
        string? first = t.Leader?.Id ?? t.Squad.FirstOrDefault().Id;
        bool person = first is not null && data.Db.Find(first) is { Type: FcsRecordType.Character };
        return (person && !t.IsTrader && !t.IsUnique, t.RoamingMilitary);
    });

    /// <summary>
    /// Whether the game would make anyone of <paramref name="template"/> in this world now: Meitou's own squad plan with the live world states
    /// (a squad whose people are all gated off makes nobody - his test: Living Wasteland's Outlaw squads).
    /// </summary>
    public bool Spawnable(string template) => Guard(Area.Spawning, false, () =>
    {
        if (population is null || data.Db.Find(template) is not { Type: FcsRecordType.SquadTemplate } rec) return false;
        var t = SquadTemplate.From(rec);
        return Meitou.Simulation.Factions.SquadFactory.Plan(data.Db, t, 1f, 1UL, 1UL, population.States).TotalMembers > 0;
    });

    /// <summary>
    /// The TOWN version in place at site <paramref name="index"/> ("" its own record). Meitou keeps the place's own id on the site's Town when
    /// a version replaces it, so the replacement is read here (the save keeps it).
    /// </summary>
    public string VersionAt(int index) => Guard(Area.Towns, "", () =>
        index >= 0 && index < data.Sites.Count ? data.Sites[index].Replacement?.Id ?? "" : "");

    /// <summary>Puts TOWN <paramref name="town"/> in place at site <paramref name="index"/> (refused while the place is loaded: try again later).</summary>
    public bool ApplyTown(World world, int index, string town) => Guard(Area.Spawning, false, () =>
        population is not null && data.Db.Find(town) is { Type: FcsRecordType.Town } && population.ApplyTownVersion(world, index, town));

    /// <summary>Keeps the game from choosing another version for site <paramref name="index"/> (not saved: hold again after every load).</summary>
    public void HoldTown(int index, bool held) => Guard(Area.Spawning, 0, () => { population?.HoldTown(index, held); return 0; });

    #endregion

    #region Capture (his design, 2026-11-30)

    /// <summary>The wanted man of a capture quest as he is now.</summary>
    public readonly record struct CaptiveFacts(CharacterId Id, bool Alive, bool Down, bool CarriedByYours, CharacterId Carrier, bool Imprisoned,
        bool InYourCage, Vector2 At);

    /// <summary>The person with lasting id <paramref name="lasting"/>, wherever they are; null when not in the world.</summary>
    public CaptiveFacts? Captive(World world, ulong lasting) => Guard<CaptiveFacts?>(Area.People, null, () =>
    {
        if (lasting == 0) return null;
        var c = world.LastingIds.Find(new LastingId(lasting));
        var table = world.Characters;
        if (c.IsNone || !table.TryResolveNext(c, out int s) || table.Cold(s) is not { } cold) return null;
        bool alive = table.Next[s].Alive;
        bool down = cold.Medical is { Incapacitated: true } || !alive;
        bool yours = cold.CarriedBy != CharacterId.None && IsYours(world, cold.CarriedBy);
        bool yourCage = cold.IsImprisoned && cold.InWhat is { } cage && world.Fixtures.Find(cage) is { } f && f.Owner == data.PlayerFaction;
        var at = table.Next[s].Position;
        return new CaptiveFacts(c, alive, down, yours, yours ? cold.CarriedBy : CharacterId.None, cold.IsImprisoned, yourCage, new Vector2(at.X, at.Z));
    });

    /// <summary>The leader of group <paramref name="platoonId"/> (none when it isn't loaded).</summary>
    public CharacterId LeaderOf(World world, int platoonId) => Guard(Area.People, CharacterId.None, () =>
        world.Platoons.Find(platoonId) is { SquadId: >= 0 } p && world.Squads.Find(p.SquadId) is { } squad ? squad.Leader : CharacterId.None);

    /// <summary>A faction's index from its string id (-1 unknown).</summary>
    public int FactionIndex(string id) => Guard(Area.Relations, -1, () => data.FactionIndex(id));

    Meitou.Simulation.Crime.CrimeSystem? _crime;
    Meitou.Simulation.Crime.CrimeSystem? Crime(World world) => _crime ??= world.Systems.OfType<Meitou.Simulation.Crime.CrimeSystem>().FirstOrDefault();

    /// <summary>Puts a bounty from <paramref name="faction"/> on <paramref name="c"/>; the entry's amount, or 0 or less when refused.</summary>
    public int AssignBounty(World world, CharacterId c, int faction, int amount) => Guard(Area.People, 0, () =>
        faction < 0 || amount <= 0 || Crime(world) is not { } crime ? 0 : crime.AssignBounty(world, c, faction, amount));

    /// <summary>Removes <paramref name="faction"/>'s bounty from <paramref name="c"/>.</summary>
    public void ClearBounty(World world, CharacterId c, int faction) => Guard(Area.People, 0, () =>
        faction < 0 || Crime(world) is not { } crime ? 0 : crime.ClearBounty(world, c, faction));

    /// <summary>Whether <paramref name="c"/> still has an open bounty from <paramref name="faction"/>.</summary>
    public bool WantedBy(World world, CharacterId c, int faction) => Guard(Area.People, false, () =>
        faction >= 0 && Crime(world) is { } crime && world.Characters.TryResolveNext(c, out int s) && world.Characters.Cold(s) is { } cold
        && crime.IsWantedBy(cold, faction));

    /// <summary>Tells one of yours to lay down whoever they carry.</summary>
    public void PutDown(World world, CharacterId carrier) => Guard(Area.Orders, 0, () =>
    {
        world.Defer(new Meitou.Simulation.Carrying.PutDownOrder([carrier]) { Tick = world.Tick + 1 });
        return 0;
    });

    #endregion
}
