// Radiant Quests for Meitou. GPLv3 or later.
// Big missions (his design, 2026-11-30, step 5): a faction's raid on a nearby enemy outpost or town, with its own soldiers at your side.
// - Earned at the representative: the first at 10 contracts done with the faction and faction rank B, then one more every 8 contracts; very
//   rarely one turns up at random on the faction's S and SS boards. Faction tab only.
// - The target is read live from the world: an outpost, village, town, military post or slave camp of a faction at war with the giver, within
//   reach of the giver's town, not too big. Places the game's data has a version of for the giver ("override town": the same place under the
//   giver) come first and are named "Raid and occupy X"; the others "Raid X".
// - Taking it costs nothing until one of yours reaches the rally point outside the target; before that, giving it up "postpones" it (free,
//   and the earned mission stays earned). At the rally point the allied soldiers come (about half the defenders' strength, from the giver's own
//   squads), just outside the place, and the fight starts.
// - Won when every defender (the people living there of the owner's side) is down: counted as a camp is (LairQuest's roster). Handed in at
//   the representative; an occupation is then carried out while nobody of yours is near (Meitou's ApplyTownVersion, held after loads).
// - Failed (harsh, his rule): all of yours there down, leaving the area for an hour before it is won, or 2 game days after the launch: 30% of
//   your points with the faction, relations -15, a guild rep penalty, and no big missions from that faction for 10 days.
using System.Numerics;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed class RaidQuest : IQuestType
{
    public const string KindId = "raid";
    public string Kind => KindId;

    static Catalog Cat => RadiantQuestsMod.Catalog;

    /// <summary>Big missions' pay over a quest of the same strength (his report: far too low): cats and rep.</summary>
    public const double CatsPremium = 2.0, RepPremium = 1.5;

    /// <summary>How long after the launch the allies come even if no defender is seen yet (game hours).</summary>
    const double AlliesLate = 0.33;

    /// <summary>How far from the giver's town a target may be.</summary>
    public const float Reach = 30000;

    /// <summary>The most armed defenders a target may have (bigger places are for later: leader kills and sieges).</summary>
    const int MostDefenders = 60;

    /// <summary>The chance a faction's S or SS board has a random big mission (his rule: very rare).</summary>
    const double RandomChance = 0.03;

    /// <summary>How near the rally point one of yours must come to launch it, and to bring the allies there to wait (his rule, 2026-11-30:
    /// they gather well away from your people and attack once you are close).</summary>
    const float RallyReach = 700, OutOfSight = 3000;

    /// <summary>How long after the launch it must be won (game hours), and how long you may be away from the place.</summary>
    const double LaunchHours = 48, AwayHours = 1;

    public bool Offered(SettingsCopy set, Tab tab) => tab == Tab.Faction && set.FactionQuests && set.SpawnTargets;

    public bool Squads => true;

    static (long Tick, int Site, int Giver, List<Target> List)? s_last;

    /// <summary>A target: the site, its owner, the defenders' strength, and the occupied version (null: raid only).</summary>
    public sealed record Target(SiteInfo Site, string Enemy, int Defenders, double Score, string? Occupy)
    {
        /// <summary>Even every soldier the giver can bring can't match the defenders: offered anyway, labelled, paid more (his rule).</summary>
        public bool Outmatched { get; init; }
    }

    /// <summary>The extra pay of an "Outmatched" big mission.</summary>
    public const double OutmatchedPremium = 1.5;

    public IEnumerable<Candidate> Candidates(BoardContext ctx, int rank)
    {
        var guild = ctx.Guild;
        string giver = ctx.GiverId;
        bool earned = guild.MissionOpen(giver);
        bool random = !earned && rank >= 5 && guild.MissionAllowed(giver) && ctx.Dice.Chance(RandomChance);
        if (!earned && !random) yield break;
        // (Worked out once per board: the same for every rank's call while the board is made at this tick.)
        if (s_last is not { } last || last.Tick != ctx.World.Tick || last.Site != ctx.Site || last.Giver != ctx.Giver)
            s_last = last = (ctx.World.Tick, ctx.Site, ctx.Giver, Targets(guild, ctx.Site, ctx.Giver));
        var targets = last.List;
        if (targets.Count == 0) yield break;
        // Earned: one offer, at the strongest rank up to your rank with the faction that has a target (none that weak: the weakest target).
        if (earned)
        {
            int mine = guild.FactionRank(giver);
            var ranks = targets.Select(t => Difficulty.RankOf(t.Score)).ToList();
            int best = ranks.Where(r => r <= mine).DefaultIfEmpty(ranks.Min()).Max();
            if (rank != best) yield break;
        }
        var fit = targets.Where(t => Difficulty.RankOf(t.Score) == rank).ToList();
        if (fit.Count == 0) yield break;
        var pick = fit.Any(t => t.Occupy is not null) ? fit.Where(t => t.Occupy is not null).ToList() : fit;
        var target = pick[ctx.Dice.Int(0, pick.Count - 1)];
        string enemyName = Cat.FactionNames.GetValueOrDefault(target.Enemy, target.Enemy);
        var offer = new Offer
        {
            Kind = Kind, TargetId = target.Site.TownId, TargetName = $"{target.Site.Name.Trim()} ({enemyName.Trim()})", Rank = rank, Need = target.Defenders,
            GroupSize = target.Defenders, PlatoonKey = (ulong)target.Site.Index, Score = target.Score, Group = target.Occupy is not null,
            Occupy = target.Occupy ?? "", Enemy = target.Enemy, RandomMission = random, Hours = -1,
            Note = target.Outmatched
                ? "OUTMATCHED: even with every soldier they can send, the defenders are stronger; free to hand back until you reach the rally point"
                : "big mission: their soldiers meet you outside; free to hand back until you reach them",
            Outmatched = target.Outmatched,
            StartsWar = guild.Access.FactionIndex(target.Enemy) is var e && e >= 0 && !guild.Access.Hostile(e, guild.PlayerFaction),
        };
        yield return new Candidate(offer, 20, true);
    }

    /// <summary>The enemy places within reach of <paramref name="site"/> a raid for <paramref name="giver"/> may target, takeover-able first.</summary>
    public static List<Target> Targets(GuildSystem guild, int site, int giver)
    {
        var list = new List<Target>();
        if (giver < 0 || guild.Access.Site(site) is not { } home) return list;

        var kindsBy = new Dictionary<int, List<GuildSystem.AllyKind>>();
        foreach (var s in guild.Access.SitesNear(home.At, Reach).OrderBy(s => s.Index))
        {
            if (s.Index == site || guild.Access.SiteFacts(s.Index) is not { } facts) continue;
            // Outposts, towns, villages, military posts and slave camps; a place's size comes from its ARMED defenders (his rule), counted from
            // its real buildings, so a city too big for now (more than MostDefenders) is left for later.
            if (facts.Type is not (Meitou.Data.Gameplay.TownType.Outpost or Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village
                or Meitou.Data.Gameplay.TownType.Military or Meitou.Data.Gameplay.TownType.SlaveCamp)) continue;
            int owner = guild.Access.FactionIndex(facts.Owner);
            if (owner < 0 || owner == guild.PlayerFaction || owner == giver || !guild.Access.Hostile(giver, owner)) continue;
            int defenders = guild.Access.Defenders(s.Index, f => DefendsFor(guild.Access, owner, giver, f));
            if (defenders <= 0 || defenders > MostDefenders)
            {
                RadiantQuestsMod.Detail($"raid target {s.Name.Trim()} left out: {defenders} armed defenders ({guild.Access.SiteBuildings(s.Index)} buildings known)");
                continue;
            }
            double unit = guild.Access.DefendersUnit(s.Index, f => DefendsFor(guild.Access, owner, giver, f));
            if (unit <= 0) unit = Cat.UnitOf.GetValueOrDefault(Cat.Head(facts.Owner), 1);
            // Never locked out (his rule, 2026-11-30): the giver's own, its allies' and hired soldiers (factions already at war with the owner)
            // fill two thirds of the defenders' strength, up to MostAllies; when even that can't, the mission is "Outmatched".
            if (!kindsBy.TryGetValue(owner, out var kinds)) kindsBy[owner] = kinds = guild.AllyKinds(guild.FactionId(giver), site, owner);
            var (plan, enough) = GuildSystem.PlanAllies(kinds, unit, (int)Math.Round(defenders * 2.0 / 3));
            double score = Catalog.Fight(unit, defenders);
            string? occupy = guild.Access.OccupyVersion(s.Index, guild.FactionId(giver));
            list.Add(new Target(s, facts.Owner, defenders, score, occupy) { Outmatched = !enough || plan.Count == 0 });
        }
        return [.. list.OrderBy(t => t.Occupy is null ? 1 : 0).ThenBy(t => t.Site.Index)];
    }

    public bool Accept(World world, GuildSystem guild, Quest q, Offer offer, Vector2 at)
    {
        int site = (int)offer.PlatoonKey;
        if (guild.Access.Site(site) is not { } s || s.TownId != offer.TargetId)
        {
            RadiantQuestsMod.Toast("That place has changed since the board was put up. Pick another quest.");
            return false;
        }
        var (area, _, _) = Sizes(s);
        // The rally point: outside the place on the giver's side, on open ground.
        var from = at - s.At;
        if (from.LengthSquared() < 1) from = new Vector2(1, 0);
        var dir = Vector2.Normalize(from);
        Vector2? rally = null;
        for (int i = 0; i < 12 && rally is null; i++)
        {
            double a = Math.Atan2(dir.Y, dir.X) + (i + 1) / 2 * 0.35 * (i % 2 == 1 ? 1 : -1);
            var p = s.At + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * (area + 600);
            if (guild.Access.SpotProblem(world, p, s.At) is null) rally = p;
        }
        var r = rally ?? s.At + dir * (area + 600);
        q.Lair = site;
        q.RallyX = r.X;
        q.RallyZ = r.Y;
        // The allies gather AT the rally point before you get there, out of your sight (his rule, 2026-11-30, like a kill quest's group), and
        // attack once one of yours comes close to it.
        q.StageX = r.X;
        q.StageZ = r.Y;
        q.Occupy = offer.Occupy;
        q.Enemy = offer.Enemy;
        q.RandomMission = offer.RandomMission;
        q.Group = offer.Group;
        if (!q.RandomMission) guild.MissionTaken(q.GiverFaction, 1);
        return true;
    }

    /// <summary>Anyone living there of the defending side (before the roster: a blow marks the fight); after the roster, its members only.</summary>
    public bool Counts(Quest q, PersonFacts person, string race, string familyHead) =>
        q.Lair >= 0 && q.Launched && person.HomeSite == q.Lair && Defender(q, person.Faction)
        && (!q.Rostered || q.Roster.Contains(person.Lasting));

    /// <summary>A defender: the place's owner, or a faction at war with the giver (not you, not the giver's side).</summary>
    static bool Defender(Quest q, int faction)
    {
        var a = GuildSystem.AccessNow;
        return a is not null && DefendsFor(a, a.FactionIndex(q.Enemy), a.FactionIndex(q.GiverFaction), faction);
    }

    static bool DefendsFor(WorldAccess a, int owner, int giver, int faction) =>
        faction >= 0 && faction != GuildSystem.PlayerFactionNow && (faction == owner || giver >= 0 && a.Hostile(giver, faction) && !a.Ally(giver, faction));

    /// <summary>A defender who must fall: armed (civilians may join the fight but needn't be beaten, his rule).</summary>
    static bool MustFall(Quest q, CampPerson p) => Defender(q, p.Faction) && GuildSystem.AccessNow?.Armed(p.Record) == true;

    /// <summary>A town's area (people inside it are "there"), the leash (beyond it they have left), and the reach that counts as meeting one.</summary>
    public static (float Area, float Leash, float Reach) Sizes(SiteInfo site)
    {
        float area = Math.Clamp(site.Radius, 600f, 2500f);
        return (area, area * 1.6f, Math.Clamp(area * 0.4f, 300f, 800f));
    }

    /// <summary>The roster and count from the defenders there now (LairQuest's way); true when every one is down.</summary>
    public static bool Check(World world, GuildSystem guild, Quest q)
    {
        if (!q.Launched || guild.Access.Site(q.Lair) is not { } site || site.TownId != q.TargetId) return false;
        var (area, leash, reach) = Sizes(site);
        var (all, yours) = guild.Access.CampPeople(world, q.Lair, site.At);
        var people = all.Where(p => MustFall(q, p)).ToList();
        if (all.Count == 0) return false;   // not loaded
        if (!q.Rostered && yours.Any(d => d <= leash) && people.Any(p => p.Standing && p.FromCamp <= area)) q.Rostered = true;
        if (!q.Rostered) return false;
        foreach (var p in people)
            if (p.Standing && p.FromCamp <= area && !q.Roster.Contains(p.Id) && !q.Defeated.Contains(p.Id)) q.Roster.Add(p.Id);
        // Down once is beaten for good (his rule, 2026-11-30): whoever knocked them down (you or the allies), one who gets up again and
        // limps back is not needed (no whack-a-mole with the crippled in a big battle).
        foreach (var p in people)
            if (!p.Standing && q.Roster.Contains(p.Id) && !q.Defeated.Contains(p.Id)) { q.Defeated.Add(p.Id); q.Hit = true; }
        q.Need = Math.Max(1, q.Roster.Count);
        q.Have = Math.Min(q.Need, q.Roster.Count(q.Defeated.Contains));
        var needed = people.Where(p => p.Standing && p.FromCamp <= leash && q.Roster.Contains(p.Id) && !q.Defeated.Contains(p.Id)).ToList();
        if (needed.Count == 0) return q.Roster.Count > 0;
        bool youThere = yours.Any(d => d <= area);
        if (!youThere || needed.Any(p => p.FromYou <= reach) || q.LastContact < 0) q.LastContact = world.GameHours;
        bool most = q.Have >= Math.Ceiling(q.Need * 0.75);
        return most && world.GameHours - q.LastContact >= guild.Settings.StragglerHours;
    }

    public TrackResult Track(World world, GuildSystem guild, Quest q, List<Vector2> markers)
    {
        if (q.Done) return TrackResult.Going;
        var site = guild.Access.Site(q.Lair);
        if (site is null || site.TownId != q.TargetId)
        {
            // The place changed (taken, destroyed, a mod's world state): won if you were fighting it, else called off.
            if (q.Launched && q.Hit) return Won(q);
            if (q.Launched) guild.MissionTaken(q.GiverFaction, q.RandomMission ? 0 : -1);
            RadiantQuestsMod.Toast($"\"{q.Describe()}\": the place has changed hands. Called off, no penalty.");
            return TrackResult.CallOff;
        }
        var rally = new Vector2((float)q.RallyX, (float)q.RallyZ);
        if (!q.Launched)
        {
            markers.Add(rally);
            // The allies gather at their staging point while none of yours can see it, and are held there until you come.
            var stagePoint = new Vector2((float)q.StageX, (float)q.StageZ);
            if (!q.Spawned && !guild.Access.YoursNearPoint(world, stagePoint, OutOfSight)) Stage(world, guild, q, site, stagePoint, OutOfSight);
            if (guild.Access.YoursNearPoint(world, rally, RallyReach)) Launch(world, guild, q, site, rally);
            return TrackResult.Going;
        }
        markers.Add(site.At);
        TryAllies(world, guild, q, site, rally);
        if (Check(world, guild, q)) return Won(q);
        // Failure (harsh, his rule).
        var (_, leash, _) = Sizes(site);
        if (world.GameHours > q.LaunchHours + LaunchHours) return Failed(world, guild, q, "two days passed");
        bool near = guild.Access.YoursNearPoint(world, site.At, leash * 2);
        if (near && guild.Access.YoursStanding(world, site.At, leash * 2).Count == 0) return Failed(world, guild, q, "all of yours there went down");
        if (!near)
        {
            if (q.AwaySince < 0) q.AwaySince = world.GameHours;
            else if (world.GameHours - q.AwaySince >= AwayHours) return Failed(world, guild, q, "you left before it was won");
        }
        else q.AwaySince = -1;
        return TrackResult.Going;
    }

    /// <summary>One of yours reached the rally point: the allied soldiers come, just outside the place, and the fight begins.</summary>
    static void Launch(World world, GuildSystem guild, Quest q, SiteInfo site, Vector2 rally)
    {
        q.Launched = true;
        q.LaunchHours = world.GameHours;
        var (area, _, _) = Sizes(site);
        // Came straight in (none gathered yet): they come now at their staging point, still apart from your people.
        if (!q.Spawned) Stage(world, guild, q, site, new Vector2((float)q.StageX, (float)q.StageZ), 500);
        guild.Access.HoldTagged(world, q.Tag, false);
        RadiantQuestsMod.Toast($"You are at the rally point for {site.Name.Trim()}: the attack begins. Strike with them: they can't take it without you.");
        Resend(world, guild, q);
    }

    /// <summary>
    /// The allied soldiers gather at the rally point (his rules): two thirds of the defenders' number (the accurate count from the place's
    /// buildings, or those seen there) and strength, in layers (own, allies, hired), at least <paramref name="fromYou"/> from your people.
    /// </summary>
    static void Stage(World world, GuildSystem guild, Quest q, SiteInfo site, Vector2 rally, float fromYou)
    {
        q.Spawned = true;   // once, whatever comes
        var (area, _, _) = Sizes(site);
        var (people, _) = guild.Access.CampPeople(world, q.Lair, site.At);
        var seen = people.Where(p => p.Standing && p.FromCamp <= area && MustFall(q, p)).ToList();
        var db = RadiantQuestsMod.Context?.Data;
        int owner = guild.Access.FactionIndex(q.Enemy), giver = guild.Access.FactionIndex(q.GiverFaction);
        double unit = seen.Count > 0 && db is not null ? seen.Average(p => Math.Max(0.1, Catalog.PersonUnit(db, p.Record)))
            : guild.Access.DefendersUnit(q.Lair, f => DefendsFor(guild.Access, owner, giver, f));
        if (unit <= 0) unit = Cat.UnitOf.GetValueOrDefault(Cat.Head(q.Enemy), 1);
        int count = Math.Max(1, (int)Math.Round((seen.Count > 0 ? seen.Count : q.GroupSize) * 2.0 / 3));
        int n = guild.SpawnAllies(world, q, rally, count, unit, fromYou);
        if (!q.Launched) guild.Access.HoldTagged(world, q.Tag, true);   // they wait there (off screen) until you come
        RadiantQuestsMod.Detail($"quest #{q.Id}: {n} allies gathered at {rally.X:0},{rally.Y:0}");
    }

    /// <summary>
    /// The allied soldiers come once the defenders can be seen (the place is loaded), or a little later: about half the strength of those really
    /// standing there (his rule; the data's count is only a guess). More defenders than guessed raise the pay to match.
    /// </summary>
    static void TryAllies(World world, GuildSystem guild, Quest q, SiteInfo site, Vector2 rally)
    {
        var (area, _, _) = Sizes(site);
        var (people, _) = guild.Access.CampPeople(world, q.Lair, site.At);
        var defenders = people.Where(p => p.Standing && p.FromCamp <= area && MustFall(q, p)).ToList();
        // The allies keep at it: every half minute those standing are told to attack the nearest defender still up (spread out).
        if (world.Tick % 900 < 150 && defenders.Count > 0)
            foreach (var g in guild.Access.Groups(world).Where(g => g.Tag == q.Tag))
                guild.Access.OrderAttack(world, guild.Access.StandingIds(world, g.Id), [.. defenders.Select(p => p.Id)], g.Faction);
        if (q.Counted || defenders.Count == 0) return;
        q.Counted = true;
        int standing = defenders.Count;
        var db = RadiantQuestsMod.Context?.Data;
        double unit = db is not null ? defenders.Average(p => Math.Max(0.1, Catalog.PersonUnit(db, p.Record))) : Cat.UnitOf.GetValueOrDefault(Cat.Head(q.Enemy), 1);
        double real = Catalog.Fight(unit, standing);
        if (real > q.Score * 1.05)
        {
            int rank = Math.Max(q.Rank, Difficulty.RankOf(real));
            q.Cats = (long)Math.Round(q.Cats * Difficulty.CatsAt(real, rank) / Math.Max(1, Difficulty.CatsAt(q.Score, q.Rank)) / 10) * 10;
            q.Rep = (int)Math.Round(q.Rep * Difficulty.RepAt(real, rank) / Math.Max(1, Difficulty.RepAt(q.Score, q.Rank)));
            q.Score = real;
            RadiantQuestsMod.Toast($"{site.Name.Trim()} is held by {standing}, more than the faction knew: the pay rises to {q.Cats} cats.");
        }
        RadiantQuestsMod.Detail($"quest #{q.Id}: {standing} defenders standing (data guessed {q.GroupSize})");
    }

    /// <summary>The allies are sent back at the defenders standing now (after a contract against you was called off).</summary>
    public static void Resend(World world, GuildSystem guild, Quest q)
    {
        if (guild.Access.Site(q.Lair) is not { } site) return;
        var (area, _, _) = Sizes(site);
        var (people, _) = guild.Access.CampPeople(world, q.Lair, site.At);
        var defenders = people.Where(p => p.Standing && p.FromCamp <= area * 1.6f && MustFall(q, p)).Select(p => p.Id).ToList();
        if (defenders.Count == 0) return;
        foreach (var g in guild.Access.Groups(world).Where(g => g.Tag == q.Tag))
            guild.Access.OrderAttack(world, guild.Access.StandingIds(world, g.Id), defenders, g.Faction, force: true);
    }

    static TrackResult Won(Quest q)
    {
        q.Have = q.Need;
        RadiantQuestsMod.Toast($"{q.Describe()}: the place has fallen. Report to the representative.");
        return TrackResult.Done;
    }

    static TrackResult Failed(World world, GuildSystem guild, Quest q, string why)
    {
        guild.RaidFailed(world, q);
        guild.FailWhy = why;
        return TrackResult.Failed;
    }

    /// <summary>The quest ended: its allied soldiers are sent away (cleared once none of yours is near, as brought-in groups are).</summary>
    public void End(World world, GuildSystem guild, Quest q)
    {
        guild.Access.HoldTagged(world, q.Tag, false);
        guild.RemoveSpawned(world, q);
    }

    /// <summary>Handed in at the representative: an occupation is carried out once nobody of yours is at the place.</summary>
    public bool HandIn(World world, GuildSystem guild, Quest q, ClerkInfo clerk)
    {
        if (q.Occupy.Length > 0) guild.OrderOccupation(q.Lair, q.Occupy, q.GiverFaction);
        return true;
    }
}
