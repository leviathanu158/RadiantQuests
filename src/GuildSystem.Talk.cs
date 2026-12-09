// Radiant Quests for Meitou. GPLv3 or later.
// The guild's own conversations (dialogue framework prototype, 2026-12-02; his roadmap: everything through Kenshi's dialogue). The secretary's
// tree is data (test\MakeData\Talk.cs); this file answers its codes (TalkIds):
//   - "offer k open" (a condition, read only: it also runs for the interface): the clerk's board, as it stands, has a k-th offer for you;
//   - "open work" (an effect, as "What work do you have?" is said): the board is put up and the offers' texts published for the reply buttons;
//   - "take offer k" (an effect, as the reply is chosen): the same take as the guild window's (Accept: every rule and message of it).
// Robustness: a world without this system, a clerk that isn't one, a missing board: the condition says no and the effect does nothing (logged).
// The guild window stays reachable from the conversation (GuildUi's reply), so a broken line never locks a quest.
using System.Runtime.CompilerServices;
using System.Numerics;
using Meitou.Simulation;
using RadiantQuests.Talk;

namespace RadiantQuests;

public sealed partial class GuildSystem
{
    /// <summary>The guild of each running world (the dialogue codes get the world, not the system).</summary>
    static readonly ConditionalWeakTable<World, GuildSystem> s_byWorld = new();

    /// <summary>The guild running <paramref name="world"/>, or null.</summary>
    static GuildSystem? Of(World world) => s_byWorld.TryGetValue(world, out var g) ? g : null;

    /// <summary>Notes this system as <paramref name="world"/>'s (each tick's Inputs: cheap, and a reloaded world is a new one).</summary>
    void BindTalk(World world)
    {
        if (!s_byWorld.TryGetValue(world, out var g) || !ReferenceEquals(g, this)) s_byWorld.AddOrUpdate(world, this);
    }

    /// <summary>The offers' texts for the conversation's reply buttons (display only) and a counter the interface watches.</summary>
    IReadOnlyList<string> _talkTexts = [];
    long _talkStamp;
    /// <summary>Whether the last take from a conversation went through (picks the secretary's answer; set and read in the same step, hashed).</summary>
    bool _tookIt;

    /// <summary>The rank picked in the conversation ("Rank X work."), -1 none (hashed).</summary>
    int _talkRank = -1;

    /// <summary>The board slot of the offer picked before "Just you, or the lot of you?" (-1 none, hashed).</summary>
    int _chosenSlot = -1;

    /// <summary>"All of us.": the clerk, site and board slot for the portrait picker, and a counter the interface watches (display only).</summary>
    (CharacterId Clerk, int Site, int Slot) _partyPick;
    long _partyPickStamp;
    (CharacterId Clerk, int QuestId) _talkHandIn;
    long _talkHandInStamp;

    /// <summary>Condition: the take just made went through.</summary>
    public static bool TookIt(DialogueCheck check) => check.Matches(Of(check.World)?._tookIt == true);

    /// <summary>
    /// The clerk's general work of the rank picked, in board order, at most one per reply slot (the list scrolls): not taken, no trial (those
    /// have their own lines). Reads the board as it stands (never makes one: conditions run for the interface too).
    /// </summary>
    List<Offer> TalkOffers(World world, ClerkInfo clerk) =>
        [.. TalkBoard(world, clerk).Where(o => o.Rank == _talkRank).Take(TalkIds.Offers.Length)];

    /// <summary>The clerk's board's open general work now (none when no board is up).</summary>
    IEnumerable<Offer> TalkBoard(World world, ClerkInfo clerk)
    {
        var at = BoardClerk(clerk);
        long period = Period(world);
        if (_s.Boards.FirstOrDefault(b => b.Site == at.Site && b.Day == period) is not { } board) return [];
        return board.Offers.Where(o => !o.Taken && o.Trial == 0 && TakenAs(o) is null);
    }

    /// <summary>Condition: the board has work of rank <c>tag</c> (so its reply shows).</summary>
    public static bool RankOffered(DialogueCheck check)
    {
        if (Of(check.World) is not { } g || g.TalkClerk(check.Subject, check.Speaker) is not { } clerk) return check.Matches(false);
        // (Only ranks within your standing, his report 2026-12-07: higher ones aren't offered at all.)
        return check.Matches(check.Condition.Tag <= g.Rank && g.TalkBoard(check.World, clerk).Any(o => o.Rank == check.Condition.Tag));
    }

    /// <summary>Condition: the offer in slot <c>tag</c> takes a squad and others of yours stand by the clerk (so "Just you, or the lot of you?").</summary>
    public static bool SquadPossible(DialogueCheck check)
    {
        if (Of(check.World) is not { } g || g.TalkClerk(check.Subject, check.Speaker) is not { } clerk) return check.Matches(false);
        var offers = g.TalkOffers(check.World, clerk);
        int k = check.Condition.Tag;
        return check.Matches(k >= 0 && k < offers.Count && QuestTypes.Of(offers[k].Kind)?.Squads == true && clerk.Party >= 2);
    }

    /// <summary>Effect: an offer that a squad could take was picked: kept for "Just me." / "All of us.".</summary>
    public static void PickOffer(DialogueAct act)
    {
        if (Of(act.World) is not { } g || g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
        var offers = g.TalkOffers(act.World, clerk);
        int k = act.Effect.Value;
        g._chosenSlot = k >= 0 && k < offers.Count ? offers[k].Slot : -1;
    }

    /// <summary>Effect: "Just me." - the picked offer taken solo, as the window's Take.</summary>
    public static void TakeChosen(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._tookIt = false;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk || g._chosenSlot < 0) return;
            var site = g.BoardClerk(clerk).Site;
            // (Taken = a quest was really made: an offer is crossed off even when its targets can't be brought in - audit M17.)
            int before = g._s.NextId;
            g.Accept(act.World, new AcceptOffer(clerk.Id, site, g._chosenSlot) { Tick = act.World.Tick });
            g._tookIt = g._s.Quests.Any(x => x.Id == before);
            g.RefreshTalkOffers(act.World, clerk);
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: take chosen", e); }
    }

    /// <summary>A goods job (bring, find, gear).</summary>
    static bool IsGoods(Quest q) => q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find;

    /// <summary>
    /// The goods jobs a hall clerk can take in by talk, in reply-slot order (his decision #1, 2026-12-07): guild work whose goods you carry
    /// (all, or part of an order: as the window's Hand in). The interface lists the same jobs by the same rule for the lines' texts.
    /// </summary>
    List<Quest> TalkGoods() =>
        [.. _s.Quests.Where(q => q.General && IsGoods(q) && q.Have > q.Delivered).OrderBy(q => q.Id).Take(TalkIds.GoodsReplies.Length)];

    /// <summary>Finished guild work handed in by "I've finished some work." (fights, camps, captures, a courier's last failsafe).</summary>
    List<Quest> TalkDoneWork() => [.. _s.Quests.Where(q => q.General && q.Done && !IsGoods(q)).OrderBy(q => q.Id)];

    /// <summary>Condition: goods job slot <c>tag</c> can be handed in.</summary>
    public static bool GoodsReady(DialogueCheck check) =>
        check.Matches(Of(check.World) is { } g && g.TalkClerk(check.Subject, check.Speaker) is { Rep: false } && check.Condition.Tag >= 0
            && check.Condition.Tag < g.TalkGoods().Count);

    /// <summary>Condition: some finished guild work can be handed in here.</summary>
    public static bool WorkDone(DialogueCheck check) =>
        check.Matches(Of(check.World) is { } g && g.TalkClerk(check.Subject, check.Speaker) is { Rep: false } && g.TalkDoneWork().Count > 0);

    /// <summary>Effect: a goods line was picked: the interface opens the pick window for that job when the talk ends.</summary>
    public static void HandInGoods(DialogueAct act)
    {
        if (Of(act.World) is not { } g || g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
        var goods = g.TalkGoods();
        int k = act.Effect.Value;
        if (k < 0 || k >= goods.Count) return;
        g._talkHandIn = (clerk.Id, goods[k].Id);
        g._talkHandInStamp++;
        g._talkStamp++;   // (the reply texts are asked again: the jobs changed)
        g.Publish(act.World);
    }

    /// <summary>Effect: "I've finished some work." - every finished job handed in, as the window's Hand in does each (all its rules and pay).</summary>
    public static void HandInWork(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._tookIt = false;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
            foreach (var q in g.TalkDoneWork())
            {
                g.HandInQuest(act.World, new HandIn(clerk.Id, q.Id) { Tick = act.World.Tick });
                if (!g._s.Quests.Contains(q)) g._tookIt = true;
            }
            g._talkStamp++;
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: hand in work", e); }
    }

    /// <summary>Last time's squad, every one of them standing by <paramref name="clerk"/> now; null when not (or none remembered).</summary>
    List<CharacterId>? UsualCrewHere(World world, ClerkInfo clerk)
    {
        if (_s.LastParty.Count < 2) return null;
        var near = Access.YoursStanding(world, new Vector2(clerk.Position.X, clerk.Position.Z), PartyReach);
        var crew = new List<CharacterId>();
        foreach (ulong lasting in _s.LastParty)
        {
            var c = world.LastingIds.Find(new LastingId(lasting));
            if (c.IsNone || !near.Contains(c)) return null;
            crew.Add(c);
        }
        return crew;
    }

    /// <summary>Condition: last time's squad is all here ("The usual crew." is offered).</summary>
    public static bool UsualHere(DialogueCheck check) =>
        check.Matches(Of(check.World) is { } g && g.TalkClerk(check.Subject, check.Speaker) is { } clerk && g.UsualCrewHere(check.World, clerk) is not null);

    /// <summary>Effect: "The usual crew." - the picked offer taken by last time's squad, as the picker's Take would.</summary>
    public static void TakeUsual(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._tookIt = false;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk || g._chosenSlot < 0 || g.UsualCrewHere(act.World, clerk) is not { } crew) return;
            int before = g._s.NextId;
            g.Accept(act.World, new AcceptOffer(clerk.Id, g.BoardClerk(clerk).Site, g._chosenSlot, Squad: true, Chosen: crew) { Tick = act.World.Tick });
            g._tookIt = g._s.Quests.Any(x => x.Id == before);
            g.RefreshTalkOffers(act.World, clerk);
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: take with the usual crew", e); }
    }

    /// <summary>After a take the talk goes back to that rank's list (his design, 2026-12-07): its reply texts are made again, the job gone.</summary>
    void RefreshTalkOffers(World world, ClerkInfo clerk)
    {
        if (_talkRank < 0) return;
        _talkTexts = [.. TalkOffers(world, clerk).Select(TalkText)];
        _talkStamp++;
    }

    /// <summary>Effect: "All of us." - the portrait picker opens for the picked offer when the talk ends (who goes is chosen every time).</summary>
    public static void PartyPick(DialogueAct act)
    {
        if (Of(act.World) is not { } g || g.TalkClerk(act.Speaker, act.Target) is not { } clerk || g._chosenSlot < 0) return;
        g._partyPick = (clerk.Id, g.BoardClerk(clerk).Site, g._chosenSlot);
        g._partyPickStamp++;
        g.Publish(act.World);
    }

    /// <summary>Condition: the rank picked is within your standing.</summary>
    public static bool RankAllowed(DialogueCheck check) => check.Matches(Of(check.World) is { } g && g._talkRank >= 0 && g._talkRank <= g.Rank);

    /// <summary>Condition: a trial of kind <c>tag</c> (1 entry, 2 rank) is due.</summary>
    public static bool TrialDueKind(DialogueCheck check) =>
        check.Matches(Of(check.World) is { } g && g.TrialDue() is { } due && due.Kind == check.Condition.Tag);

    /// <summary>Condition: a trial is running.</summary>
    public static bool TrialRunningNow(DialogueCheck check) => check.Matches(Of(check.World)?.TrialRunning == true);

    /// <summary>Effect: a rank was picked ("Rank X work."): its offers' texts are published for the reply buttons.</summary>
    public static void PickRank(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._talkRank = act.Effect.Value;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
            g._talkTexts = [.. g.TalkOffers(act.World, clerk).Select(g.TalkText)];
            g._talkStamp++;
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: pick rank", e); }
    }

    /// <summary>Effect: "I want to join the guild." / "Test me." - the trial due is given as the Trial button gives it.</summary>
    public static void TakeTrialTalk(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._tookIt = false;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
            g.TakeTrial(act.World, clerk.Id);
            g._tookIt = g.TrialRunning;
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: take trial", e); }
    }

    /// <summary>Effect: "I want to give up my trial." - as the journal's Abandon (a trial costs nothing to give up).</summary>
    public static void GiveUpTrialTalk(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            if (g._s.Quests.FirstOrDefault(q => q.Trial > 0) is { } trial) g.AbandonQuest(act.World, trial.Id);
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: give up trial", e); }
    }

    /// <summary>The clerk the conversation is with: the condition's subject (who = the NPC), else its speaker.</summary>
    ClerkInfo? TalkClerk(CharacterId subject, CharacterId speaker) =>
        _clerks.TryGetValue(subject, out var c) ? c : _clerks.TryGetValue(speaker, out var s) ? s : null;

    /// <summary>Condition: the clerk has an offer for you in slot <c>tag</c>.</summary>
    public static bool OfferOpen(DialogueCheck check)
    {
        if (Of(check.World) is not { } g || g.TalkClerk(check.Subject, check.Speaker) is not { } clerk) return check.Matches(false);
        return check.Matches(check.Condition.Tag >= 0 && check.Condition.Tag < g.TalkOffers(check.World, clerk).Count);
    }

    /// <summary>Effect: "What work do you have?" - the clerk's board is put up and its offers' texts published.</summary>
    public static void OpenWork(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk)
            {
                RadiantQuestsMod.Log($"talk: {act.Speaker} is no guild clerk; no work shown");
                return;
            }
            g.BoardFor(act.World, g.BoardClerk(clerk));
            g._talkRank = -1;
            g._talkTexts = [];
            g._talkStamp++;
            g.Publish(act.World);   // now: the conversation window pauses the game, so no tick publishes it
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: open work", e); }
    }

    /// <summary>Effect: the reply in slot val0 was chosen - take that offer as the window's Take does.</summary>
    public static void TakeOffer(DialogueAct act)
    {
        if (Of(act.World) is not { } g) return;
        try
        {
            g._tookIt = false;
            if (g.TalkClerk(act.Speaker, act.Target) is not { } clerk) return;
            var offers = g.TalkOffers(act.World, clerk);
            int k = act.Effect.Value;
            if (k < 0 || k >= offers.Count)
            {
                RadiantQuestsMod.Log($"talk: offer slot {k} is gone (the board changed); nothing taken");
                return;
            }
            int before = g._s.NextId;
            g.Accept(act.World, new AcceptOffer(clerk.Id, g.BoardClerk(clerk).Site, offers[k].Slot) { Tick = act.World.Tick });
            g._tookIt = g._s.Quests.Any(x => x.Id == before);   // (a quest was really made - audit M17)
            g.RefreshTalkOffers(act.World, clerk);
            g.Publish(act.World);
        }
        catch (Exception e) { RadiantQuestsMod.LogException("talk: take offer", e); }
    }

    /// <summary>An offer as a reply button says it (prototype wording: what, rank, pay; the guild's own voice comes later with him).</summary>
    string TalkText(Offer o)
    {
        var (cats, rep) = PayOf(o, Rank);
        return $"{o.Describe()} ({Ranks.Name(o.Rank)}, {cats:N0} cats, {rep} rep)";
    }
}
