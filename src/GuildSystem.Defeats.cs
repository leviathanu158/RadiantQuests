// Radiant Quests for Meitou. GPLv3 or later.
// Defeats. Most Kenshi fights end with people knocked out, not dead, so quests count DEFEATS: someone your side hit while they were STANDING
// (a blow on someone already down doesn't count, so finishing off the downed, or butchering them, never does) in the last two minutes, and
// who is now knocked out, dead, carried off by one of yours or locked up. Each person counts once per quest, and only for quests taken
// before that blow, so a group left knocked out by an earlier quest can't be farmed for the next one.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace RadiantQuests;

public sealed partial class GuildSystem : ICombatHitObserver
{
    /// <summary>How long after your side's last blow a knockout or death still counts as your defeat (ticks; two minutes at 30 a second).</summary>
    const long DefeatWindow = 3600;

    /// <summary>The same window, for the quests' own checks (a target your side hit this recently is never "beaten by someone else").</summary>
    public const long DefeatWindowTicks = DefeatWindow;

    /// <summary>The characters your side hit while they were standing, with the tick of the last such blow (hashed: it decides what counts).</summary>
    readonly Dictionary<CharacterId, long> _hits = [];

    long _lastDefeats;

    /// <summary>A test kill's made-up person (never a real lasting id).</summary>
    ulong _testPerson = ulong.MaxValue;

    // (Meitou drops an observer that throws, and kills would silently stop counting: each is contained and logged - audit H4.)
    public void HitResolved(World world, in CombatHit hit)
    {
        try { HitResolvedCore(world, hit); }
        catch (Exception e) { RadiantQuestsMod.LogException("combat hit (defeat counting)", e); }
    }

    void HitResolvedCore(World world, CombatHit hit)
    {
        if (_s.Quests.Count == 0 || WorldAccess.IsOff(WorldAccess.Area.People)) return;
        // Only a blow on someone standing: hitting the downed never earns a defeat.
        if (!Access.IsYours(world, hit.Attacker)) return;
        if (!hit.VictimWasAlive || hit.VictimWasIncapacitated)
        {
            RadiantQuestsMod.Detail($"blow on {hit.Victim} not counted: {(hit.VictimWasAlive ? "already down" : "dead")}");
            return;
        }
        _hits[hit.Victim] = world.Tick;
        Access.Remember(world, hit.Victim);
        if (Access.LastingOf(world, hit.Victim) is var lasting && lasting != 0) _s.Hits[lasting] = world.GameHours;
        // A capture's wanted man struck by your side: his death soon after is yours (audit M2; Counts is false for him, he is wanted alive).
        foreach (var cq in _s.Quests)
            if (cq.Kind == CaptureQuest.KindId && cq.WantedLasting != 0 && Access.LastingOf(world, hit.Victim) == cq.WantedLasting)
            {
                cq.WantedHit = world.Tick;
                _dirty = true;
            }
        if (Access.Person(world, hit.Victim) is { } struck) NoteFighter(world, struck, hit.Attacker);
        if (Access.Person(world, hit.Victim) is { } victim)
            foreach (var q in _s.Quests)
                if (!q.Hit && ((q.Kind == GroupQuest.KindId && q.Tag == victim.GroupTag) || (LairQuest.IsCamp(q) && q.Lair == victim.HomeSite)))
                {
                    q.Hit = true;
                    _dirty = true;
                }
    }

    /// <summary>
    /// Squad contracts: one of yours struck <paramref name="victim"/>; on each party quest it is a target of (its own groups, its camp, or its kind
    /// near the quest), the striker is noted. Only your characters are ever noted (his rule: strangers who help never cut the pay).
    /// </summary>
    void NoteFighter(World world, PersonFacts victim, CharacterId attacker)
    {
        ulong who = 0;
        string faction = _data.FactionId(victim.Faction) ?? "";
        string race = Array.BinarySearch(_guildFactions, victim.Faction) >= 0 ? "" : Cat.RaceOf.GetValueOrDefault(victim.Record, "");
        foreach (var q in _s.Quests)
        {
            if (q.Party.Count == 0 || q.Done) continue;
            bool target = (victim.GroupTag is { Length: > 0 } tag && tag == q.Tag) || (LairQuest.IsCamp(q) && q.Lair == victim.HomeSite)
                || (q.Kind is Catalog.Hunt or Catalog.Cull && QuestTypes.Of(q.Kind) is { } type && type.Counts(q, victim, race, Cat.Head(faction))
                    && Access.Within(world, victim.Id, new System.Numerics.Vector2(q.AnchorX, q.AnchorZ), _set.TargetRange));
            if (!target) continue;
            if (who == 0) who = Access.LastingOf(world, attacker);
            if (who == 0 || q.Fighters.Contains(who)) continue;
            q.Fighters.Add(who);
            _dirty = true;
        }
    }

    /// <summary>Every second: those your side hit lately (standing) who are now down, dead, carried off by yours or locked up are defeated.</summary>
    void CheckDefeats(World world)
    {
        _lastDefeats = world.Tick;
        // (Characters come back some hundred ticks after a load: the saved blows are matched to them as they appear, for a minute.)
        if (world.Tick <= _restoreUntil) RestoreHits(world);
        double window = DefeatWindow * HoursPerTick(world);
        foreach (var k in _s.Hits.Where(kv => world.GameHours - kv.Value > window).Select(kv => kv.Key).ToList()) _s.Hits.Remove(k);
        if (_hits.Count == 0) return;
        foreach (var (c, tick) in _hits.OrderBy(kv => kv.Key.Slot).ThenBy(kv => kv.Key.Generation).ToList())
        {
            if (world.Tick - tick > DefeatWindow || Access.Person(world, c) is not { } p)
            {
                _hits.Remove(c);
                continue;
            }
            if (p.Down || p.Taken) Defeat(world, p, tick);
        }
    }

    // (Meitou drops an observer that throws, and kills would silently stop counting: each is contained and logged - audit H4.)
    public void Died(World world, in CharacterDeath death)
    {
        try { DiedCore(world, death); }
        catch (Exception e) { RadiantQuestsMod.LogException("a death (defeat counting)", e); }
    }

    void DiedCore(World world, CharacterDeath death)
    {
        if (death.Faction == _data.PlayerFaction) return;
        if (_s.Quests.Count == 0) return;
        // A death counts only for someone your side hit while standing (a kill of the downed, or butchering, does not).
        if (!_hits.TryGetValue(death.Victim, out long tick) || world.Tick - tick > DefeatWindow)
        {
            if (Access.Person(world, death.Victim) is { } other) LostToOthers(world, other);
            return;
        }
        if (Access.Person(world, death.Victim) is { } p) Defeat(world, p, tick);
    }

    /// <summary>Game hours in one tick (Meitou's own clock: 11 game hours to 1200 real seconds at speed 1).</summary>
    static double HoursPerTick(World world) => world.TickSeconds * 11.0 / 1200.0;

    /// <summary>
    /// After a load: the blows of the last minutes come back from the save (by lasting id; ticks start again after a load, so their age is
    /// taken from the game hours) - audit M36.
    /// </summary>
    /// <summary>Until when (tick) the saved blows are still being matched after a load (-1: not after a load).</summary>
    long _restoreUntil = -1;

    void RestoreHits(World world)
    {
        int before = _hits.Count;
        double perTick = HoursPerTick(world), window = DefeatWindow * perTick;
        foreach (var (lasting, hours) in _s.Hits.OrderBy(kv => kv.Key))
        {
            double ago = world.GameHours - hours;
            if (ago < 0 || ago > window) continue;
            var c = world.LastingIds.Find(new LastingId(lasting));
            if (!c.IsNone && !_hits.ContainsKey(c)) _hits[c] = world.Tick - (long)Math.Round(ago / perTick);
        }
        if (_hits.Count > before) RadiantQuestsMod.Log($"recent blows kept from the save: {_hits.Count - before} more");
    }

    /// <summary><paramref name="p"/> is defeated by your side (last standing blow at <paramref name="hitTick"/>): counts once per quest it matches.</summary>
    void Defeat(World world, PersonFacts p, long hitTick)
    {
        if (p.Lasting == 0) return;
        if (p.GroupKey != 0) _s.SpawnDefeats[p.GroupKey] = world.GameHours;
        string faction = _data.FactionId(p.Faction) ?? "";
        string race = Cat.RaceOf.GetValueOrDefault(p.Record, "");
        // Someone's animal (a guild faction's pack beast or a town's herd) is no hunt kill, whatever its race.
        if (Array.BinarySearch(_guildFactions, p.Faction) >= 0) race = "";
        Count(world, p, race, Cat.Head(faction), p.Lasting, hitTick);
    }

    /// <summary>
    /// Someone of a running quest's targets went down or died with no blow of yours: marked lost to others on each quest they would count for
    /// (only ones near the quest's place or in its own groups, and not already counted for it). Evidence only: what is not seen is a bug.
    /// </summary>
    public void LostToOthers(World world, PersonFacts p)
    {
        if (_hits.TryGetValue(p.Id, out long tick) && world.Tick - tick <= DefeatWindow) return;   // yours: counted as a defeat
        string faction = _data.FactionId(p.Faction) ?? "";
        string race = Array.BinarySearch(_guildFactions, p.Faction) >= 0 ? "" : Cat.RaceOf.GetValueOrDefault(p.Record, "");
        foreach (var q in _s.Quests)
        {
            if (q.Done || q.Kind is not (Catalog.Hunt or Catalog.Cull) || QuestTypes.Of(q.Kind) is not { } type) continue;
            if (!type.Counts(q, p, race, Cat.Head(faction))) continue;
            ulong id = p.Lasting != 0 ? p.Lasting : Access.LastingOf(world, p.Id);
            if (id == 0 || q.Defeated.Contains(id) || q.LostToOthers.Contains(id)) continue;
            if (p.GroupTag != q.Tag && !Access.Within(world, p.Id, new System.Numerics.Vector2(q.AnchorX, q.AnchorZ), _set.TargetRange)) continue;
            q.LostToOthers.Add(id);
            _dirty = true;
            RadiantQuestsMod.Detail($"quest #{q.Id}: {p.Record} beaten by someone else");
        }
    }

    /// <summary>
    /// Whether your side struck one of <paramref name="q"/>'s targets in the last <paramref name="ticks"/> (that fight is going on: its count may
    /// still change). Blows on anyone else (a passing group you fight) don't hold the quest up.
    /// </summary>
    public bool Fighting(World world, Quest q, long ticks = 300)
    {
        if (QuestTypes.Of(q.Kind) is not { } type) return false;
        foreach (var (c, tick) in _hits)
        {
            if (world.Tick - tick > ticks || Access.Person(world, c) is not { } p) continue;
            string race = Array.BinarySearch(_guildFactions, p.Faction) >= 0 ? "" : Cat.RaceOf.GetValueOrDefault(p.Record, "");
            if (type.Counts(q, p, race, Cat.Head(_data.FactionId(p.Faction) ?? ""))) return true;
        }
        return false;
    }

    void Count(World world, PersonFacts p, string race, string head, ulong person, long hitTick)
    {
        foreach (var q in _s.Quests)
        {
            if (q.Done || q.Defeated.Contains(person) || hitTick < q.AcceptedTick) continue;
            if (QuestTypes.Of(q.Kind) is not { } type || !type.Counts(q, p, race, head)) continue;
            q.Defeated.Add(person);
            q.Have++;
            if (LairQuest.IsCamp(q) && !q.Rostered) q.Have = 0;   // counted once the roster is taken
            if (q.Kind is GroupQuest.KindId || LairQuest.IsCamp(q)) q.Hit = true;
            // A camp is cleared by who is left, not by a count (the data's count is only about right): checked after every defeat.
            if (LairQuest.IsCamp(q))
            {
                bool cleared = LairQuest.CheckAny(world, this, q);
                if (cleared) q.Have = q.Need;
                else if (q.Have >= q.Need) q.Have = q.Need - 1;   // the roster decides, not the data's count
            }
            // (A quest with no time limit keeps none: review 2026-12-01, a big mission got 72 hours after its first defeat.)
            // (Never shorter than it was: a day bought at the store survives the next kill - audit M4.)
            if (q.Deadline < double.MaxValue) q.Deadline = Math.Max(q.Deadline, Math.Min(q.Deadline + _set.KillRefreshHours, world.GameHours + _set.KillHours));
            _dirty = true;
            RadiantQuestsMod.Toast(q.Done ? $"{q.Describe()}: done! Hand it in at a guild clerk." : $"{q.Describe()}: {q.Have}/{q.Need}");
        }
    }

    /// <summary>A test kill: counts as a defeat of a made-up person of <paramref name="target"/> (a faction or race id).</summary>
    void TestCount(World world, string target) =>
        Count(world, new PersonFacts(CharacterId.None, _testPerson, -1, "", true, false, null), target, target, _testPerson--, world.Tick);

    void TestFinishQuest(World world, int id)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == id) is not { } q) return;
        if (q.Kind is GroupQuest.KindId || LairQuest.IsCamp(q) || CountQuest.IsLoner(q))
        {
            q.Hit = true;
            q.Have = q.Need;
            _dirty = true;
            return;
        }
        for (int i = 0; i < 100 && !q.Done; i++) TestCount(world, q.TargetId);
    }

    /// <summary>
    /// Test channel: each animal of the quest's groups (its own, else those marked for it) with its age and standing, and the scores the mod
    /// reads from them: the whole group with real ages, the same group all adult, and the adults (age 0.6 and up, Kenshi's "Adult") alone.
    /// </summary>
    void TestHerdReport(World world, int id)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == id) is not { } q || Cat.FindTarget(q.Kind, q.TargetId) is not { } t)
        {
            RadiantQuestsMod.Log($"herd #{id}: no such quest");
            return;
        }
        var key = Survey.Key(q.Kind, q.TargetId);
        var groups = Access.Groups(world).Where(g => g.Tag == q.Tag).ToList();
        if (groups.Count == 0)
            groups = [.. Access.Groups(world).Where(g => g.Tag.Length == 0 && Survey.KeysOf(Cat, g).Contains(key)).OrderBy(g => Vector2.Distance(g.At, new(q.AnchorX, q.AnchorZ))).Take(1)];
        foreach (var g in groups)
        {
            var ages = new List<string>();
            var adults = new List<float>();
            foreach (var m in Access.Members(world, g.Id))
            {
                float? age = WorldAccess.AgeOf(world, m.Id);
                ages.Add($"{(age is { } a ? a.ToString("0.00") : "-")}{(m.Down ? " down" : "")}");
                if (age is { } a2 && !m.Down && a2 >= 0.6f) adults.Add(a2);
            }
            double unit = t.Kind == Catalog.Cull ? Cat.UnitOf.GetValueOrDefault(t.Id, t.Unit) : t.Unit;
            double real = Catalog.Fight(unit * g.Strength, g.Standing);
            double allAdult = Catalog.Fight(unit, g.Standing);
            double adultsOnly = adults.Count == 0 ? 0 : Catalog.Fight(unit * Math.Sqrt(adults.Average(a => Math.Pow(a, 1.5))), adults.Count);
            RadiantQuestsMod.Log($"herd #{q.Id} {q.TargetName} ({g.TemplateId}, {(g.Tag == q.Tag ? "its own" : "nearest of its kind")}): "
                + $"{g.Standing} standing, ages [{string.Join(", ", ages)}], mean age {g.Age:0.00}, strength x{g.Strength:0.00} | "
                + $"score {real:0} ({Ranks.Name(Difficulty.RankOf(real))} {Difficulty.Band(real, Difficulty.RankOf(real))}); "
                + $"all adult {allAdult:0} ({Ranks.Name(Difficulty.RankOf(allAdult))}); "
                + $"its {adults.Count} adults alone {adultsOnly:0} ({Ranks.Name(Difficulty.RankOf(adultsOnly))}); quest rank {Ranks.Name(q.Rank)}");
        }
        if (groups.Count == 0) RadiantQuestsMod.Log($"herd #{q.Id}: no group of it in the world");
    }

    void HashDefeats(ref StateHasher h)
    {
        h.Add(_siteSeen.Count);
        foreach (var (site, tick) in _siteSeen)
        {
            h.Add(site);
            h.Add(tick);
        }
        h.Add(_hits.Count);
        foreach (var (c, tick) in _hits.OrderBy(kv => kv.Key.Slot).ThenBy(kv => kv.Key.Generation))
        {
            h.Add(c);
            h.Add(tick);
        }
    }
}
