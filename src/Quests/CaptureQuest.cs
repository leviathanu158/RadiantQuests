// Radiant Quests for Meitou. GPLv3 or later.
// Capture quests (his design, 2026-11-30): "Capture <name> (<faction>) alive". A named man of an outlaw or enemy faction the town wants caught
// is brought in near the town, alone at low ranks, with a few of his own people higher up. He carries a real Kenshi bounty from the giver's
// side (part of the quest's pay). Knock him out and carry him to the quest giver (the clerk for General work, the faction's representative for
// faction work), lay him down there and hand him in: he is taken away and the bounty cleared, so nothing is paid twice. Killed by your side:
// failed. Killed or taken by others: called off. Turned in at the police instead: the bounty only, the quest fails.
using System.Numerics;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed class CaptureQuest : IQuestType
{
    public const string KindId = "capture";
    public string Kind => KindId;

    static Catalog Cat => RadiantQuestsMod.Catalog;

    /// <summary>Knocking out (not killing) and carrying back is harder than a plain defeat: the fight counts this much more.</summary>
    const double Harder = 1.25;

    /// <summary>The most people in the wanted man's group (him and his guards).</summary>
    const int MostWithHim = 5;

    /// <summary>The share of the pay that is his bounty (shown on him in the game).</summary>
    const double BountyShare = 0.3;

    /// <summary>How near the quest giver he must lie to be handed in.</summary>
    const float HandReach = 450;

    public bool Squads => true;

    /// <summary>Taken with a squad: more of his people with him (at most 8 in all).</summary>
    public double ScaleForSquad(Quest q, Offer offer, int party)
    {
        if (Cat.FindTarget(Catalog.Cull, q.TargetId) is not { } t) return 1;
        int was = Math.Max(1, q.GroupSize);
        int size = Difficulty.SquadSize(was, party, 8);
        if (size <= was) return 1;
        q.GroupSize = size;
        q.Score = Catalog.Fight(CountQuest.Unit(t), size) * Harder;
        return (double)size / was;
    }

    public bool Offered(SettingsCopy set, Tab tab) => set.CaptureQuests && set.SpawnTargets && (tab == Tab.General ? set.Culls : set.FactionQuests);

    public IEnumerable<Candidate> Candidates(BoardContext ctx, int rank)
    {
        if (!WorldAccess.CanCap) yield break;   // a group can't be made at the size planned without Meitou's spawn cap
        var targets = ctx.Tab == Tab.General ? Cat.Culls.Where(t => ctx.Guild.GeneralCull(t, ctx.Giver))
            : Cat.WarTargets.Where(t => ctx.Guild.FactionEnemy(t, ctx.Giver));
        foreach (var t in targets)
        {
            // Wanted men are local trouble: only people that live in the regions around the town.
            if (!ctx.Survey.SpawnsHere(Cat, t)) continue;
            var templates = ctx.Survey.LocalTemplates(Cat, t);
            if (templates.Count == 0) continue;
            double unit = CountQuest.Unit(t);
            var sizes = new List<int>();
            for (int n = 1; n <= MostWithHim; n++)
            {
                // Alone at E and D (his rule): guards only from rank C up.
                if (n > 1 && rank < 2) break;
                if (!templates.Any(id => Cat.TemplateMaxSize.GetValueOrDefault(id, 0) >= n)) continue;
                if (Difficulty.RankOf(Catalog.Fight(unit, n) * Harder) == rank) sizes.Add(n);
            }
            if (sizes.Count == 0) continue;
            int size = sizes[ctx.Dice.Int(0, sizes.Count - 1)];
            string name = (ctx.Guild.Access.RandomName(ctx.Dice.Next(), ctx.Dice.Chance(0.3)) ?? "").Trim();
            if (name.Length == 0) continue;
            yield return new Candidate(new Offer
            {
                Kind = Kind, TargetId = t.Id, TargetName = $"{name} ({t.Name.Trim()})", Rank = rank, Need = 1, GroupSize = size,
                Score = Catalog.Fight(unit, size) * Harder, Recipient = name,
            }, 0.7, false);
        }
    }

    public bool Accept(World world, GuildSystem guild, Quest q, Offer offer, Vector2 at)
    {
        if (Cat.FindTarget(Catalog.Cull, q.TargetId) is not { } t) return false;
        var survey = Survey.Of(world, guild.Access, Cat, at, guild.Settings.TargetRange);
        for (int attempt = 0; attempt < 3; attempt++)
            if (guild.SpawnNear(world, q, t, survey, want: Math.Max(1, q.GroupSize), stray: false) is { } g)
            {
                if (g.Size != q.GroupSize) RadiantQuestsMod.Detail($"quest #{q.Id}: {q.Recipient}'s group came {g.Size} strong (planned {q.GroupSize})");
                // Fewer came than the pay was set for (a squad's size beyond what the group can be): the pay follows the fight (review
                // 2026-12-01). Never raised here.
                if (g.Size > 0 && g.Size < q.GroupSize)
                {
                    double f = Catalog.Fight(1, g.Size) / Catalog.Fight(1, q.GroupSize);
                    q.Cats = (long)Math.Round(q.Cats * f / 10) * 10;
                    q.Rep = (int)Math.Round(q.Rep * f);
                    q.Score *= f;
                }
                q.GroupSize = g.Size;
                q.Bounty = (int)Math.Max(50, Math.Round(q.Cats * BountyShare / 10) * 10);
                return true;
            }
        RadiantQuestsMod.Toast($"Nobody has seen {q.Recipient} around here lately. Pick another quest.");
        return false;
    }

    /// <summary>Defeats never count: he is wanted alive.</summary>
    public bool Counts(Quest q, PersonFacts person, string race, string familyHead) => false;

    public TrackResult Track(World world, GuildSystem guild, Quest q, List<Vector2> markers)
    {
        var access = guild.Access;
        var group = access.Groups(world).Where(g => g.Tag == q.Tag).OrderBy(g => g.Id).FirstOrDefault();
        if (group is null) return Gone(world, guild, q);
        // Off screen: his group's place.
        if (!access.Loaded(world, group.Id))
        {
            q.Have = 0;
            markers.Add(group.At);
            return TrackResult.Going;
        }
        // First seen: the group's leader is the wanted man; he gets his name and his bounty.
        if (q.WantedLasting == 0)
        {
            var him = access.LeaderOf(world, group.Id);
            if (him.IsNone) { markers.Add(group.At); return TrackResult.Going; }
            q.WantedLasting = access.LastingOf(world, him);
            access.SetName(world, him, q.Recipient);
            int giver = access.FactionIndex(q.GiverFaction);
            if (access.AssignBounty(world, him, giver, q.Bounty) <= 0) q.Bounty = 0;   // a faction that books no bounties: the quest's word only
            RadiantQuestsMod.Detail($"quest #{q.Id}: {q.Recipient} named, bounty {q.Bounty}");
        }
        if (access.Captive(world, q.WantedLasting) is not { } c) return Gone(world, guild, q);
        if (!c.Alive) return Died(world, guild, q);
        int giverIndex = access.FactionIndex(q.GiverFaction);
        if (c.CarriedByYours) q.WantedCarried = world.Tick;
        // Locked up: turned in at the police by your side (carried there just now: his rule, the bounty only, the quest fails), or arrested
        // by others (the giver's guards, slavers: called off, no penalty - audit M3).
        if (c.Imprisoned && !c.InYourCage && (q.Bounty == 0 || !access.WantedBy(world, c.Id, giverIndex)))
        {
            if (Yours(world, q.WantedCarried))
            {
                RadiantQuestsMod.Toast($"{q.Recipient} was turned in for the bounty. The guild's contract is void.");
                return TrackResult.Failed;
            }
            RadiantQuestsMod.Toast($"{q.Recipient} was arrested by someone else. Called off, no penalty.");
            return TrackResult.CallOff;
        }
        // Free and his bounty ran out: it is raised again (it lasts a while per cat in Kenshi).
        if (!c.Imprisoned && q.Bounty > 0 && !access.WantedBy(world, c.Id, giverIndex)) access.AssignBounty(world, c.Id, giverIndex, q.Bounty);
        q.Have = c.Down && (c.CarriedByYours || c.InYourCage || access.YoursNear(world, c.Id, 300)) ? 1 : 0;
        if (!c.CarriedByYours) markers.Add(c.At);
        return TrackResult.Going;
    }

    /// <summary>He is no longer in the world: killed by your side (failed) or taken by someone else (called off).</summary>
    /// <summary>Whether your side did something to him (struck him, carried him) within the defeat window.</summary>
    static bool Yours(World world, long tick) => tick >= 0 && world.Tick - tick <= GuildSystem.DefeatWindowTicks;

    static TrackResult Gone(World world, GuildSystem guild, Quest q)
    {
        if (Yours(world, q.WantedHit)) return Died(world, guild, q);
        RadiantQuestsMod.Toast($"Someone else got to {q.Recipient} before you. Called off, no penalty.");
        return TrackResult.CallOff;
    }

    static TrackResult Died(World world, GuildSystem guild, Quest q)
    {
        // (Your blow, not a count: Counts is false for him, so the old check never saw your side - audit M2.)
        if (Yours(world, q.WantedHit))
        {
            RadiantQuestsMod.Toast($"{q.Recipient} is dead. They wanted them alive: the quest failed.");
            return TrackResult.Failed;
        }
        RadiantQuestsMod.Toast($"{q.Recipient} was killed by someone else. Called off, no penalty.");
        return TrackResult.CallOff;
    }

    public void End(World world, GuildSystem guild, Quest q) => guild.RemoveSpawned(world, q);

    /// <summary>
    /// He must lie knocked out near the giver. Carried by one of yours: they are told to lay him down, and the hand-in goes through once he is
    /// on the ground. Handed in: his bounty is cleared (no double pay) and he is taken away.
    /// </summary>
    public bool HandIn(World world, GuildSystem guild, Quest q, ClerkInfo clerk)
    {
        var access = guild.Access;
        var here = new Vector2(clerk.Position.X, clerk.Position.Z);
        if (q.WantedLasting == 0 || access.Captive(world, q.WantedLasting) is not { Alive: true } c || Vector2.Distance(c.At, here) > HandReach)
        {
            RadiantQuestsMod.Toast($"Bring {q.Recipient} here, knocked out, to hand them in.");
            return false;
        }
        if (!c.Down)
        {
            RadiantQuestsMod.Toast($"{q.Recipient} is awake. Knock them out first.");
            return false;
        }
        if (c.CarriedByYours)
        {
            access.PutDown(world, c.Carrier);
            RadiantQuestsMod.Toast($"Lay {q.Recipient} down here, then hand them in.");
            return false;
        }
        access.ClearBounty(world, c.Id, access.FactionIndex(q.GiverFaction));
        var group = access.Groups(world).Where(g => g.Tag == q.Tag).OrderBy(g => g.Id).FirstOrDefault();
        // (Taken away at the world's next slow step: removal is refused where a hand-in runs.)
        if (group is not null) guild.RemoveSoon(group.Key);
        RadiantQuestsMod.Toast($"{clerk.Name.Trim() switch { "" => "The clerk", var n => n }} has {q.Recipient} taken away.");
        return true;
    }
}
