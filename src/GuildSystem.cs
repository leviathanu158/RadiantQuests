// Radiant Quests for Meitou. GPLv3 or later.
// The guild engine: everything shared by all quest types. It finds the clerks, keeps the boards (GuildSystem.Boards.cs), takes, tracks, times
// out and pays quests, keeps rep, ranks and faction points, saves and publishes the view. What a quest IS (what to offer, what counts, where
// its targets are) lives in the quest types (Quests\*.cs); every read or change of Meitou's world goes through WorldAccess.
// Everything here runs in the world's serial steps; the interface only reads the published GuildView and queues commands.
using System.Numerics;
using System.Text.Json;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace RadiantQuests;

/// <summary>A guild clerk the interface can open the window at.</summary>
public sealed record ClerkInfo(CharacterId Id, int Site, string Faction, string FactionName, string TownName, Vector3 Position)
{
    /// <summary>
    /// A faction representative (his design, 2026-11-30): one of the town owner's own people living in the town, who gives that faction's
    /// work; the guild clerk gives the General work. A town with none: the clerk gives both, as before.
    /// </summary>
    public bool Rep { get; init; }
    /// <summary>A town's barman standing in as its rep (his rule, 2026-12-07: a town with no suitable rep): still its keeper too (a courier's
    /// fallback recipient).</summary>
    public bool Keeper { get; init; }
    public string Name { get; init; } = "";
    /// <summary>How many of your characters stand near them now (a squad contract's party).</summary>
    public int Party { get; init; }
}

public sealed record QuestView(int Id, string Text, int Rank, int Have, int Need, double HoursLeft, long Cats, int Rep, bool Done, bool General,
    string GiverName, IReadOnlyList<Vector2> Targets, string TargetId = "", string Band = "", string Town = "", int Relation = 0)
{
    public string Kind { get; init; } = "";
    /// <summary>What a second click on Abandon will do ("Sure? -24 rep"): shown on the first click (audit M25).</summary>
    public string AbandonNote { get; init; } = "";
    /// <summary>The town (site) where it was taken and is handed in.</summary>
    public int Site { get; init; } = -1;
    /// <summary>The clerk's rumour of where to get its item ("" none), and what a better one costs now (0: none to buy).</summary>
    public string Rumour { get; init; } = "";
    public long RumourCost { get; init; }
    /// <summary>The same rumour for guild rep (0: none), and a day more's price (0: not offered: done, no limit, or bought already).</summary>
    public long RumourRep { get; init; }
    public long ExtendCost { get; init; }
    public bool MarkersHidden { get; init; }
    /// <summary>Goods already handed in (a goods quest's Have counts them plus what your characters carry).</summary>
    public int Delivered { get; init; }
    /// <summary>A squad contract's party size and how many of yours fought for it (0 and 0 without a party).</summary>
    public int Party { get; init; }
    public int Fighters { get; init; }
    /// <summary>Test channel: the places the quest tracks, shown on the map or not (fights show only near).</summary>
    public int Tracked { get; init; }
}

public sealed record OfferView(int Slot, string Text, int Rank, long Cats, int Rep, bool Taken, bool Locked, int Relation = 0, string Band = "")
{
    /// <summary>The offer can be taken "Alone" or "With squad" (squad contracts).</summary>
    public bool Squads { get; init; }
    /// <summary>Who you took this same job from at another board ("" not taken): shown greyed here (his rule, 2026-12-08).</summary>
    public string Elsewhere { get; init; } = "";
}

public sealed record BoardView(int Site, long Day, IReadOnlyList<OfferView> Offers, IReadOnlyList<OfferView> FactionOffers, int RerollCost = 0);

/// <summary>Your standing with one faction's guild: its Faction board rank and lifetime points.</summary>
public sealed record FactionStanding(int Rank, long Points, long NextRankAt, float Relation = 0)
{
    /// <summary>Faction jobs finished for it (the service record).</summary>
    public int Served { get; init; }
    /// <summary>A big mission is earned and not taken; game hours left of a failure's lock (0 none).</summary>
    public bool MissionOpen { get; init; }
    public double MissionLockedHours { get; init; }
}

/// <summary>What the interface shows, made by the world after a change (never touched by the world again).</summary>
/// <summary>A town whose faction representative a guild hall points you to: its site, faction name, town name and centre.</summary>
public sealed record RepTown(int Site, string FactionName, string TownName, Vector2 At);

public sealed record GuildView(long Tick, double Hours, long Lifetime, long Balance, int Rank, long NextRankAt, IReadOnlyList<QuestView> Quests,
    IReadOnlyDictionary<int, BoardView> Boards, IReadOnlyDictionary<CharacterId, ClerkInfo> Clerks,
    IReadOnlyDictionary<string, FactionStanding> Factions)
{
    /// <summary>Progression: a member yet, the trial the clerk would give now ("" none), the ranks whose reward is due, and the choices.</summary>
    public bool Member { get; init; } = true;
    /// <summary>Per guild hall (site): the faction representatives it knows of (RepTownsFor).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<RepTown>> HallReps { get; init; } = new Dictionary<int, IReadOnlyList<RepTown>>();
    public string TrialDue { get; init; } = "";
    public IReadOnlyList<int> RewardsDue { get; init; } = [];
    public IReadOnlyList<RewardChoice> RewardChoices { get; init; } = [];
    /// <summary>Factions (indices) your fight quests are after: their people are never asked for rumours (his rule, 2026-11-25).</summary>
    public IReadOnlySet<int> TargetFactions { get; init; } = new HashSet<int>();
    /// <summary>The town barmen who can still point you to the nearest guild hall (empty once one has: his rule, 2026-12-09).</summary>
    public IReadOnlySet<CharacterId> HallPointers { get; init; } = new HashSet<CharacterId>();
    /// <summary>Courier recipients placed in the world now (person to quest id): the right-click "Deliver the guild parcel" row.</summary>
    public IReadOnlyDictionary<CharacterId, int> Recipients { get; init; } = new Dictionary<CharacterId, int>();
    /// <summary>The rep store of the clerk the window last opened it at (null: not opened, or a new period not rolled yet).</summary>
    public StoreView? Store { get; init; }
    /// <summary>The pick window's list (a hand-in of goods being chosen), or null.</summary>
    public HandInView? HandIn { get; init; }
    /// <summary>The guild conversation's offer texts (reply slot order) and a counter that changes with them (GuildSystem.Talk).</summary>
    public IReadOnlyList<string> TalkTexts { get; init; } = [];
    /// <summary>"All of us." in the guild conversation: the clerk, site and board slot the portrait picker opens for, and its counter.</summary>
    public (CharacterId Clerk, int Site, int Slot) PartyPick { get; init; }
    public long PartyPickStamp { get; init; }
    public long TalkStamp { get; init; }
    /// <summary>A goods job picked to hand in by talk: the clerk and the quest the pick window opens for, and its counter.</summary>
    public (CharacterId Clerk, int QuestId) TalkHandIn { get; init; }
    public long TalkHandInStamp { get; init; }
}

public sealed partial class GuildSystem : ITickSystem, IPausedCommandHandler, IStateHashed, IModSaveData, ICharacterDeathObserver, IWorldReady
{
    /// <summary>The newest view of the running world (the interface's thread reads it).</summary>
    static GuildView? s_view;

    public static GuildView? View => Volatile.Read(ref s_view);

    /// <summary>How close (world units) one of your characters must stand to the clerk to take or hand in a quest.</summary>
    const float ClerkReach = 300;

    /// <summary>How near a guild hall's clerk counts as at the hall (its compound is ~700 across).</summary>
    const float HallReach = 900;

    readonly PopulationData _data;
    readonly int[] _guildFactions;
    readonly Dictionary<string, int> _designations = new(StringComparer.Ordinal);
    /// <summary>Where each quest's targets are now (quest id; refreshed every few seconds; read from the world, not saved).</summary>
    readonly Dictionary<int, List<Vector2>> _markers = [];
    GuildState _s = new();
    SettingsCopy _set = SettingsCopy.Defaults;
    Dictionary<CharacterId, ClerkInfo> _clerks = [];
    /// <summary>When each town's clerk was first seen in this stretch (ticks; hashed): its board waits for the place around to load.</summary>
    readonly SortedDictionary<int, long> _siteSeen = [];

    long _lastScan = long.MinValue / 2, _lastPublish = long.MinValue / 2, _lastTrack = long.MinValue / 2;
    bool _dirty = true;

    public GuildSystem(PopulationData data, PopulationSystem? population)
    {
        _data = data;
        Access = new WorldAccess(data, population);
        AccessNow = Access;
        PlayerFactionNow = data.PlayerFaction;
        _guildFactions = [.. RadiantQuestsMod.Catalog.GuildFactions.Select(data.FactionIndex).Where(i => i >= 0).Order()];
    }

    /// <summary>The one layer that talks to Meitou.</summary>
    public WorldAccess Access { get; }

    /// <summary>The running world's access, for quest types' checks that get no guild (big missions' defenders).</summary>
    public static WorldAccess? AccessNow { get; private set; }

    /// <summary>Your faction's index.</summary>
    public int PlayerFaction => _data.PlayerFaction;

    /// <summary>Your faction's index in the running world (for checks that get no guild); -1 none.</summary>
    public static int PlayerFactionNow { get; private set; } = -1;

    /// <summary>A faction's string id from its index ("" unknown).</summary>
    public string FactionId(int index) => _data.FactionId(index) ?? "";

    /// <summary>A faction's name.</summary>
    public string FactionName(string id) => Cat.FactionNames.GetValueOrDefault(id, id).Trim();

    /// <summary>Your rank with a faction.</summary>
    public int FactionRank(string faction) => RankWith(faction);

    /// <summary>The settings as this tick sees them.</summary>
    public SettingsCopy Settings => _set;

    static Catalog Cat => RadiantQuestsMod.Catalog;

    /// <summary>Your guild rank: the one your trials have won (no higher than your rep allows); with trials off, the one your rep gives.</summary>
    int Rank => RadiantQuestsMod.Settings.Trials ? Math.Min(_s.Promoted, _set.RankOf(_s.Lifetime)) : _set.RankOf(_s.Lifetime);

    /// <summary>Your rank on <paramref name="faction"/>'s Faction board (from your lifetime points with it).</summary>
    int RankWith(string faction) => _set.FactionRankOf(_s.PointsWith(faction));

    public string TownName(int site) => site >= 0 && site < _data.Sites.Count ? _data.Sites[site].Town.Name : "the town";

    #region Tick

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        _set = RadiantQuestsMod.Settings.Copy();
        BindTalk(world);
        foreach (var c in commands)
        {
            if (c is not GuildCommand) continue;
            RadiantQuestsMod.Detail($"command at tick {world.Tick}: {c}");
            using var timed = Perf.Time("cmd " + c.GetType().Name);
            try
            {
                switch (c)
                {
                    case OpenBoard o: Open(world, o.Clerk); break;
                    case AcceptOffer a: Accept(world, a); break;
                    case RerollBoard r: Reroll(world, r.Clerk); break;
                    case HandIn h: HandInQuest(world, h); break;
                    case Abandon a: AbandonQuest(world, a.QuestId); break;
                    case BuyRumour br: BuyBetterRumour(world, br); break;
                    case TakeTrialCmd tt: TakeTrial(world, tt.Clerk); break;
                    case ClaimRankReward rr: ClaimReward(world, rr); break;
                    case AskTownsfolk at: AskTown(world, at); break;
                    case DeliverParcel dp: Deliver(world, dp); break;
                    case OpenStore os:
                        if (_clerks.TryGetValue(os.Clerk, out var sc)) { StoreFor(world, sc); _storeClerk = os.Clerk; }
                        break;
                    case BuyStore bs: BuyStoreItem(world, bs); break;
                    case ReserveStore rs: ReserveStoreItem(world, rs); break;
                    case BuyCrate bc: OpenCrate(world, bc); break;
                    case BuyStoreMap bm: BuyMap(world, bm); break;
                    case BuyRumourRep brr: BuyRumourWithRep(world, brr); break;
                    case ExtendQuestCmd eq: ExtendQuest(world, eq); break;
                    case ShowHandIn sh: OpenHandIn(world, sh.Clerk, sh.QuestId); break;
                    case HandInPicked hp: HandInPick(world, hp); break;
                    case CancelHandIn ch:
                        if (_handInView?.QuestId == ch.QuestId) CloseHandIn();
                        break;
                    case ToggleMarkers tm:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tm.QuestId) is { } hq) { hq.MarkersHidden = !hq.MarkersHidden; _dirty = true; }
                        break;
                    case TestKill k: TestCount(world, k.TargetId); break;
                    case TestRepRaw rr2: GainRep(rr2.Amount); break;
                    case TestRep r:
                        GainRep(r.Amount);
                        // (Testing only: the test channel and the debug key also make you a member at the rank your rep gives.)
                        _s.Member = true;
                        _s.Promoted = Math.Max(_s.Promoted, _set.RankOf(_s.Lifetime));
                        break;
                    case TestFinish f: TestFinishQuest(world, f.QuestId); break;
                    case TestVariety tv: TestVarietySurvey(world, tv.Clerk, tv.Days); break;
                    case TestStandingCmd ts:
                        if (_clerks.TryGetValue(ts.Clerk, out var tsc)) { _s.FactionPoints[tsc.Faction] = ts.Points; _s.Served[tsc.Faction] = ts.Served; _s.MissionLock.Remove(tsc.Faction); _s.MissionsTaken.Remove(tsc.Faction); _dirty = true;
                            RadiantQuestsMod.Log($"test standing: {tsc.Faction} points {ts.Points}, served {ts.Served}, rank {Ranks.Name(RankWith(tsc.Faction))}, mission open {MissionOpen(tsc.Faction)}"); }
                        break;
                    case TestAlliesCmd tal:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tal.QuestId) is { } alq)
                        {
                            var site = Access.Site(alq.Lair);
                            foreach (var g in Access.Groups(world).Where(g => g.Tag == alq.Tag))
                                RadiantQuestsMod.Log($"test allies: group {g.Id} {g.FactionId} {g.TemplateId} size {g.Size} standing {g.Standing} loaded {Access.Loaded(world, g.Id)} at {g.At.X:0},{g.At.Y:0} ({(site is null ? 0 : Vector2.Distance(g.At, site.At)):0} from the place)");
                            RadiantQuestsMod.Log("test allies ids: " + string.Join(" ", Access.Groups(world).Where(g => g.Tag == alq.Tag)
                                .SelectMany(g => Access.StandingIds(world, g.Id)).Select(c => $"c:{c.Slot}.{c.Generation}")));
                        }
                        break;
                    case TestBrawlCmd tb:
                        {
                            // Test only: everyone (not yours) within R of the point who isn't fighting is ordered at the nearest hostile one there.
                            var table = world.Characters;
                            var combat = world.Systems.OfType<Meitou.Simulation.Combat.CombatSystem>().FirstOrDefault();
                            var here = new List<(CharacterId Id, int Slot, int Faction, Vector3 At)>();
                            for (int s = 0; s < table.HighWater; s++)
                                if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: false, Medical.Incapacitated: false } bc
                                    && Vector2.Distance(new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z), new Vector2(tb.X, tb.Z)) <= tb.R)
                                    here.Add((table.IdOf(s), s, bc.Faction, table.Next[s].Position));
                            int ordered = 0;
                            foreach (var a in here)
                            {
                                if (combat is not null && combat.StateOf(a.Id).Fighting) continue;
                                var foe = here.Where(b => b.Faction != a.Faction && _data.Relations.IsHostile(a.Faction, b.Faction))
                                    .OrderBy(b => Vector3.DistanceSquared(a.At, b.At)).ThenBy(b => b.Slot).Select(b => b.Id).FirstOrDefault();
                                if (foe.IsNone) continue;
                                Access.OrderAttack(world, a.Id, foe);
                                ordered++;
                            }
                            RadiantQuestsMod.Log($"test brawl: {here.Count} there, {ordered} ordered; standing by faction: "
                                + string.Join(", ", here.GroupBy(h => _data.FactionId(h.Faction) ?? "?").OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Count()}")));
                        }
                        break;
                    case TestQuietCmd tqc:
                        {
                            // A quiet spot for a test fight: open ground, 8000+ from every settlement, nobody within 3000; searched outward.
                            var from = new Vector2(tqc.X, tqc.Z);
                            var groups = Access.Groups(world).Select(g => g.At).ToList();
                            Vector2? found = null;
                            for (float r = 4000; r <= 60000 && found is null; r += 2000)
                                for (int i = 0; i < 36 && found is null; i++)
                                {
                                    var p = from + new Vector2((float)Math.Cos(i * Math.PI / 18), (float)Math.Sin(i * Math.PI / 18)) * r;
                                    if (Access.SitesNear(p, 8000).Count > 0 || groups.Any(g => Vector2.Distance(g, p) < 3000)) continue;
                                    if (Access.SpotProblem(world, p, p + new Vector2(10, 0)) is null) found = p;
                                }
                            RadiantQuestsMod.Log(found is { } q2 ? $"test quiet spot: {q2.X:0} {q2.Y:0}" : "test quiet spot: none");
                        }
                        break;
                    case TestRaidAgeCmd tra:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tra.QuestId) is { Launched: true } aged)
                        {
                            aged.LaunchHours -= tra.Hours;
                            RadiantQuestsMod.Log($"test raid age: quest #{aged.Id} launched {world.GameHours - aged.LaunchHours:0.0} game hours ago");
                        }
                        break;
                    case TestOccupyCmd toc:
                        if (_clerks.TryGetValue(toc.Clerk, out var occClerk))
                        {
                            var place = Access.SitesNear(new Vector2(occClerk.Position.X, occClerk.Position.Z), RaidQuest.Reach)
                                .FirstOrDefault(x => x.Name.Contains(toc.Place, StringComparison.OrdinalIgnoreCase));
                            string? version = place is null ? null : Access.OccupyVersion(place.Index, occClerk.Faction);
                            RadiantQuestsMod.Log($"test occupy: {place?.Name ?? "no place"} (site {place?.Index}, version in place {(place is null ? "" : Access.VersionAt(place.Index) is { Length: > 0 } v ? v : "its own")}) -> {version ?? "no version for " + occClerk.Faction}");
                            if (place is not null && version is not null) OrderOccupation(place.Index, version, occClerk.Faction);
                        }
                        break;
                    case TestRaidsCmd trc:
                        if (_clerks.TryGetValue(trc.Clerk, out var trClerk))
                            foreach (var t in RaidQuest.Targets(this, trClerk.Site, _data.FactionIndex(trClerk.Faction)))
                                RadiantQuestsMod.Log($"raid target: {t.Site.Name.Trim()} ({t.Enemy}) {t.Defenders} defenders, rank {Ranks.Name(Difficulty.RankOf(t.Score))}, {(t.Occupy is null ? "raid only" : "occupy: " + t.Occupy)}{(t.Outmatched ? ", OUTMATCHED" : "")}, {Vector2.Distance(t.Site.At, new Vector2(trClerk.Position.X, trClerk.Position.Z)):0} away");
                        break;
                    case TestRecruitCmd tr: RadiantQuestsMod.Log($"test recruit: {Access.TestRecruit(world, Math.Clamp(tr.Count, 1, 12))} joined your squad"); break;
                    case TestSquadSizeCmd tz:
                    {
                        // At least that many of yours (squad quests need 2+): recruits only what is missing.
                        int have = Access.TestYoursCount(world), want = Math.Clamp(tz.Count, 1, 12);
                        int made = have < want ? Access.TestRecruit(world, want - have) : 0;
                        RadiantQuestsMod.Log($"test squad size: had {have}, {made} joined, now {have + made}");
                        break;
                    }
                    case TestOfferCmd to: TestOffer(world, to.Clerk, to.Kind, to.Rank, to.Take, to.Filter, to.Squad); break;
                    case TestGiveItem tg:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tg.QuestId) is { } gq
                            && Access.NearestYours(world, new Vector2(gq.AnchorX, gq.AnchorZ), ClerkReach * 4) is var who && who != CharacterId.None)
                        {
                            string record = ItemCat.MembersOf(gq.TargetId).OrderBy(r => r, StringComparer.Ordinal).First();
                            // (99: what is still needed; gear at the top grade, so its worth is enough.)
                            int count = tg.Count >= 99 ? Math.Max(1, gq.Need - gq.Have) : Math.Max(1, tg.Count);
                            for (int n = 0; n < count; n++) Access.Give(world, who, record, 1, level: gq.MinWorth > 0 ? 100 : -1);
                            RadiantQuestsMod.Log($"test: gave {tg.Count} x {record} for quest #{gq.Id}");
                        }
                        break;
                    case TestHerds th:
                    {
                        var me = Access.NearestYours(world, Vector2.Zero, float.MaxValue);
                        var here = me == CharacterId.None ? null : Access.At(world, me);
                        foreach (var g in Access.Groups(world).Where(g => here is { } h && Vector2.Distance(g.At, h) < 400000
                                     && (g.TemplateId + " " + (_data.Db.Find(g.TemplateId)?.Name ?? "") + " " + (Cat.FactionNames.GetValueOrDefault(g.FactionId ?? "", ""))).Contains(th.Filter, StringComparison.OrdinalIgnoreCase))
                                     .OrderBy(g => Vector2.Distance(g.At, here!.Value)).Take(8))
                        {
                            var ages = Access.Members(world, g.Id).Select(m => WorldAccess.AgeOf(world, m.Id)).ToList();
                            RadiantQuestsMod.Log($"test herds: {_data.Db.Find(g.TemplateId)?.Name} ({g.TemplateId}) at {g.At.X:0},{g.At.Y:0} standing {g.Standing}/{g.Size}, mean age {g.Age:0.00}, strength {g.Strength:0.00}, "
                                + $"loaded {ages.Count} ages: {string.Join(" ", ages.Select(a => a is { } v ? v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-"))}");
                        }
                        break;
                    }
                    case TestCourier tc:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tc.QuestId) is { } cr)
                        {
                            var pc = Access.FindTagged(world, cr.Tag);
                            var amb = GroupByKey(world, cr, cr.AmbushKey);
                            string members = amb is null ? "" : string.Join(" ", Access.Standing(world, amb.Id).Select(m => Access.At(world, m) is { } ma
                                ? $"{ma.X:0},{ma.Y:0}{(Access.Fighting(world, m) ? "F" : "")}" : "?"));
                            RadiantQuestsMod.Log($"test courier #{cr.Id}: parcel {(pc is { } pp ? $"at {pp.At.X:0},{pp.At.Y:0} yours {pp.Yours} alive {pp.HolderAlive} ground {pp.OnGround} down {Access.DownOrCarried(world, pp.Holder)} hidden {Access.Hidden(world, pp.Holder)}" : "none")}"
                                + $"; progress {cr.Progress:0}/{cr.StartDist:0} next roll {cr.NextRoll:0} ambushes {cr.Ambushes} chasing {cr.AmbushSince >= 0} stolen {cr.StolenSince:0.00}"
                                + $"; group {(amb is null ? "none" : $"{amb.Id} at {amb.At.X:0},{amb.At.Y:0} standing {amb.Standing}/{amb.Size} loaded {Access.Loaded(world, amb.Id)} held {world.Platoons.Find(amb.Id)?.Held} members {members}")}");
                        }
                        break;
                    case TestNewBoard nb:
                        if (_clerks.TryGetValue(nb.Clerk, out var nbc))
                        {
                            var bc = BoardClerk(nbc);
                            _s.Boards.RemoveAll(b => b.Site == bc.Site);
                            var nbb = BoardFor(world, bc);
                            RadiantQuestsMod.Log($"test new board at {TownName(bc.Site)}: {nbb.Offers.Count} general, {nbb.FactionOffers.Count} faction");
                            _dirty = true;
                        }
                        break;
                    case TestWanted tw:
                        if (_s.Quests.FirstOrDefault(x => x.Id == tw.QuestId) is { } wq)
                            RadiantQuestsMod.Log(wq.WantedLasting == 0 ? $"test wanted #{wq.Id}: not seen yet" + (Access.Groups(world).Where(g => g.Tag == wq.Tag).OrderBy(g => g.Id).FirstOrDefault() is { } wg ? $", group at {wg.At.X:0} {wg.At.Y:0}" : ", no group")
                                : Access.Captive(world, wq.WantedLasting) is { } wc
                                    ? $"test wanted #{wq.Id}: c:{wc.Id} at {wc.At.X:0} {wc.At.Y:0} alive {wc.Alive} down {wc.Down} carried {wc.CarriedByYours} jailed {wc.Imprisoned}"
                                    : $"test wanted #{wq.Id}: gone");
                        else RadiantQuestsMod.Log($"test wanted #{tw.QuestId}: no such quest");
                        break;
                    case TestAmbush ta2:
                        if (_s.Quests.FirstOrDefault(x => x.Id == ta2.QuestId) is { Kind: ItemQuestKinds.Courier } cq)
                        {
                            cq.NextRoll = Math.Min(cq.NextRoll, cq.Progress);
                            cq.ForceAmbush = true;
                        }
                        break;
                    case TestHerd th: TestHerdReport(world, th.QuestId); break;
                    case TestSetAges ta:
                        if (_s.Quests.FirstOrDefault(x => x.Id == ta.QuestId) is { } aq
                            && Access.Groups(world).FirstOrDefault(g => g.Tag == aq.Tag) is { } ag)
                            RadiantQuestsMod.Log($"test: set {Access.SetAgesEach(world, ag.Id, ta.Ages)} ages in quest #{aq.Id}'s group");
                        break;
                    case TestBreakSpawn b:
                        // As if the quest's brought-in group came out broken (test channel only).
                        if (_s.SpawnChecks.Concat(Access.Groups(world).Where(g => g.ModSpawned && g.Tag == $"radiantquests:{b.QuestId}")
                                .Select(g => KeyValuePair.Create(g.Key, new SpawnCheck { Template = g.TemplateId, Quest = b.QuestId })))
                            .FirstOrDefault(kv => kv.Value.Quest == b.QuestId) is { Value: not null } hit)
                        {
                            _s.SpawnChecks.Remove(hit.Key);
                            SpawnBroke(hit.Key, hit.Value, "test");
                            _dirty = true;
                        }
                        break;
                    case TestSkip k:
                        // As if that many game hours had passed for the mod's own clocks (test channel only): quest deadlines, the
                        // brought-in groups' removal timers, the out-of-reach and straggler timers, the top-up wait.
                        foreach (var q in _s.Quests)
                        {
                            if (q.Deadline < double.MaxValue / 2) q.Deadline -= k.Hours;
                            if (q.NearSince >= 0) q.NearSince -= k.Hours;
                            if (q.LastContact >= 0) q.LastContact -= k.Hours;
                            q.LastRefill -= k.Hours;
                            if (q.StolenSince >= 0) q.StolenSince -= k.Hours;
                            if (q.AmbushSince >= 0) q.AmbushSince = Math.Max(0, q.AmbushSince - k.Hours);
                        }
                        foreach (var key in _s.SpawnDefeats.Keys.ToList()) _s.SpawnDefeats[key] -= k.Hours;
                        _dirty = true;
                        break;
                }
            }
            catch (Exception e)
            {
                RadiantQuestsMod.Log($"{c.GetType().Name} failed: {e.Message}");
            }
        }
        // The window shows a button's result at once, paused or not (Meitou's paused step runs these inputs: IPausedCommandHandler, audit
        // M20); an open hand-in list also after the game's own commands (items moved while paused keep their marks).
        if (commands.Any(c => c is GuildCommand) || (PickOpen && commands.Count > 0)) Guarded("publish", () => Publish(world));
    }

    public void Schedule(World world)
    {
        if (world.Tick - _lastScan >= 120) Guarded("clerks", () => ScanClerks(world));
        if (world.Tick % 60 == 0) Guarded("time limits", () => Expire(world));
        if (world.Tick - _lastDefeats >= 30) Guarded("defeats", () => CheckDefeats(world));
        if (world.Tick - _lastTrack >= 150) Guarded("tracking", () => Track(world));
        // Big missions' allies never turn on you (his report, 2026-11-30): every tick, a contract one of their squads started against one of
        // yours (a greeting's shakedown from the game data) is ended at once and they are sent back at the defenders.
        if (_s.Quests.Any(q => q.Kind == RaidQuest.KindId && q.Spawned)) Guarded("allies", () =>
        {
            using var timed = Perf.Time("raid allies (per tick)");
        {
            foreach (var q in _s.Quests.Where(q => q.Kind == RaidQuest.KindId && q.Spawned).ToList())
            {
                if (Access.CalmAllies(world, q.Tag) > 0) RaidQuest.Resend(world, this, q);
                RaidQuest.OrdersTick(world, this, q);
            }
        }
        });
        // (An open hand-in list is refreshed four times a second, so moved items keep their marks.)
        if (_dirty || world.Tick - _lastPublish >= (_handInView is null ? 60 : 8)) Guarded("publish", () => Publish(world));
    }

    /// <summary>Runs one engine part; a failure is logged (at most once a minute) and the rest of the tick goes on.</summary>
    void Guarded(string part, Action a)
    {
        try { using (Perf.Time(part)) a(); }
        catch (Exception e)
        {
            // Once a minute per part, with the whole error (audit H4: one shared throttle hid a second, different failure).
            long now = Environment.TickCount64;
            if (now - _lastFailLog.GetValueOrDefault(part, long.MinValue / 2) > 60000)
            {
                _lastFailLog[part] = now;
                RadiantQuestsMod.Log($"{part} failed this tick (skipped): {e}");
            }
        }
    }

    readonly Dictionary<string, long> _lastFailLog = new(StringComparer.Ordinal);

    /// <summary>The faction indices your running kill quests are after (a target and its variants: Dust Raiders for Dust Bandits).</summary>
    HashSet<int> TargetFactionSet()
    {
        var heads = _s.Quests.Where(q => q.Kind is Catalog.Cull or GroupQuest.KindId or LairQuest.KindId).Select(q => q.TargetId)
            .ToHashSet(StringComparer.Ordinal);
        var set = new HashSet<int>();
        if (heads.Count == 0) return set;
        for (int i = 0; i < _data.Factions.Count; i++)
            if (_data.FactionId(i) is { } id && (heads.Contains(id) || heads.Contains(Cat.Head(id)))) set.Add(i);
        return set;
    }

    /// <summary>The rank reward choices (made from the catalog once).</summary>
    List<RewardChoice>? _rewardChoices;

    public void Ready(World world, bool fromSave)
    {
        // (Each step on its own: a throw here would stop the guild for the whole session - audit H4.)
        Guarded("ready: migrate", MigrateProgression);
        Guarded("ready: occupations", () => HoldOccupations(world));
        if (fromSave) _restoreUntil = world.Tick + 1800;   // (the saved blows come back once their characters are in the world again)
        Guarded("ready: clerks", () => ScanClerks(world));
        Guarded("ready: publish", () => Publish(world));
        RadiantQuestsMod.Detail($"world ready ({(fromSave ? "save" : "new game")}): {_s.Quests.Count} quests, rep {_s.Lifetime}/{_s.Balance}, "
            + $"{_clerks.Count} clerks loaded");
    }

    #endregion

    #region Clerks

    /// <summary>
    /// The guild's contacts: the barman (the leader of the squad living in a bar) of every town owned by a guild faction, whoever runs the bar
    /// (Kenshi often has the Trade Ninjas run other factions' bars, as in The Hub). The work is for the TOWN'S OWNER, read live. Neither the
    /// barman's faction nor the owner may be hostile to you now.
    /// </summary>
    /// <summary>The guild hall's staff by their SQUAD_TEMPLATE (test\MakeData\GuildHall.cs), and the job shown after their name (his request,
    /// 2026-12-02: the clerk, cage master and quartermaster must be easy to tell apart).</summary>
    static readonly Dictionary<string, string> s_hallJobs = HallJobs();

    /// <summary>The first hall's crews, and every hall style's clerk, quartermaster and outpost clerk (Halls.HallRules.StyleRecord).</summary>
    static Dictionary<string, string> HallJobs()
    {
        var jobs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["3-RadiantQuests.mod"] = "Guild Clerk",
            [Halls.HallsPhase.OutpostClerkId] = "Guild Clerk",
            ["4-RadiantQuests.mod"] = "Guild Quartermaster",
            ["6-RadiantQuests.mod"] = "Guild Cage Master",
        };
        for (int s = 1; s <= 9; s++)
        {
            jobs[Halls.HallRules.StyleRecord(s, Halls.StyleRole.Clerk)] = "Guild Clerk";
            jobs[Halls.HallRules.StyleRecord(s, Halls.StyleRole.Store)] = "Guild Quartermaster";
            jobs[Halls.HallRules.StyleRecord(s, Halls.StyleRole.OutpostClerk)] = "Guild Clerk";
        }
        // (Outposts have a quartermaster too since the redesign, style 0's included.)
        for (int s = 0; s <= 9; s++) jobs[Halls.HallRules.StyleRecord(s, Halls.StyleRole.OutpostStore)] = "Guild Quartermaster";
        return jobs;
    }

    /// <summary>Puts each hall staff leader's job after their name, once (the name is kept in the save).</summary>
    void NameHallStaff(World world)
    {
        foreach (var squad in world.Squads.All)
        {
            if (squad.TemplateId is not { } template || !s_hallJobs.TryGetValue(template, out var job)) continue;
            string name = (world.Characters.NameOf(squad.Leader) ?? "").Trim();
            if (name.Length == 0 || name.EndsWith(")", StringComparison.Ordinal)) continue;
            Access.SetName(world, squad.Leader, $"{name} ({job})");
        }
    }

    void ScanClerks(World world)
    {
        _lastScan = world.Tick;
        NameHallStaff(world);
        var table = world.Characters;
        var found = new Dictionary<CharacterId, ClerkInfo>();
        // Clerks: the bartenders; in a town with no bar (hive villages, lagoons...) its traders; with neither, its headquarters' people.
        // Best kind per site wins (0 bar, 1 shop, 2 headquarters).
        var bestAt = new Dictionary<int, int>();
        var candidates = new List<(int Kind, ClerkInfo Info)>();
        foreach (var squad in world.Squads.All)
        {
            if (squad.Faction < 0) continue;
            int designation = DesignationOf(squad.TemplateId);
            int kind = squad.HomeBuilding?.IsBar == true || designation == DesignationBar ? 0
                : squad.HomeBuilding?.IsShop == true || designation == DesignationShop ? 1
                : designation == DesignationHq ? 2 : -1;
            if (kind < 0) continue;
            if (!table.TryResolveNext(squad.Leader, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { } cold) continue;
            if (cold.Faction != squad.Faction) continue;
            var pos = table.Next[slot].Position;
            int site = squad.Town >= 0 ? squad.Town : _data.TownAt(pos);
            if (site < 0 || site >= _data.Sites.Count) continue;
            // The town as it is NOW (a taken-over or rebuilt town is a new TOWN record with its new owner): a town or village, owned by a real
            // faction (not you) that isn't hostile to you now, and a barman whose faction isn't either (his rule, 2026-11-23: clerks follow the
            // world, not a list made at start - the Hub's outlaws or a mod's new owner get a clerk while they deal with you).
            var townData = _data.Sites[site].Town;
            // (A guild hall is an outpost of the guild's own faction: its secretary is a clerk too - dialogue framework, 2026-12-02.)
            bool hall = townData.Faction == Halls.HallsPhase.FactionId;
            if (!hall && townData.Type is not (Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)) continue;
            if (townData.Faction is not { } owner || _data.FactionIndex(owner) is var ownerIndex && ownerIndex < 0) continue;
            if (ownerIndex == _data.PlayerFaction) continue;
            if (Access.Hostile(squad.Faction, _data.PlayerFaction) || Access.Hostile(ownerIndex, _data.PlayerFaction)) continue;
            candidates.Add((kind, new ClerkInfo(squad.Leader, site, owner, Cat.FactionNames.GetValueOrDefault(owner, owner), townData.Name, pos)));
            bestAt[site] = Math.Min(bestAt.GetValueOrDefault(site, int.MaxValue), kind);
        }
        foreach (var (kind, info) in candidates)
            if (bestAt[info.Site] == kind) found[info.Id] = info;
        var all = new Dictionary<CharacterId, ClerkInfo>();
        foreach (var info in found.Values.Concat(ScanReps(world, found)))
            all[info.Id] = info with { Party = Access.YoursStanding(world, new Vector2(info.Position.X, info.Position.Z), PartyReach).Count };
        if (all.Count != _clerks.Count || all.Keys.Any(k => !_clerks.ContainsKey(k)) || all.Values.Any(c => _clerks[c.Id].Party != c.Party)) _dirty = true;
        _clerks = all;
        // Boards are put up as soon as a town's clerk is around in a new period, not when the window is first opened, and kept in the save:
        // reloading and opening the board at another moment can't change what is on it (no reload-rolling).
        // Not before the place around has loaded (right after you arrive the groups around aren't there yet, and the board would hold only
        // brought-in work): wait until groups stand near, at most a minute after the clerk was first seen (a truly empty place still gets one).
        foreach (var site in _siteSeen.Keys.Where(s => !found.Values.Any(c => c.Site == s)).ToList()) _siteSeen.Remove(site);
        long period = Period(world);
        foreach (var info in found.Values.GroupBy(c => c.Site).Select(g => g.OrderBy(c => c.Id.Slot).First()).OrderBy(c => c.Site))
        {
            if (!_siteSeen.ContainsKey(info.Site)) _siteSeen[info.Site] = world.Tick;
            if (_s.Boards.Any(b => b.Site == info.Site && b.Day == period)) continue;
            var at = new Vector2(info.Position.X, info.Position.Z);
            bool loaded = Access.Groups(world).Any(g => Vector2.Distance(g.At, at) <= _set.TargetRange);
            if (loaded || world.Tick - _siteSeen[info.Site] >= 1800) BoardFor(world, info);
        }
    }

    /// <summary>
    /// Each clerk town's faction representative (his design, 2026-11-30): the leader of a squad of the town's OWNER living in the town (a home
    /// building, so it does not wander off), headquarters people first, then other homes (barracks, houses), then its own shop or bar; never the
    /// clerk or an animal. Data-driven: whatever the town is now and whoever lives there. None: the clerk keeps giving the faction's work.
    /// </summary>
    IEnumerable<ClerkInfo> ScanReps(World world, Dictionary<CharacterId, ClerkInfo> clerks)
    {
        if (!_set.FactionQuests) yield break;
        var table = world.Characters;
        var bySite = clerks.Values.GroupBy(c => c.Site).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id.Slot).First());
        var best = new Dictionary<int, (int Kind, int Slot, ClerkInfo Info)>();
        foreach (var squad in world.Squads.All)
        {
            if (squad.Faction < 0 || squad.HomeBuilding is not { } home || clerks.ContainsKey(squad.Leader)) continue;
            if (!table.TryResolveNext(squad.Leader, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { } cold) continue;
            if (cold.Faction != squad.Faction || cold.Animal is not null) continue;
            var pos = table.Next[slot].Position;
            int site = squad.Town >= 0 ? squad.Town : _data.TownAt(pos);
            if (!bySite.TryGetValue(site, out var clerk) || _data.FactionIndex(clerk.Faction) != squad.Faction) continue;
            if (clerk.Faction == Halls.HallsPhase.FactionId) continue;   // a guild hall has no faction rep of its own (his report, 2026-12-02)
            int designation = DesignationOf(squad.TemplateId);
            int kind = designation == DesignationHq ? 0
                : home.IsBar || home.IsShop || designation is DesignationBar or DesignationShop ? 2 : 1;
            if (best.TryGetValue(site, out var b) && (b.Kind < kind || b.Kind == kind && b.Slot <= slot)) continue;
            string name = (table.NameOf(squad.Leader) ?? "").Trim();
            best[site] = (kind, slot, clerk with { Id = squad.Leader, Position = pos, Rep = true, Name = name.Length > 0 ? name : "their officer" });
        }
        foreach (var site in best.Keys.Order()) yield return best[site].Info;
        // A town with no suitable rep (his rule, 2026-12-07): its barman (or trader, or headquarters' man, as the clerk scan found them) gives
        // the faction's work instead. Faction work only: General work stays at the guild's halls and outposts.
        foreach (var (site, keeper) in bySite.OrderBy(kv => kv.Key))
        {
            if (best.ContainsKey(site) || keeper.Faction == Halls.HallsPhase.FactionId) continue;
            string name = (table.NameOf(keeper.Id) ?? "").Trim();
            yield return keeper with { Rep = true, Keeper = true, Name = name.Length > 0 ? name : "the barman" };
        }
    }

    /// <summary>How far round a guild hall it knows of faction representatives, and how many (his rule, 2026-12-02: only the ones that make
    /// sense for that hall, not every rep on the map).</summary>
    const float RepReach = 45000;   // (no count limit: his rule, 2026-12-02, a hall may have many factions near)

    /// <summary>
    /// The faction representatives a guild hall at <paramref name="hallSite"/> knows of: the nearest town or village of each faction that has
    /// one (a real faction, not yours, not the guild's, not hostile to you now), within RepReach, nearest first.
    /// </summary>
    List<RepTown> RepTownsFor(World world, int hallSite)
    {
        if (hallSite < 0 || hallSite >= _data.Sites.Count) return [];
        var hall = new Vector2(_data.Sites[hallSite].Position.X, _data.Sites[hallSite].Position.Z);
        var picked = new List<RepTown>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var towns = Enumerable.Range(0, _data.Sites.Count)
            .Select(i => (Site: i, At: new Vector2(_data.Sites[i].Position.X, _data.Sites[i].Position.Z)))
            .Where(t => Vector2.Distance(t.At, hall) <= RepReach)
            .OrderBy(t => Vector2.Distance(t.At, hall)).ThenBy(t => t.Site);
        foreach (var (site, at) in towns)
        {
            var town = _data.Sites[site].Town;
            if (town.Type is not (Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)) continue;
            if (town.Faction is not { } owner || owner == Halls.HallsPhase.FactionId || seen.Contains(owner)) continue;
            int index = _data.FactionIndex(owner);
            if (index < 0 || index == _data.PlayerFaction || Access.Hostile(index, _data.PlayerFaction)) continue;
            seen.Add(owner);
            picked.Add(new RepTown(site, Cat.FactionNames.GetValueOrDefault(owner, owner).Trim(), town.Name.Trim(), at));
        }
        return picked;
    }

    /// <summary>How near the clerk your characters must stand to make up a squad contract's party.</summary>
    public const float PartyReach = 700;

    /// <summary>The most characters a squad contract takes (his rule, 2026-11-30: up to 10, for really hard work).</summary>
    public const int MostParty = 10;

    /// <summary>The town's representative now, or null (then its clerk gives the faction's work).</summary>
    /// <summary>A town's barman (or its trader or headquarters' man, as the clerk scan finds them): a courier's fallback recipient.</summary>
    /// <summary>A town's barman (or trader / headquarters' man), as the clerk scan found them: no guild hall's people.</summary>
    static bool IsTownKeeper(ClerkInfo c) => (!c.Rep || c.Keeper) && c.Faction != Halls.HallsPhase.FactionId;

    public ClerkInfo? TownKeeper(int site) =>
        _clerks.Values.Where(c => (!c.Rep || c.Keeper) && c.Site == site && c.Faction != Halls.HallsPhase.FactionId).OrderBy(c => c.Id.Slot).FirstOrDefault();

    ClerkInfo? RepAt(int site) => _clerks.Values.Where(c => c.Rep && c.Site == site).OrderBy(c => c.Id.Slot).FirstOrDefault();

    /// <summary>
    /// Why <paramref name="contact"/> can't deal with this kind of work, or null: faction work goes to the town's representative (the clerk
    /// when there is none: the failsafe), General work to the clerk.
    /// </summary>
    string? WrongContact(ClerkInfo contact, bool factionWork)
    {
        if (!factionWork)
            return contact.Rep ? $"{contact.Name} only deals with {contact.FactionName} work. The guild clerk handles the rest." : null;
        if (RepAt(contact.Site) is { } rep && !contact.Rep)
            return $"{contact.FactionName} work goes through {rep.Name}, their representative here.";
        return null;
    }

    /// <summary>The game's BuildingDesignation values: shop 1, bar 3, headquarters 8.</summary>
    const int DesignationShop = 1, DesignationBar = 3, DesignationHq = 8;

    /// <summary>A squad template's building designation (cached; 0 when the data can't say).</summary>
    int DesignationOf(string id)
    {
        if (_designations.TryGetValue(id, out int d)) return d;
        d = 0;
        if (_data.Db.Find(id) is { Type: FcsRecordType.SquadTemplate } rec)
        {
            try { d = SquadTemplate.From(rec).BuildingDesignation; }
            catch { }
        }
        return _designations[id] = d;
    }

    /// <summary>The clerk, when one of your characters stands near it; else null with the reason told.</summary>
    ClerkInfo? ClerkInReach(World world, CharacterId clerk, bool repOk = false)
    {
        if (!_clerks.TryGetValue(clerk, out var info))
        {
            RadiantQuestsMod.Toast("The guild clerk is gone.");
            return null;
        }
        if (info.Rep && !repOk)
        {
            RadiantQuestsMod.Toast($"{info.Name} only deals with {info.FactionName} work. The guild clerk handles the rest.");
            return null;
        }
        // (At a guild hall the whole compound counts: the quartermaster's store stands apart from the clerk's bar.)
        if (Access.YoursNear(world, clerk, ReachOf(info))) return info;
        RadiantQuestsMod.Toast(info.Rep ? $"Walk one of your characters up to {info.Name} first." : "Walk one of your characters up to the clerk first.");
        return null;
    }

    #endregion

    #region Quests

    void Accept(World world, AcceptOffer a, bool test = false)
    {
        if (ClerkInReach(world, a.Clerk, repOk: true) is not { } clerk) return;
        if (WrongContact(clerk, a.Faction) is { } wrong) { RadiantQuestsMod.Toast(wrong); return; }
        if (a.Faction && clerk.Rep && Access.Relation(_data.FactionIndex(clerk.Faction), _data.PlayerFaction) < _set.RepMinRelation)
        {
            RadiantQuestsMod.Toast($"{clerk.Name} won't give you {clerk.FactionName} work while your relations with them are this poor.");
            return;
        }
        var board = BoardFor(world, BoardClerk(clerk));
        var offers = a.Faction ? board.FactionOffers : board.Offers;
        if (board.Site != a.Site || a.Slot < 0 || a.Slot >= offers.Count) return;
        var offer = offers[a.Slot];
        int rank = a.Faction ? RankWith(clerk.Faction) : Rank;
        if (offer.Taken) return;
        // The same job taken at another board (his rule, 2026-12-08): one at a time.
        if (TakenAs(offer) is { } other)
        {
            RadiantQuestsMod.Toast($"You took this from {GiverName(other)}: abandon it there to take it here.");
            return;
        }
        // A faction gives you its own work only once the guild vouches for you (his rule, 2026-11-24).
        if (a.Faction && offer.Rank < _set.FactionFromRank) return;   // from a board made before the rule: never taken
        if (a.Faction && Rank < _set.FactionFromRank)
        {
            RadiantQuestsMod.Toast($"Prove yourself to the guild first: {clerk.FactionName} gives its own work from guild rank {Ranks.Name(_set.FactionFromRank)}.");
            return;
        }
        // Not yet a member (his rule): the entry trial first.
        if (RadiantQuestsMod.Settings.Trials && !_s.Member && offer.Trial != 1 && !test)
        {
            RadiantQuestsMod.Toast("Join the guild first: take the entry trial (the Trial button at the clerk).");
            return;
        }
        if (offer.Rank > rank && offer.Trial == 0)
        {
            RadiantQuestsMod.Toast(a.Faction
                ? $"You need rank {Ranks.Name(offer.Rank)} with {clerk.FactionName} for that quest."
                : $"You need guild rank {Ranks.Name(offer.Rank)} for that quest.");
            return;
        }
        if (QuestTypes.Of(offer.Kind) is not { } type) return;

        var (payCats, payRep) = PayOf(offer, rank);
        var q = new Quest
        {
            Id = _s.NextId,
            Kind = offer.Kind,
            TargetId = offer.TargetId,
            TargetName = offer.TargetName,
            Rank = offer.Rank,
            Need = offer.Need,
            Cats = payCats,
            Rep = payRep,
            GiverFaction = clerk.Faction,
            JobKey = KeyOf(offer),
            Site = clerk.Site,
            General = !a.Faction,
            Deadline = offer.Hours < 0 ? double.MaxValue : world.GameHours + (offer.Hours > 0 ? offer.Hours : _set.KillHours),
            AnchorX = clerk.Position.X,
            AnchorZ = clerk.Position.Z,
            Group = offer.Group,
            GroupSize = offer.GroupSize,
            StartsWar = offer.StartsWar,
            Relation = offer.Relation,
            Stray = offer.Stray,
            Dangerous = offer.Dangerous,
            AcceptedTick = world.Tick,
            Score = offer.Score,
            Age = offer.Age,
            Strays = offer.Strays,
            DestSite = offer.DestSite,
            Recipient = offer.Recipient,
            RecipientTemplate = offer.RecipientTemplate,
            Carrier = offer.Carrier,
            MinWorth = offer.MinWorth,
            Trial = offer.Trial,
            Far = offer.Far,
        };
        // Squad contracts (his design, 2026-11-30): "Alone" only with exactly one of yours at the clerk; "Squad" takes the characters you
        // chose (selected, standing by the clerk, 2 to 10) and makes the job bigger (more enemies, bigger ambushes): +15% per extra character
        // (Difficulty.SquadGrowth, his rule 2026-12-08: easier but less per head), cats and rep with it. Your others who fight for it anyway cut the pay.
        var here = new Vector2(clerk.Position.X, clerk.Position.Z);
        // (Trials are taken as ever, however many of yours stand by: the bug check of 2026-11-30 found a squad at the clerk could not take one.)
        if (type.Squads && offer.Trial == 0)
        {
            var near = Access.YoursStanding(world, here, PartyReach);
            var party = a.Squad ? [.. near.Where(c => a.Chosen?.Contains(c) == true).Take(MostParty)] : near;
            if (!a.Squad && party.Count != 1)
            {
                RadiantQuestsMod.Toast(party.Count == 0 ? "Stand by the clerk to take it." : $"{party.Count} of yours are here: take it with your squad, or send the others away.");
                return;
            }
            if (a.Squad && party.Count < 2)
            {
                RadiantQuestsMod.Toast($"Select 2 to {MostParty} of your characters standing by the clerk to take it as a squad.");
                return;
            }
            q.Party = [.. party.Select(c => Access.LastingOf(world, c)).Where(x => x != 0)];
            if (a.Squad && q.Party.Count >= 2) _s.LastParty = [.. q.Party];   // (remembered: "The usual crew." next time)
            if (a.Squad)
            {
                double more = type.ScaleForSquad(q, offer, party.Count);
                if (more > 1.001)
                {
                    q.Cats = (long)Math.Round(q.Cats * more / 10) * 10;
                    q.Rep = (int)Math.Round(q.Rep * more);   // (rep follows the enemies too, his rule 2026-12-08; was +25% a head)
                }
                RadiantQuestsMod.Log($"quest #{q.Id}: taken by a squad of {party.Count}: fight and pay x{more:0.00} ({q.Cats}c {q.Rep}r, score {q.Score:0})");
            }
        }
        // Taken or not, the offer is used up: a cleared board stays cleared until it refreshes.
        offer.Taken = true;
        _dirty = true;
        // The id is used up before the type sets the quest up (audit M1): a refused set-up may already have tagged or spawned a group under
        // this id, and the next quest must never inherit it. A refusal gives back what it holds (the type's own End: tags, spawns, items).
        _s.NextId++;
        if (!type.Accept(world, this, q, offer, here))
        {
            try { type.End(world, this, q); }
            catch (Exception e) { RadiantQuestsMod.LogException($"quest #{q.Id}: releasing a refused accept", e); }
            RadiantQuestsMod.Log($"quest #{q.Id}: not taken ({q.Kind}); anything set up for it released");
            return;
        }
        q.FullNeed = q.Need;
        if (HasRumours(q) && !IsFight(q))
        {
            q.RumourLevel = FreeRumourLevel(q);
            Heard(q, RumourOf(world, q, q.RumourLevel), Day(world));
            RevealNamed(world);
            RadiantQuestsMod.Detail($"quest #{q.Id} rumour: {q.Rumour}");
        }
        _s.Quests.Add(q);
        _lastTrack = long.MinValue / 2;   // its markers at once, not at the next 5 s look
        RadiantQuestsMod.Toast($"Quest taken{(q.General ? "" : $" for {clerk.FactionName}")}: {q.Describe()} ({Ranks.Name(q.Rank)}). "
            + (q.Deadline >= double.MaxValue / 2 ? "No time limit." : $"{(q.Deadline - world.GameHours) / 24.0:0.#} days."));
    }

    void HandInQuest(World world, HandIn h)
    {
        var q = _s.Quests.FirstOrDefault(x => x.Id == h.QuestId);
        if (q is null) return;
        if (!q.Done)
        {
            RadiantQuestsMod.Toast($"Not done yet: {q.Have}/{q.Need}.");
            return;
        }
        if (ClerkInReach(world, h.Clerk, repOk: true) is not { } clerk) return;
        if (WrongContact(clerk, !q.General) is { } wrong) { RadiantQuestsMod.Toast(wrong); return; }
        // General work at any guild clerk (his rule, 2026-12-02: any hall or outpost); faction work where it was taken (his rule,
        // 2026-11-24); a courier's parcel at its destination (its type checks).
        // (Unless that town is no longer the faction's: then any of its representatives takes it - audit M11.)
        if (!q.General && q.Kind != ItemQuestKinds.Courier && clerk.Site != q.Site && OwnerOf(q.Site) == _data.FactionIndex(q.GiverFaction))
        {
            RadiantQuestsMod.Toast($"Hand this one in at {TownName(q.Site)}, where you took it.");
            return;
        }
        if (!q.General && clerk.Faction != q.GiverFaction)
        {
            RadiantQuestsMod.Toast("Hand this one in to the faction that gave it.");
            return;
        }
        // The quest type's part of the hand-in (items, a parcel, the right town): it may refuse, and then nothing is paid.
        if (QuestTypes.Of(q.Kind) is { } handType && !handType.HandIn(world, this, q, clerk)) return;
        Finish(world, q, clerk.FactionName);
    }

    /// <summary>A quest handed in (its own part done): ended and paid (cats, rep, faction points and relations by the share you did).</summary>
    void Finish(World world, Quest q, string factionName)
    {
        End(world, q);
        // Targets someone else beat are not paid for (bugs and stuck ones are): cats, rep, points and relations by the share you did.
        double share = q.PayShare;
        long cats = q.CatsNow;
        int rep = q.RepNow;
        string cut = share < 1 ? $" ({q.LostToOthers.Count(l => !q.Defeated.Contains(l))} were beaten by others: {share:P0} of the pay)" : "";
        if (q.PartyShare < 1) cut += $" ({q.Party.Union(q.Fighters).Count()} of yours fought for a party of {q.Party.Count}: {q.PartyShare:P0} of the pay)";
        Access.Pay(world, cats);
        if (q.General)
            RadiantQuestsMod.Toast($"Quest done: {q.Describe()}. +{cats} cats, +{rep} guild rep.{cut}");
        else
        {
            // Faction work: full points with the faction (and relations), only a share of guild rep (his rule, 2026-11-24).
            int relation = (int)Math.Floor((q.Relation >= 0 ? q.Relation : Ranks.Relation(q.Rank, 0)) * share);
            int guildRep = (int)Math.Round(rep * Math.Clamp(_set.FactionGuildRep, 0, 1));
            RadiantQuestsMod.Toast($"Quest done for {factionName}: {q.Describe()}. +{cats} cats, +{rep} {factionName} points, "
                + $"+{guildRep} guild rep" + (relation > 0 ? $", relations +{relation}." : ".") + cut);
            GainPoints(q.GiverFaction, rep);
            if (q.Trial == 0) _s.Served[q.GiverFaction] = _s.Served.GetValueOrDefault(q.GiverFaction) + 1;
            Access.ChangeRelation(world, _data.FactionIndex(q.GiverFaction), relation, "Guild quest");
            rep = guildRep;
        }
        GainRep(rep);
        if (q.Trial > 0) TrialDone(q);
    }

    /// <summary>Nothing of a fight can be found now (no target marked, none defeated): not your fault, so giving it up is free.
    /// (Fights only: an item quest shows no marker by design, a supply quest's goods can always be bought.)</summary>
    bool NothingFound(Quest q) => q.Kind is Catalog.Hunt or Catalog.Cull or GroupQuest.KindId or LairQuest.KindId
        && !q.Done && q.Have == 0 && _markers.TryGetValue(q.Id, out var at) && at.Count == 0;

    /// <summary>What abandoning a plain quest costs in guild rep (and faction points for faction work); 0 when nothing of it can be found.</summary>
    int AbandonCostOf(Quest q) => NothingFound(q) ? 0 : (int)Math.Round(q.Rep * _set.AbandonCost * Math.Max(1, q.PenaltyMult));

    /// <summary>What the Abandon button's second click will do, said on its first (audit M25: one click used to do it, unseen).</summary>
    string AbandonNote(Quest q)
    {
        if (q.Trial > 0) return "Give up? Free";
        if (q.Delivered > 0) return "Sure? Yours paid";
        if (q.Kind == RaidQuest.KindId && !q.Launched) return "Put off? Free";
        if (q.Kind == RaidQuest.KindId && !q.Done) return "Sure? Mission fails";
        int cost = AbandonCostOf(q);
        if (q.Done) return $"Done! Lose -{cost}?";
        return cost > 0 ? $"Sure? -{cost} rep" : "Sure? Free";
    }

    void AbandonQuest(World world, int id)
    {
        var q = _s.Quests.FirstOrDefault(x => x.Id == id);
        if (q is null) return;
        if (TrialEnded(world, q, "given up")) return;
        if (SettleDelivered(world, q, "given up")) return;
        // A big mission (his rule): before you reach the rally point it is only put off (free; an earned one stays earned). After, giving
        // it up is failing it.
        if (q.Kind == RaidQuest.KindId && !q.Launched)
        {
            End(world, q);
            if (!q.RandomMission) MissionTaken(q.GiverFaction, -1);
            RadiantQuestsMod.Toast($"Put off: {q.Describe()}. Take it again from {FactionName(q.GiverFaction)}'s representative when you are ready.");
            return;
        }
        // Given up after the launch and not won: failed, with the big mission's own penalty only (review 2026-12-01: it was taken twice).
        // A won one (the place has fallen, not handed in) is given up like any finished quest.
        if (q.Kind == RaidQuest.KindId && !q.Done)
        {
            End(world, q);
            RaidFailed(world, q);
            return;
        }
        bool nothing = NothingFound(q);
        End(world, q);
        int cost = AbandonCostOf(q);
        RadiantQuestsMod.Toast($"Quest abandoned: {q.Describe()}." + (cost > 0 ? $" -{cost} guild rep" + (q.General ? "." : " and faction points.")
            : nothing ? " None could be found: no penalty." : ""));
        LoseRep(cost);
        if (!q.General) LosePoints(q.GiverFaction, cost);
    }

    #region Big missions (his design, 2026-11-30)

    /// <summary>The first big mission comes at this many contracts done with a faction (and faction rank B), then one more every N.</summary>
    const int FirstMissionAt = 10, MissionEvery = 8, MissionRank = 3;

    /// <summary>Whether a faction gives big missions now (none for 10 days after a failed one).</summary>
    public bool MissionAllowed(string faction) => _hoursNow >= _s.MissionLock.GetValueOrDefault(faction, 0);

    /// <summary>The game hour as of the last occupation look (every few seconds) or load: what the mission lock is compared with.</summary>
    double _hoursNow;

    /// <summary>Whether you have an earned big mission with <paramref name="faction"/> not yet taken.</summary>
    public bool MissionOpen(string faction)
    {
        if (!MissionAllowed(faction) || RankWith(faction) < MissionRank) return false;
        int served = _s.Served.GetValueOrDefault(faction);
        int earned = served < FirstMissionAt ? 0 : 1 + (served - FirstMissionAt) / MissionEvery;
        return earned > _s.MissionsTaken.GetValueOrDefault(faction);
    }

    /// <summary>An earned big mission taken (+1) or put off (-1).</summary>
    public void MissionTaken(string faction, int delta)
    {
        if (delta == 0) return;
        _s.MissionsTaken[faction] = Math.Max(0, _s.MissionsTaken.GetValueOrDefault(faction) + delta);
        _dirty = true;
    }

    /// <summary>
    /// The allied soldiers of a launched big mission (his rule: about half the defenders' strength, so they lose without you): the giver's
    /// own squads (its roaming kinds; else the people of the giver's town), spawned at <paramref name="at"/>, tagged with the quest. How many came.
    /// </summary>
    /// <summary>One kind of soldier a big mission may bring: its squad template, faction, strength each, and layer (0 own, 1 ally, 2 hired).</summary>
    public sealed record AllyKind(string Template, int Faction, double Unit, int Tier);

    /// <summary>
    /// The soldiers a big mission for <paramref name="giverId"/> against <paramref name="enemy"/> may bring, in layers (his design, 2026-11-30):
    /// its own, then its allies', then hired mercenaries. A helper faction must ALREADY be at war with the place's owner (his rule: never force a
    /// faction into a war) and be friendly to the giver and to you; only squads the game would make now.
    /// </summary>
    public List<AllyKind> AllyKinds(string giverId, int site, int enemy)
    {
        var list = new List<AllyKind>();
        int giver = _data.FactionIndex(giverId);
        if (giver < 0) return list;
        foreach (var id in AllyTemplates(giverId, site)) list.Add(new AllyKind(id, giver, Catalog.TemplateUnit(_data.Db, id), 0));
        bool respectable = Respectable(giverId);
        if (enemy >= 0)
            for (int f = 0; f < _data.Factions.Count; f++)
            {
                if (f == giver || f == enemy || f == _data.PlayerFaction) continue;
                if (!Access.Hostile(f, enemy) || Access.Hostile(f, giver) || Access.Hostile(f, _data.PlayerFaction)) continue;
                // No bandits or outlaws for a respectable faction (his rule, 2026-11-30: "57 hired Bandit Variety soldiers" didn't fit the
                // Levi Ronin); bandit and outlaw givers may still hire their kind.
                if (respectable && !Respectable(FactionId(f))) continue;
                // Friends before strangers (his rule, 2026-11-30): the giver's allies, then factions on good terms with it (relations 25+),
                // then neutral ones.
                int tier = Access.Ally(giver, f) ? 1 : Access.Relation(giver, f) >= FriendRelation ? 2 : 3;
                foreach (var id in AllyTemplates(FactionId(f), -1)) list.Add(new AllyKind(id, f, Catalog.TemplateUnit(_data.Db, id), tier));
            }
        return [.. list.Where(k => k.Unit > 0).OrderBy(k => k.Tier).ThenByDescending(k => k.Unit).ThenBy(k => k.Template, StringComparer.Ordinal)];
    }

    /// <summary>
    /// A respectable faction (his definition, 2026-11-30): not marked a bandit in the game data (FUNDAMENTAL type Bandit, or the overrides'
    /// outlaw list) and not one of the catalog's outlaw factions (hostile to most, the General kill targets). Data-driven: mods' factions
    /// are sorted by the same data.
    /// </summary>
    public static bool Respectable(string faction) =>
        faction.Length > 0 && !Cat.Bandits.Contains(faction) && !Cat.Bandits.Contains(Cat.Head(faction))
        && !Cat.IsOutlaw(faction) && !Cat.IsOutlaw(Cat.Head(faction));

    /// <summary>
    /// How many of each kind go (his rules): enough for two thirds of the defenders' fighting strength (count weighted by strength squared, the
    /// fights' own scale), at most MostAllies in all; the giver's own come first (up to half the cap while others can help), then allies, then
    /// hired. Says whether that is enough (else the mission is "Outmatched").
    /// </summary>
    public static (List<(AllyKind Kind, int Count)> Plan, bool Enough) PlanAllies(List<AllyKind> kinds, double defUnit, int count, int cap = MostAllies)
    {
        var plan = new List<(AllyKind, int)>();
        double goal = Math.Max(1, count);
        // Never too strong (his Levi Ronin test: one of theirs could take the whole village): only kinds of which a small squad still fits
        // within the strength budget; weaker soldiers from any layer fill in. None fits anywhere (the last option, his rule): a couple of
        // the weakest kind's soldiers.
        double Weight(AllyKind k) => Math.Pow(k.Unit / Math.Max(0.01, defUnit), 2);
        var fitting = kinds.Where(k => Weight(k) * SmallestForce <= goal * 1.0001).ToList();
        if (fitting.Count == 0 && kinds.Count > 0)
        {
            // Nothing fits (his rule): a couple of the faction's OWN best soldiers; only a faction with none sends its weakest helpers.
            var own = kinds.Where(k => k.Tier == 0).OrderByDescending(k => k.Unit).FirstOrDefault();
            var pick = own ?? kinds.OrderBy(k => k.Unit).ThenBy(k => k.Tier).First();
            return ([(pick, 2)], true);
        }
        // At least one of the giver's own (his rule, 2026-11-30): one soldier of its WEAKEST own kind always goes, counted at full strength,
        // and the rest is filled as below (he may be stronger than the budget allows a squad of; he still comes alone).
        var liaison = kinds.Where(k => k.Tier == 0).OrderBy(k => k.Unit).ThenBy(k => k.Template, StringComparer.Ordinal).FirstOrDefault();
        double liaisonWeight = liaison is null ? 0 : Weight(liaison);
        kinds = fitting;
        bool others = kinds.Any(k => k.Tier > 0);
        // Like for like first (his rule, 2026-11-30): in each layer the kind whose soldiers are nearest the defenders' strength, so the numbers
        // come out near two thirds of theirs; two thirds of the STRENGTH stays the limit, so strong allies never make it easy; never fewer
        // than a small squad. When that needs more bodies than the cap allows (weak soldiers against a city), the plan is made again with each
        // layer's STRONGEST fitting kind, so stronger mercenaries fill in and the force stays under the cap (his rule: 200 at SS).
        (List<(AllyKind, int)> Plan, double Have) Fill(Func<IEnumerable<AllyKind>, AllyKind?> choose)
        {
            var made = new List<(AllyKind, int)>();
            double got = 0;
            int count2 = 0;
            if (liaison is not null) { made.Add((liaison, 1)); got = liaisonWeight; count2 = 1; }
            foreach (var tier in new[] { 0, 1, 2, 3 })
            {
                if (got >= goal) break;
                if (choose(kinds.Where(k => k.Tier == tier)) is not { } best) continue;
                int limit = tier == 0 && others ? cap / 2 : cap;
                double share = goal;   // (his rule: own soldiers who meet the need go alone; "at most half" was tried and rejected)
                double each = Math.Pow(best.Unit / Math.Max(0.01, defUnit), 2);
                int n = 0;
                while ((got < share || count2 < SmallestForce) && count2 < limit) { got += each; count2++; n++; }
                if (n > 0)
                {
                    int same = made.FindIndex(m => m.Item1 == best);
                    if (same >= 0) made[same] = (best, made[same].Item2 + n); else made.Add((best, n));
                }
                if (got >= goal) break;
            }
            return (made, got);
        }
        var like = Fill(ks => ks.OrderBy(k => Math.Abs(Math.Log(Math.Max(0.01, k.Unit) / Math.Max(0.01, defUnit)))).ThenByDescending(k => k.Unit).FirstOrDefault());
        if (like.Have >= goal) return (like.Plan, true);
        var strong = Fill(ks => ks.OrderByDescending(k => k.Unit).ThenBy(k => k.Template, StringComparer.Ordinal).FirstOrDefault());
        var chosen = strong.Have > like.Have ? strong : like;
        return (chosen.Plan, chosen.Have >= goal);
    }

    /// <summary>
    /// The allied soldiers of a launched big mission, at <paramref name="at"/> (the rally point), tagged with the quest: the plan's kinds, each
    /// in as many squads as its number needs; a kind the game refuses to make is remembered and the next of its layer is used. How many came.
    /// </summary>
    public int SpawnAllies(World world, Quest q, Vector2 at, int count, double unit, float fromYou = 350, int most = int.MaxValue)
    {
        var kinds = AllyKinds(q.GiverFaction, q.Site, _data.FactionIndex(q.Enemy));
        if (kinds.Count == 0) { RadiantQuestsMod.Log($"quest #{q.Id}: no soldiers to send for {q.GiverFaction}"); return 0; }
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)q.Id * 0x9E3779B97F4A7C15UL + 0x616C6C79UL));
        int made = 0, fails = 0;
        var refused = new HashSet<string>(StringComparer.Ordinal);
        int cap = AllyCap(RankWith(q.GiverFaction));
        var (plan, enough) = PlanAllies(kinds, unit, count, cap);
        // (Reinforcements: only what is missing, the plan scaled down to it.)
        if (most < plan.Sum(p => p.Count))
        {
            int left = Math.Max(0, most);
            plan = [.. plan.Select(p => { int n = Math.Min(p.Count, left); left -= n; return (p.Kind, n); }).Where(p => p.n > 0)];
        }
        RadiantQuestsMod.Detail($"quest #{q.Id}: allies planned {string.Join(", ", plan.Select(p => $"{p.Count} x {p.Kind.Template} ({FactionId(p.Kind.Faction)}, {p.Kind.Unit:0.#})"))} against {count} of {unit:0.#}{(enough ? "" : " - outmatched")}");
        foreach (var (kind, n) in plan)
        {
            int got = 0;
            var current = kind;
            for (int squad = 0; squad < 400 && got < n && fails < 8; squad++)
            {
                int want = Math.Min(n - got, Math.Max(1, Cat.TemplateMaxSize.GetValueOrDefault(current.Template, n - got)));
                if (AlliesSpot(world, at, dice, fromYou) is not { } spot) { fails++; RadiantQuestsMod.Detail($"quest #{q.Id}: no ground for allies near {at.X:0},{at.Y:0}"); continue; }
                var (size, key) = Access.Spawn(world, current.Faction, current.Template, Math.Max(0, q.Site), spot, q.Tag, want);
                RadiantQuestsMod.Detail($"quest #{q.Id}: {size} of {FactionId(current.Faction)} ({current.Template}, strength {current.Unit:0.#} vs {unit:0.#}, wanted {want})");
                if (size <= 0)
                {
                    fails++;
                    refused.Add(current.Template);
                    if (!_s.RefusedAllies.Contains(current.Template)) { _s.RefusedAllies.Add(current.Template); _dirty = true; }
                    // The next kind of the same layer (the game makes none of this one's people now).
                    if (kinds.Where(k => k.Tier == kind.Tier && !refused.Contains(k.Template)).OrderByDescending(k => k.Unit).FirstOrDefault() is not { } next) break;
                    current = next;
                    continue;
                }
                got += size;
                q.Spawns++;
                _s.SpawnChecks[key] = new SpawnCheck { Template = current.Template, Quest = q.Id, Hours = world.GameHours };
            }
            made += got;
        }
        // Short (a kind refused, no ground, a smaller squad than planned): filled from any layer's other kinds (his Levi Ronin test: the one
        // planned kind failed and nobody came).
        int target = Math.Min(cap, plan.Sum(p => p.Count));
        foreach (var kind in kinds.Where(k => !refused.Contains(k.Template)).OrderBy(k => k.Tier).ThenByDescending(k => k.Unit))
        {
            for (int squad = 0; squad < 400 && made < target && fails < 16; squad++)
            {
                int want = Math.Min(target - made, Math.Max(1, Cat.TemplateMaxSize.GetValueOrDefault(kind.Template, target - made)));
                if (AlliesSpot(world, at, dice, fromYou) is not { } spot) { fails++; continue; }
                var (size, key) = Access.Spawn(world, kind.Faction, kind.Template, Math.Max(0, q.Site), spot, q.Tag, want);
                if (size <= 0)
                {
                    fails++;
                    if (!_s.RefusedAllies.Contains(kind.Template)) { _s.RefusedAllies.Add(kind.Template); _dirty = true; }
                    break;
                }
                made += size;
                q.Spawns++;
                _s.SpawnChecks[key] = new SpawnCheck { Template = kind.Template, Quest = q.Id, Hours = world.GameHours };
                RadiantQuestsMod.Detail($"quest #{q.Id}: {size} more of {FactionId(kind.Faction)} ({kind.Template}) to make up the number");
            }
            if (made >= target) break;
        }
        q.AlliesCame += made;
        if (made > 0) _dirty = true;
        return made;
    }

    /// <summary>
    /// The squads a faction may send as allies: its own roaming kinds (else the people of its town <paramref name="site"/>), people not traders
    /// or uniques, not struck out for spawning broken, not refused by the game before; its roaming military when it has any.
    /// </summary>
    public List<string> AllyTemplates(string faction, int site)
    {
        int giver = _data.FactionIndex(faction);
        var templates = new List<string>();
        if (giver < 0) return templates;
        if (Cat.FindTarget(Catalog.Cull, Cat.Head(faction)) is { } own)
            templates.AddRange(Survey.AnyTemplates(Cat, own).Where(id => Access.SpawnFaction(id) == giver));
        if (templates.Count == 0 && site >= 0 && site < _data.Sites.Count)
            foreach (var link in _data.Sites[site].Town.Residents)
                if (Access.SpawnFaction(link.Id) == giver && _data.Db.Find(link.Id) is { Type: Meitou.Data.Fcs.FcsRecordType.SquadTemplate } rec)
                {
                    try { if (SquadTemplate.From(rec) is { IsTrader: false, IsUnique: false }) templates.Add(link.Id); } catch { }
                }
        // (The same failsafes as every brought-in group: squads struck out for spawning broken are set aside.)
        templates = [.. templates.Distinct().Order(StringComparer.Ordinal).Where(id => Access.TemplateKind(id).Usable)
            .Where(id => _s.SpawnStrikes.GetValueOrDefault(id) < StrikesOut || Cat.AllowSpawnIds.Contains(id))
            .Where(id => !_s.RefusedAllies.Contains(id))
            .Where(Access.Spawnable)];
        // Soldiers, not workmen (his test: a mod's "More Workmen" squad was sent): the data's roaming military squads when it has any.
        var military = templates.Where(id => Access.TemplateKind(id).Military).ToList();
        return military.Count > 0 ? military : templates;
    }

    /// <summary>The strongest soldier a faction can send (its best ally squad's strength per person), 0 when it has none.</summary>
    public double BestAlly(string faction, int site) =>
        AllyTemplates(faction, site).Select(id => Catalog.TemplateUnit(_data.Db, id)).DefaultIfEmpty(0).Max();

    /// <summary>
    /// Where a squad of allies comes in near <paramref name="at"/> (the rally point): RingSpot's checks (good ground, not in a settlement, not on
    /// another brought-in group), on rings of 150 to 900 around it; null when there is none.
    /// </summary>
    Vector2? AlliesSpot(World world, Vector2 at, Dice dice, float fromYou)
    {
        var others = Access.Groups(world).Where(g => g.ModSpawned && g.Tag.StartsWith("radiantquests:", StringComparison.Ordinal)).Select(g => g.At).ToList();
        double start = dice.Double() * Math.PI * 2;
        for (float r = 0; r <= 1800; r += 150)
            for (int i = 0; i < (r == 0 ? 1 : 12); i++)
            {
                double a = start + i * Math.PI / 6;
                var p = at + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                // (Not on top of your people: a squad meeting yours face to face may start its greeting from the game data.)
                if (NearSettlement(p) || others.Any(o => Vector2.Distance(o, p) < 200) || Access.YoursNearPoint(world, p, fromYou)) continue;
                if (Access.SpotProblem(world, p, at) is null) return p;
            }
        return null;
    }

    /// <summary>The defenders seen standing at a place by an earlier big mission (0: never counted).</summary>
    public int SeenDefenders(int site) => _s.SeenDefenders.GetValueOrDefault(site);

    /// <summary>A big mission counted the armed defenders standing at a place: remembered (the larger of the counts).</summary>
    public void SawDefenders(int site, int count)
    {
        if (count <= _s.SeenDefenders.GetValueOrDefault(site)) return;
        _s.SeenDefenders[site] = count;
        _dirty = true;
    }

    /// <summary>Relations from which a helper faction counts as a friend of the giver (before neutral ones).</summary>
    const float FriendRelation = 25;

    /// <summary>The fewest allies a big mission brings (a small squad, never one man alone).</summary>
    const int SmallestForce = 3;

    /// <summary>The most allied soldiers one big mission brings (his choice, 2026-11-30: 80; beyond it the place isn't offered).</summary>
    public const int MostAllies = 80;

    /// <summary>
    /// The most allies a big mission brings at your rank with the faction (his rule, 2026-11-30): B 50, A 70, S 100, SS 200 (he first said no
    /// limit, then 200 with stronger mercenaries filling in to stay under it, after the 532-ally Stack battle).
    /// </summary>
    public static int AllyCap(int rank) => rank switch { <= 3 => 50, 4 => 70, 5 => 100, _ => 200 };

    /// <summary>The most armed defenders a big mission's target may have at your rank with the faction: B 40, A 80, S 140, none at SS.</summary>
    public static int DefenderCap(int rank) => rank switch { <= 3 => 40, 4 => 80, 5 => 140, _ => int.MaxValue };


    /// <summary>A failed big mission (harsh, his rule): 30% of your points with the faction, relations -15, a guild rep penalty, 10 days with none.</summary>
    public void RaidFailed(World world, Quest q)
    {
        string f = q.GiverFaction;
        int points = (int)Math.Round(_s.PointsWith(f) * 0.3);
        LosePoints(f, points);
        Access.ChangeRelation(world, _data.FactionIndex(f), -15, "Failed big mission");
        LoseRep(Math.Max(0, q.Rep));
        _s.MissionLock[f] = world.GameHours + 240;
        _dirty = true;
        Notices.Post($"{FactionName(f)} won't forget this: -{points} points, relations -15, -{q.Rep} guild rep, and no big missions from them for 10 days.");
    }

    /// <summary>A won big mission's occupation, carried out while you are away.</summary>
    public void OrderOccupation(int site, string town, string faction)
    {
        if (_s.Occupations.Any(o => o.Site == site)) _s.Occupations.RemoveAll(o => o.Site == site);
        _s.Occupations.Add(new Occupation { Site = site, Town = town, Faction = faction });
        _dirty = true;
        Notices.Post($"{FactionName(faction)} will move into {TownName(site)} once the fighting there is over and you have moved on.");
    }

    /// <summary>Every few seconds: occupations not in place yet are carried out when nobody of yours is near (Meitou refuses a loaded town).</summary>
    void ApplyOccupations(World world)
    {
        _hoursNow = world.GameHours;
        foreach (var o in _s.Occupations.Where(o => !o.Applied).ToList())
        {
            if (Access.Site(o.Site) is not { } site) { _s.Occupations.Remove(o); continue; }
            if (Access.VersionAt(o.Site) == o.Town) { o.Applied = true; Access.HoldTown(o.Site, true); continue; }
            if (Access.YoursNearPoint(world, site.At, 9000)) continue;
            if (!Access.ApplyTown(world, o.Site, o.Town)) continue;
            o.Applied = true;
            Access.HoldTown(o.Site, true);
            _dirty = true;
            Notices.Post($"{FactionName(o.Faction)} have occupied {TownName(o.Site)}.");
            RadiantQuestsMod.Log($"occupation: site {o.Site} is now {o.Town} ({o.Faction})");
        }
    }

    /// <summary>After a load: occupied places are held (Meitou doesn't save the hold); one the game changed back is carried out again later.</summary>
    void HoldOccupations(World world)
    {
        _hoursNow = world.GameHours;
        foreach (var o in _s.Occupations)
        {
            if (Access.Site(o.Site) is null) continue;
            if (Access.VersionAt(o.Site) == o.Town) { o.Applied = true; Access.HoldTown(o.Site, true); }
            else o.Applied = false;
        }
    }

    #endregion

    /// <summary>A quest leaves the list (any way): its type gives back what it held.</summary>
    void End(World world, Quest q)
    {
        _s.Quests.Remove(q);
        _markers.Remove(q.Id);
        try { QuestTypes.Of(q.Kind)?.End(world, this, q); }
        catch (Exception e) { RadiantQuestsMod.Log($"ending quest #{q.Id} ({q.Kind}) skipped a step: {e.Message}"); }
        _dirty = true;
    }

    void Expire(World world)
    {
        // While the world can't be read (an area off after an error) quests can't progress: their time is paused, not run out (audit H3).
        if (WorldAccess.IsOff(WorldAccess.Area.Groups)) return;
        int guildIndex = _data.FactionIndex(Halls.HallsPhase.FactionId);
        bool guildHostile = guildIndex >= 0 && Access.Hostile(guildIndex, _data.PlayerFaction);
        foreach (var q in _s.Quests.ToList())
        {
            // A quest type no longer in the mod (removed in an update): called off once, no penalty (audit M13).
            if (QuestTypes.Of(q.Kind) is null)
            {
                End(world, q);
                RemoveSpawned(world, q);            // (no type to give back what it held: its groups and items by the tag)
                Access.RemoveTagged(world, q.Tag);
                RadiantQuestsMod.Log($"quest #{q.Id}: its kind \"{q.Kind}\" is no longer in the mod; called off");
                Notices.Post($"\"{q.Describe()}\" is no longer a kind of work the guild gives: called off, no penalty.");
                continue;
            }
            // The guild itself turned hostile to you: its halls won't deal with you, so its own work is called off, no cost (audit M12).
            if (q.General && guildHostile)
            {
                End(world, q);
                Notices.Post($"The guild is hostile to you now: \"{q.Describe()}\" is called off, no penalty.");
                continue;
            }
            // A faction no longer in the game (its mod was removed): nobody can take its work back; called off, no penalty (audit M11).
            if (!q.General && _data.FactionIndex(q.GiverFaction) < 0)
            {
                End(world, q);
                Notices.Post($"The faction behind \"{q.Describe()}\" is gone from the game: called off, no penalty.");
                continue;
            }
            // A faction that turned hostile to you takes back its quests, with no cost to you.
            if (!q.General && Access.Hostile(_data.FactionIndex(q.GiverFaction), _data.PlayerFaction))
            {
                End(world, q);
                if (q.Kind == RaidQuest.KindId && !q.RandomMission && !q.Done) MissionTaken(q.GiverFaction, -1);
                Notices.Post($"{Cat.FactionNames.GetValueOrDefault(q.GiverFaction, q.GiverFaction)} is hostile to you now: "
                    + $"their quest is called off ({q.Describe()}), no penalty.");
                continue;
            }
            if (q.Done || world.GameHours <= q.Deadline) continue;
            FailQuest(world, q, "out of time");
        }
    }

    /// <summary>
    /// A quest failed (out of time, or its type says so: a courier died, a recovered item was sold): the fail cost in rep (times the quest's
    /// penalty multiplier) and, for a faction's quest, points and relations.
    /// </summary>
    void FailQuest(World world, Quest q, string why)
    {
        if (TrialEnded(world, q, $"failed ({why})")) return;
        if (SettleDelivered(world, q, $"ended ({why})")) return;
        End(world, q);
        // A big mission's failure has its own (harsh) penalty, already taken by RaidFailed: not a second one here (review 2026-12-01).
        if (q.Kind == RaidQuest.KindId) { Notices.Post($"Quest failed ({why}): {q.Describe()}."); return; }
        int cost = (int)Math.Round(q.Rep * _set.FailCost * Math.Max(1, q.PenaltyMult));
        int relation = q.General ? 0 : Ranks.FailRelation(q.Rank);
        Notices.Post($"Quest failed ({why}): {q.Describe()}." + (cost > 0 ? $" -{cost} guild rep" + (q.General ? "." : " and faction points.") : "")
            + (relation < 0 ? $" Relations {relation}." : ""));
        LoseRep(cost);
        if (!q.General)
        {
            LosePoints(q.GiverFaction, cost);
            Access.ChangeRelation(world, _data.FactionIndex(q.GiverFaction), relation, "Guild quest failed");
        }
    }

    /// <summary>Why the quest type failed a quest, set with its Failed result (shown in the notice).</summary>
    public string FailWhy { get; set; } = "";

    /// <summary>Every 5 s: each quest type marks its targets and refills or ends a quest that has nothing left to find.</summary>
    void Track(World world)
    {
        _lastTrack = world.Tick;
        // Failsafe (his report, 2026-11-29): a guild item no running quest owns (a parcel after a load that lost its job) is taken back.
        // (Not while the save's guild data couldn't be read: its quests' items would all look orphaned - audit C1.)
        int orphans = _unreadable is not null ? 0
            : Perf.Time("track orphans", () => Access.RemoveOrphans(world, "radiantquests:", _s.Quests.Select(q => q.Tag).ToHashSet(StringComparer.Ordinal)));
        if (orphans > 0)
        {
            Notices.Post($"The guild took back {orphans} item{(orphans > 1 ? "s" : "")} from a job it has no record of.");
            _dirty = true;
        }
        foreach (var q in _s.Quests.ToList())
        {
            if (QuestTypes.Of(q.Kind) is not { } type) continue;
            // One quest that keeps failing must never stop the others (audit H4): it is skipped, and called off after three passes in a row.
            try { TrackOne(world, q, type); _trackFails.Remove(q.Id); }
            catch (Exception e)
            {
                int n = _trackFails[q.Id] = _trackFails.GetValueOrDefault(q.Id) + 1;
                RadiantQuestsMod.LogException($"tracking quest #{q.Id} ({q.Kind})", e);
                if (n >= 3 && _s.Quests.Contains(q))
                {
                    _trackFails.Remove(q.Id);
                    try { End(world, q); } catch (Exception e2) { RadiantQuestsMod.LogException($"ending quest #{q.Id}", e2); _s.Quests.Remove(q); }
                    Notices.Post($"Quest called off, no penalty (it broke; see the log): {q.Describe()}.");
                }
            }
        }
        _dirty = true;
    }

    /// <summary>Quests whose tracking failed, and how many passes in a row (not saved: a load starts them over).</summary>
    readonly Dictionary<int, int> _trackFails = [];

    void TrackOne(World world, Quest q, IQuestType type)
    {
        // (Unknown is not gone: with the group and site reads off after an error, nothing is called off, failed or paid - audit H3.)
        if (WorldAccess.IsOff(WorldAccess.Area.Groups)) return;
        {
            var markers = new List<Vector2>();
            TrackResult result;
            using (Perf.Time("track " + q.Kind)) result = type.Track(world, this, q, markers);
            _markers[q.Id] = markers;
            if (q.DeliverAsked) DeliverOnArrival(world, q);
            if (!_s.Quests.Contains(q)) return;   // delivered and paid just now (audit L1)
            if (IsFight(q) && markers.Count > 0) Trail(world, q, markers);
            using (Perf.Time("track fight news")) FightNews(world, q, markers);
            using (Perf.Time("track stock")) StockNews(world, q);
            if (result == TrackResult.CallOff)
            {
                End(world, q);
                Notices.Post($"Quest called off, no penalty: {q.Describe()}.");
            }
            else if (result == TrackResult.Failed)
            {
                FailQuest(world, q, FailWhy.Length > 0 ? FailWhy : "it can't be done any more");
                FailWhy = "";
            }
        }
    }

    void GainPoints(string faction, int amount)
    {
        if (amount <= 0) return;
        int before = RankWith(faction);
        _s.FactionPoints[faction] = _s.PointsWith(faction) + amount;
        if (RankWith(faction) > before)
            RadiantQuestsMod.Toast($"Rank up with {Cat.FactionNames.GetValueOrDefault(faction, faction)}! You are now their rank {Ranks.Name(RankWith(faction))}.");
    }

    void LosePoints(string faction, int amount)
    {
        if (amount <= 0 || !_s.FactionPoints.ContainsKey(faction)) return;
        int before = RankWith(faction);
        _s.FactionPoints[faction] = Math.Max(0, _s.PointsWith(faction) - amount);
        if (RankWith(faction) < before)
            RadiantQuestsMod.Toast($"Your rank with {Cat.FactionNames.GetValueOrDefault(faction, faction)} dropped to {Ranks.Name(RankWith(faction))}.");
    }

    void GainRep(int amount)
    {
        if (amount <= 0) return;
        int before = Rank;
        _s.Lifetime += amount;
        _s.Balance += amount;
        _dirty = true;
        if (RadiantQuestsMod.Settings.Trials)
        {
            if (EarnedRank > _s.Promoted && _set.RankOf(_s.Lifetime - amount) <= _s.Promoted && _s.Member)
                RadiantQuestsMod.Toast($"You have the rep for guild rank {Ranks.Name(_s.Promoted + 1)}: take the rank trial at a guild clerk.");
        }
        else if (Rank > before) RadiantQuestsMod.Toast($"Guild rank up! You are now rank {Ranks.Name(Rank)}: harder, better-paid quests are open.");
    }

    void LoseRep(int amount)
    {
        if (amount <= 0) return;
        int before = Rank;
        _s.Lifetime = Math.Max(0, _s.Lifetime - amount);
        _s.Balance = Math.Max(0, _s.Balance - amount);
        _dirty = true;
        if (Rank < before) RadiantQuestsMod.Toast($"Your guild rank dropped to {Ranks.Name(Rank)}.");
    }

    /// <summary>Spends <paramref name="amount"/> rep you can spend (lifetime rep and rank stay); false if you don't have it.</summary>
    bool SpendRep(long amount)
    {
        if (_s.Balance < amount) return false;
        _s.Balance -= amount;
        _dirty = true;
        return true;
    }

    #endregion

    #region Spawning near a town

    /// <summary>How near one of yours keeps a brought-in group from being removed (roughly what you can see).</summary>
    const float SeenReach = 3000;

    /// <summary>
    /// A quest ended (any way): groups the game made and the quest only tagged are given back at once; those it brought in keep the tag and
    /// leave the world later by <see cref="Cleanup"/> (his rule, 2026-11-23: spawns exist only for a taken quest).
    /// </summary>
    public void RemoveSpawned(World world, Quest q) => Access.ReleaseNatural(world, q.Tag);

    long _lastCleanup = long.MinValue / 2;

    /// <summary>Courier recipients placed and standing now (person to quest id), filled by the courier's look; display only.</summary>
    readonly Dictionary<CharacterId, int> _recipients = [];

    /// <summary>The clerk whose store the window last opened (its view is made while it is shown).</summary>
    CharacterId _storeClerk;

    /// <summary>Notes a courier's recipient for the right-click row (or clears the quest's entry).</summary>
    public void SetRecipient(int questId, CharacterId who)
    {
        foreach (var k in _recipients.Where(kv => kv.Value == questId).Select(kv => kv.Key).ToList()) _recipients.Remove(k);
        if (who != CharacterId.None) _recipients[who] = questId;
    }

    /// <summary>
    /// A courier's parcel handed to its recipient (his rule, 2026-12-02: no conversation, so a sleeping or wordless recipient can't stop it):
    /// right-click them, your carrier walks over, and the parcel is handed over as soon as one of yours carrying it is within reach.
    /// </summary>
    void Deliver(World world, DeliverParcel d)
    {
        if (_s.Quests.FirstOrDefault(x => x.Id == d.QuestId) is not { Kind: ItemQuestKinds.Courier } q) return;
        if (!_recipients.TryGetValue(d.Npc, out int qid) || qid != q.Id) return;
        if (d.OnArrival)
        {
            q.DeliverAsked = true;
            _dirty = true;
            if (TryDeliver(world, q, quiet: true)) return;
            RadiantQuestsMod.Toast($"Taking the guild parcel to {q.Recipient}.");
            return;
        }
        TryDeliver(world, q, quiet: false);
    }

    /// <summary>The asked hand-over, each look: done once the carrier has reached the recipient.</summary>
    void DeliverOnArrival(World world, Quest q)
    {
        if (q.DeliverAsked && q.Kind == ItemQuestKinds.Courier && !q.Done) TryDeliver(world, q, quiet: true);
    }

    /// <summary>Hands the parcel over when one of yours carrying it is within reach of the recipient (true: done).</summary>
    bool TryDeliver(World world, Quest q, bool quiet)
    {
        var npc = _recipients.Where(kv => kv.Value == q.Id).Select(kv => kv.Key).FirstOrDefault();
        if (npc == CharacterId.None || Access.At(world, npc) is not { } at) return false;
        string who = q.Recipient.Length > 0 ? q.Recipient : (world.Characters.NameOf(npc) ?? "").Trim() is { Length: > 0 } n ? n : "the barman";
        if (!Access.TakeCarried(world, at, ClerkReachUnits, ItemCatalog.ParcelRecord, 1, q.Tag))
        {
            if (!quiet) RadiantQuestsMod.Toast($"The one carrying the parcel must be next to {who}.");
            return false;
        }
        q.DeliverAsked = false;
        SetRecipient(q.Id, CharacterId.None);
        RadiantQuestsMod.Toast($"{who} takes the guild parcel.");
        Finish(world, q, Cat.FactionNames.GetValueOrDefault(q.GiverFaction, q.GiverFaction));
        _dirty = true;
        return true;
    }

    /// <summary>A brought-in group to take out of the world at the next cleanup, whoever is near (removal can't happen where hand-ins run).</summary>
    public void RemoveSoon(ulong key)
    {
        if (key != 0 && !_s.RemoveNow.Contains(key)) { _s.RemoveNow.Add(key); _dirty = true; _lastCleanup = long.MinValue / 2; }
    }

    /// <summary>The world's slow step: the only serial step where groups may be removed (Meitou's rule).</summary>
    public void SlowWorld(World world)
    {
        if (world.Tick - _lastCleanup >= 300)
        {
            Guarded("occupations", () => ApplyOccupations(world));
            Guarded("spawn checks", () => CheckSpawns(world));
            Guarded("cleanup", () => Cleanup(world));
        }
    }

    /// <summary>Broken spawns in a row after which a spawn group is not brought in again in this save.</summary>
    const int StrikesOut = 3;

    /// <summary>
    /// Every ten seconds: the first-spawn check of brought-in groups (his rules, 2026-11-23). A group is looked at once it is loaded and has
    /// settled (the second look). If it came out broken (WorldAccess.GroupProblem) it is given up on for its quest at once (marked skipped:
    /// the quest's tracking brings a replacement, from another spawn group where there is one) and is cleared away like any group no longer
    /// needed; its spawn group gets a strike, and after 3 in a row it is not brought in again in this save. A good spawn clears the strikes.
    /// </summary>
    void CheckSpawns(World world)
    {
        if (_s.SpawnChecks.Count == 0) return;
        var groups = Access.Groups(world);
        foreach (var (key, check) in _s.SpawnChecks.OrderBy(kv => kv.Key).ToList())
        {
            var g = groups.FirstOrDefault(x => x.Key == key);
            if (g is null || world.GameHours - check.Hours > 48) { _s.SpawnChecks.Remove(key); continue; }
            if (!Access.Loaded(world, g.Id)) continue;
            if (!check.LoadedSeen) { check.LoadedSeen = true; continue; }
            _s.SpawnChecks.Remove(key);
            _dirty = true;
            if (Access.GroupProblem(world, g.Id) is not { } problem)
            {
                _s.SpawnStrikes.Remove(check.Template);
                continue;
            }
            SpawnBroke(key, check, problem);
        }
    }

    /// <summary>A brought-in group came out broken: a strike for its spawn group, and its quest gives it up and brings a replacement.</summary>
    void SpawnBroke(ulong key, SpawnCheck check, string problem)
    {
        {
            int strikes = _s.SpawnStrikes[check.Template] = _s.SpawnStrikes.GetValueOrDefault(check.Template) + 1;
            RadiantQuestsMod.Log($"brought-in group {check.Template} came out broken ({problem}): strike {strikes} of {StrikesOut}"
                + (strikes >= StrikesOut ? "; not brought in again in this save (overrides \"allowspawn\" lets it back)" : ""));
            if (_s.Quests.FirstOrDefault(x => x.Id == check.Quest) is { } q)
            {
                if (!q.Skipped.Contains(key)) q.Skipped.Add(key);
                q.Broken.Remove(check.Template);
                q.Broken.Add(check.Template);   // last = the one to retry
                q.Retries++;
                q.LastRefill = -1;   // the replacement comes at once
            }
        }
    }

    /// <summary>
    /// Every ten seconds (his rule, 2026-11-23): a group the mod brought in leaves the world once it is no longer needed - its quest ended or
    /// gave up on it, or nobody in it stands - at the set hours after its last defeat (at once if it was never fought), and only when none of
    /// your characters is near (else as soon as you have all gone). The dead are the game's to clear as usual.
    /// </summary>
    void Cleanup(World world)
    {
        _lastCleanup = world.Tick;
        var groups = Access.Groups(world);
        var live = new HashSet<ulong>(groups.Select(g => g.Key));
        foreach (var key in _s.SpawnDefeats.Keys.Where(k => !live.Contains(k)).ToList()) _s.SpawnDefeats.Remove(key);
        // Taken away now (a capture handed in), whoever stands near; gone from the list once gone from the world.
        foreach (var key in _s.RemoveNow.ToList())
        {
            var g = groups.FirstOrDefault(x => x.Key == key);
            if (g is null || Access.Despawn(world, g.Id)) { _s.RemoveNow.Remove(key); _dirty = true; }
        }
        // A group the game made, tagged for a quest the guild no longer has (it ended without its own ending): given back, so it can be a
        // quest's target again. Not while the saved guild data couldn't be read (its quests are unknown then).
        if (_unreadable is null)
            foreach (var tag in groups.Where(g => !g.ModSpawned && g.Tag.StartsWith("radiantquests:", StringComparison.Ordinal)
                         && !_s.Quests.Any(q => q.Tag == g.Tag)).Select(g => g.Tag).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToList())
            {
                Access.ReleaseNatural(world, tag);
                RadiantQuestsMod.Detail($"a group tagged {tag} (no such quest any more) given back to the game");
            }
        foreach (var g in groups)
        {
            if (!g.ModSpawned || !g.Tag.StartsWith("radiantquests:", StringComparison.Ordinal)) continue;
            var q = _s.Quests.FirstOrDefault(x => x.Tag == g.Tag);
            bool needed = q is not null && !q.Skipped.Contains(g.Key) && g.Standing > 0;
            if (needed) continue;
            // Beaten by someone else (no defeat of yours on record): its timer starts when it is first seen with nobody standing.
            if (g.Standing == 0 && !_s.SpawnDefeats.ContainsKey(g.Key))
            {
                _s.SpawnDefeats[g.Key] = world.GameHours;
                continue;
            }
            double due = _s.SpawnDefeats.TryGetValue(g.Key, out double last) ? last + _set.DefeatedHours : 0;
            if (world.GameHours < due || Access.YoursNearPoint(world, g.At, SeenReach)) continue;
            if (Access.Despawn(world, g.Id))
            {
                _s.SpawnDefeats.Remove(g.Key);
                _dirty = true;
                RadiantQuestsMod.Detail($"brought-in group {g.TemplateId} ({g.Tag}) left the world");
            }
        }
    }

    /// <summary>
    /// The out-of-reach failsafe (any quest type can use it): when one of yours has been near <paramref name="groups"/> for the set hours with
    /// none of them reached (no one of yours in the fight) and no progress, the nearest such group is returned to be given up on. Never while
    /// you fight or progress.
    /// </summary>
    public GroupInfo? OutOfReach(World world, Quest q, IEnumerable<GroupInfo> groups)
    {
        GroupInfo? nearOne = null;
        bool contact = false;
        foreach (var g in groups)
        {
            var (isNear, inFight) = Access.Contact(world, g.Id, StuckNear, StuckReach);
            if (inFight) contact = true;
            if (isNear && nearOne is null) nearOne = g;
        }
        if (contact || nearOne is null || q.Have != q.NearHave)
        {
            q.NearSince = nearOne is null || contact ? -1 : world.GameHours;
            q.NearHave = q.Have;
            return null;
        }
        if (q.NearSince < 0) q.NearSince = world.GameHours;
        if (world.GameHours - q.NearSince < _set.StuckHours) return null;
        q.NearSince = -1;
        q.Skipped.Add(nearOne.Key);
        _dirty = true;
        RadiantQuestsMod.Detail($"quest #{q.Id}: group {nearOne.TemplateId} given up as out of reach");
        return nearOne;
    }

    /// <summary>How near one of yours must be to count as trying to reach a target, and how near is "reached" (in the fight).</summary>
    const float StuckNear = 1500, StuckReach = 400;

    /// <summary>
    /// Spawns one ordinary group of <paramref name="t"/> for <paramref name="q"/> in a region around the town where it naturally lives (any
    /// region where wild things live, for an out-of-region quest), from a third of the quest area out to the furthest-spawn setting; never a
    /// guild faction's or your own group. The group that fits <paramref name="want"/> best (default: what is still needed): where Meitou can
    /// cap a spawn, one whose sizes include it, spawned at exactly that many; else the one whose usual size is nearest. With
    /// <paramref name="most"/>, never more than that (a top-up never brings more than what is missing). Returns the group, null when none.
    /// </summary>
    public (int Size, ulong Key)? SpawnNear(World world, Quest q, Target t, Survey survey, int most = int.MaxValue, int want = 0,
        Vector2? ahead = null, bool? stray = null, IReadOnlyCollection<string>? only = null)
    {
        bool isStray = stray ?? q.Stray;
        if (want <= 0) want = Math.Max(1, q.Need - q.Have);
        want = Math.Min(want, most);
        bool cap = WorldAccess.CanCap;
        var templates = isStray ? Survey.AnyTemplates(Cat, t) : survey.LocalTemplates(Cat, t);
        if (only is not null) templates = [.. templates.Where(only.Contains)];
        // Groups set aside after 3 broken spawns in a row are not used (unless the overrides allow them). A group that just came out broken
        // for this quest is tried again first, at a new spot (his idea, 2026-11-23): a bad spot clears on the retry, a truly broken group
        // strikes out on this one quest and is never used again; then another group is used.
        templates = [.. templates.Where(id => _s.SpawnStrikes.GetValueOrDefault(id) < StrikesOut || Cat.AllowSpawnIds.Contains(id) || Cat.AllowSpawnIds.Contains(t.Id))];
        if (q.Broken.Count > 0 && templates.Contains(q.Broken[^1])) templates = [q.Broken[^1]];
        if (most < int.MaxValue && !cap)
            templates = [.. templates.Where(id => Cat.TemplateMaxSize.TryGetValue(id, out int size) && size <= most)];
        if (templates.Count == 0 || q.Site < 0) return null;
        // How far a template is from the size wanted: with the cap, 0 when its spawn range (Catalog.SpawnRange) holds it; else its usual
        // size's distance. A top-up (with "most") may be smaller than a range's low end: then the nearest.
        bool animals = t.Kind == Catalog.Hunt;
        double Off(string id)
        {
            if (!cap) return Math.Abs(Cat.TemplateSize.GetValueOrDefault(id, want) - want);
            var (lo, hi) = Cat.SpawnRange(id, animals);
            return hi < 1 ? 1000 : want < lo ? lo - want : want > hi ? want - hi : 0;
        }
        // (Retries and given-up groups change the seed, so a retry looks at a new spot.)
        // (Every spawn of the quest so far changes the seed, so a replacement or top-up never lands on the spot of the one before.)
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)q.Id * 0x9E3779B97F4A7C15UL + (ulong)q.Refills + ((ulong)q.Retries << 20) + ((ulong)q.Skipped.Count << 40)
            + ((ulong)q.Spawns << 50)) ^ 0x5241444951554553UL);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            double best = templates.Min(Off);
            var choice = templates.Where(id => Off(id) - best < 0.01).ToList();
            string template = choice[dice.Int(0, choice.Count - 1)];
            int faction = Access.SpawnFaction(template);
            if (faction < 0 || faction == _data.PlayerFaction || Array.BinarySearch(_guildFactions, faction) >= 0) continue;
            var regions = isStray ? Cat.WildRegions : Cat.TemplateRegions.GetValueOrDefault(template);
            if (regions is null || (ahead is { } dir ? AheadSpot(world, survey.At, dir, regions, dice) : RingSpot(world, survey.At, regions, dice, isStray ? 0 : q.Far))
                is not { } spot) continue;
            // Its home is the place nearest where it stands, not the quest's town (his report, 2026-12-02: far-off squads wander round
            // their home, so every brought-in group walked to the guild's town and ended "just outside town"). An ambush keeps the town.
            // (Never a guild hall or outpost, nor the quest's own town: a group homed there walks to it - his vanilla test, 2026-12-02.)
            int home = ahead is null && Access.SitesNear(spot, HomeReach)
                    .Where(s => s.Index != q.Site && s.Index < _data.Sites.Count && _data.Sites[s.Index].Town.Faction != Halls.HallsPhase.FactionId)
                    .OrderBy(s => Vector2.Distance(s.At, spot)).ThenBy(s => s.Index).FirstOrDefault() is { } near
                ? near.Index : q.Site;
            var (size, key) = Access.Spawn(world, faction, template, home, spot, q.Tag, cap ? want : 0);
            if (size <= 0) continue;
            q.Spawned = true;
            q.Spawns++;
            _s.SpawnChecks[key] = new SpawnCheck { Template = template, Quest = q.Id, Hours = world.GameHours };
            RadiantQuestsMod.Detail($"quest #{q.Id}: spawned {template} ({_data.FactionId(faction)}) at {spot.X:0},{spot.Y:0} (home site {home}), {size} strong (wanted {want})");
            return (size, key);
        }
        return null;
    }

    /// <summary>How far a brought-in group's home (the nearest place) may be from where it stands.</summary>
    const float HomeReach = 40000;

    /// <summary>
    /// A spot for a group (his rules, 2026-11-23), on rings out from <paramref name="at"/>, as near as can be (seeded order): in one of
    /// <paramref name="regions"/> (the kind's own; any wild region for a rare out-of-region quest), out of sight of all your characters (it is
    /// still marked on the map at once), and good ground (WorldAccess.SpotProblem: dry, not steep, reachable from the town's side). Null when
    /// there is none out to the furthest-spawn setting.
    /// </summary>
    Vector2? RingSpot(World world, Vector2 at, IReadOnlySet<string> regions, Dice dice, float far = 0)
    {
        if (regions.Count == 0) return null;
        float range = _set.TargetRange, limit = Math.Max(range, _set.SpawnLimit);
        int seen = 0, region = 0, ground = 0, crowded = 0, town = 0;
        string lastProblem = "";
        // Never on top of another group the mod brought in (his test, 2026-11-24: five quests' spawns landed on one spot and fought each other).
        var others = Access.Groups(world).Where(g => g.ModSpawned && g.Tag.StartsWith("radiantquests:", StringComparison.Ordinal)).Select(g => g.At).ToList();
        // Rings from the rolled distance outward and inward, nearest to it first (his rule, 2026-12-02); without one, from 0.3 of the area out.
        var rings = new List<float>();
        if (far > 0)
        {
            for (float r = 1500; r <= limit; r += 1500) rings.Add(r);
            rings = [.. rings.OrderBy(r => Math.Abs(r - far)).ThenBy(r => r)];
        }
        else for (float r = range * 0.3f; r <= limit; r += Math.Max(1000, range * 0.1f)) rings.Add(r);
        foreach (float r in rings)
        {
            double start = dice.Double() * Math.PI * 2;
            for (int i = 0; i < 16; i++)
            {
                double a = start + i * Math.PI / 8;
                var p = at + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                if (Access.Region(p) is not { } g || !regions.Contains(g)) { region++; continue; }
                if (Access.YoursNearPoint(world, p, SightReach)) { seen++; continue; }
                if (NearSettlement(p)) { town++; continue; }
                if (others.Any(o => Vector2.Distance(o, p) < SpawnSpacing)) { crowded++; continue; }
                if (Access.SpotProblem(world, p, at) is { } problem) { ground++; lastProblem = problem; continue; }
                return p;
            }
        }
        RadiantQuestsMod.Detail($"no spawn spot near {at.X:0},{at.Y:0}: {region} outside the regions, {seen} in your sight, {town} at a town, {crowded} near another "
            + $"brought-in group, {ground} bad ground (last: {lastProblem})");
        return null;
    }

    /// <summary>
    /// A spot AHEAD of <paramref name="at"/> toward <paramref name="toward"/> (a courier's ambush, his rule 2026-11-24: always out of sight,
    /// in front so it can cut the courier off): 3500 to 9000 units out, within 50 degrees either side of the way, nearest and straightest
    /// first (seeded tie order), by the same checks as <see cref="RingSpot"/>. Null when there is none.
    /// </summary>
    Vector2? AheadSpot(World world, Vector2 at, Vector2 toward, IReadOnlySet<string> regions, Dice dice)
    {
        var way = toward - at;
        if (regions.Count == 0 || way.LengthSquared() < 1) return null;
        double heading = Math.Atan2(way.Y, way.X);
        var others = Access.Groups(world).Where(g => g.ModSpawned && g.Tag.StartsWith("radiantquests:", StringComparison.Ordinal)).Select(g => g.At).ToList();
        int side = dice.Chance(0.5) ? 1 : -1;
        int region = 0, seen = 0, town = 0, crowded = 0, ground = 0;
        // A narrow cone first (3500-9000 out, 50 degrees either side); when towns, sight or other groups fill it (his test: a run past
        // Squin found nothing), a wider one (up to 15000 out, 100 degrees either side).
        foreach (var (far, steps) in new[] { (9000f, 5), (15000f, 10) })
        for (float r = 3500; r <= far; r += 750)
            for (int i = 0; i <= steps * 2; i++)
            {
                // 0, +10, -10, +20, -20 ... degrees (the first side seeded).
                double off = (i + 1) / 2 * 10 * (i % 2 == 1 ? side : -side) * Math.PI / 180;
                var p = at + new Vector2((float)Math.Cos(heading + off), (float)Math.Sin(heading + off)) * r;
                if (Access.Region(p) is not { } g || !regions.Contains(g)) { region++; continue; }
                if (Access.YoursNearPoint(world, p, SightReach)) { seen++; continue; }
                if (NearSettlement(p)) { town++; continue; }
                if (others.Any(o => Vector2.Distance(o, p) < SpawnSpacing)) { crowded++; continue; }
                if (Access.SpotProblem(world, p, at) is not null) { ground++; continue; }
                return p;
            }
        RadiantQuestsMod.Detail($"no ambush spot ahead of {at.X:0},{at.Y:0}: {region} outside the kind's regions, {seen} in your sight, {town} at a town, "
            + $"{crowded} near another group, {ground} bad ground");
        return null;
    }

    /// <summary>
    /// Whether <paramref name="p"/> is in or right next to a town, village or outpost (his report, 2026-11-24: Crop Louse brought into a
    /// hive village): within the place's radius plus <see cref="SettlementMargin"/>. Camps and nests are not settlements.
    /// </summary>
    /// <summary>Whether a brought-in group may stand at <paramref name="p"/>: good ground and clear of every settlement (the spawn rules).</summary>
    public bool GoodGround(World world, Vector2 p, Vector2 from) => !NearSettlement(p) && Access.SpotProblem(world, p, from) is null;

    /// <summary>How far from a place's centre a spawned group must be (the settlement check's reach), for a big mission's rally point.</summary>
    public float SettlementReach(SiteInfo s) => Math.Max(600f, s.Radius) + SettlementMargin;

    bool NearSettlement(Vector2 p)
    {
        _settlements ??= [.. Enumerable.Range(0, _data.Sites.Count)
            .Where(i => _data.Sites[i].Town.Type is Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village
                or Meitou.Data.Gameplay.TownType.Outpost)
            .Select(i => Access.Site(i)).Where(s => s is not null).Select(s => (s!.At, Math.Max(600f, s.Radius) + SettlementMargin))];
        foreach (var (at, reach) in _settlements)
            if (Vector2.DistanceSquared(at, p) <= reach * reach) return true;
        return false;
    }

    List<(Vector2 At, float Reach)>? _settlements;

    /// <summary>How far outside a settlement's own radius nothing is brought in (units).</summary>
    const float SettlementMargin = 1500;

    /// <summary>How far your characters see (units): nothing is spawned nearer than this to any of them.</summary>
    const float SightReach = 3000;

    /// <summary>How far apart groups the mod brings in are kept (units), so two quests' spawns never meet at once.</summary>
    const float SpawnSpacing = 1500;

    #endregion

    #region View, hash, save

    /// <summary>Publishes the view at once (between ticks, after the paused interface's commands).</summary>
    public void PublishNow(World world) => Publish(world);

    /// <summary>
    /// The markers a quest shows (his rule, 2026-11-25): a fight's targets only once one of yours is close (NearReveal), unless the "Fight
    /// markers always" setting is on; every other quest's (a parcel's town, a camp, a stolen parcel) always.
    /// </summary>
    IEnumerable<Vector2> Shown(World world, Quest q, List<Vector2> at) =>
        !IsFight(q) || RadiantQuestsMod.Settings.FightMarkersAlways ? at : at.Where(m => Access.YoursNearPoint(world, m, NearReveal));

    /// <summary>What an offer pays you now: the pay settings and the below-rank cut applied (window, dialogue and payout alike - audit M18).</summary>
    (long Cats, int Rep) PayOf(Offer o, int myRank)
    {
        var (c, r) = _set.ReduceBelowRank ? Ranks.BelowRankPay(myRank - o.Rank) : (1.0, 1.0);
        return ((long)Math.Round(o.Cats * c * _set.CatsMult), (int)Math.Round(o.Rep * r * _set.RepMult));
    }

    /// <summary>How near one of yours must be for a fight's target to be marked (units).</summary>
    const float NearReveal = 2500;   // (his call, 2026-11-25: 4000 was a little too far)

    void Publish(World world)
    {
        using var timed = Perf.Time("publish");
        RefreshHandIn(world);
        _dirty = false;
        _lastPublish = world.Tick;
        int rank = Rank;
        var quests = _s.Quests.Select(q => new QuestView(q.Id, q.DescribeWithBest(), q.Rank, q.Have, q.Need,
            q.Deadline >= double.MaxValue / 2 ? double.PositiveInfinity : q.Deadline - world.GameHours, q.CatsNow, q.RepNow, q.Done, q.General,
            Cat.FactionNames.GetValueOrDefault(q.GiverFaction, q.GiverFaction),
            q.Done ? [] : _markers.TryGetValue(q.Id, out var at) ? [.. Shown(world, q, at)] : [], q.TargetId, Difficulty.Band(q.Score, q.Rank), TownName(q.Site),
            q.General ? 0 : (int)Math.Floor((q.Relation >= 0 ? q.Relation : Ranks.Relation(q.Rank, 0)) * q.PayShare))
            { Kind = q.Kind, Site = q.Site, Rumour = q.Rumour, RumourCost = HasRumours(q) && (q.RumourLevel < MostRumour || IsFight(q)) && !q.Done ? RumourCost(q) : 0, MarkersHidden = q.MarkersHidden, Party = q.Party.Count, Fighters = q.Party.Union(q.Fighters).Count(),
                RumourRep = HasRumours(q) && (q.RumourLevel < MostRumour || IsFight(q)) && !q.Done ? RumourRepCost(q) : 0,
                ExtendCost = !q.Done && !q.Extended && q.Deadline < double.MaxValue / 2 ? ExtendCost(q) : 0,
                Tracked = _markers.TryGetValue(q.Id, out var tracked) ? tracked.Count : 0, Delivered = q.Delivered, AbandonNote = AbandonNote(q) }).ToList();
        var boards = new Dictionary<int, BoardView>();
        OfferView View(Offer o, int myRank)
        {
            var (cats, rep) = PayOf(o, myRank);
            string limit = (o.Note.Length > 0 ? $"  ({o.Note})" : "") + (o.Hours < 0 ? "  (no time limit)" : o.Hours > 0 ? $"  ({o.Hours / 24:0.#} days)" : "");
            return new OfferView(o.Slot, o.Describe() + limit, o.Rank, cats,
                rep, o.Taken, o.Rank > myRank, o.Relation, Difficulty.Band(o.Score, o.Rank))
                { Squads = QuestTypes.Of(o.Kind)?.Squads == true, Elsewhere = !o.Taken && TakenAs(o) is { } other ? GiverName(other) : "" };
        }
        foreach (var b in _s.Boards)
        {
            int frank = RankWith(b.GiverFaction);
            boards[b.Site] = new BoardView(b.Site, b.Day, [.. b.Offers.Select(o => View(o, rank))], [.. b.FactionOffers.Select(o => View(o, frank))],
                RerollCost(rank));
        }
        var standings = new Dictionary<string, FactionStanding>(StringComparer.Ordinal);
        foreach (var f in _clerks.Values.Select(c => c.Faction).Concat(_s.FactionPoints.Keys).Distinct())
        {
            int fr = RankWith(f);
            standings[f] = new FactionStanding(fr, _s.PointsWith(f), _set.FactionNextAt(fr), Access.Relation(_data.FactionIndex(f), _data.PlayerFaction))
                { Served = _s.Served.GetValueOrDefault(f), MissionOpen = MissionOpen(f), MissionLockedHours = Math.Max(0, _s.MissionLock.GetValueOrDefault(f) - world.GameHours) };
        }
        Volatile.Write(ref s_view, new GuildView(world.Tick, world.GameHours, _s.Lifetime, _s.Balance, rank, _set.NextRankAt(rank), quests, boards,
            // (Halls only, his rule 2026-12-01, built 2026-12-02: a town's barman is kept inside the mod as its faction rep's board-keeper and a
            // courier's fallback recipient, but is no guild clerk to the player: no menu row, no guild line, no board.)
            _clerks.Where(kv => kv.Value.Rep || kv.Value.Faction == Halls.HallsPhase.FactionId).ToDictionary(kv => kv.Key, kv => kv.Value), standings)
        {
            HandIn = _handInView,
            HallReps = _clerks.Values.Where(c => c.Faction == Halls.HallsPhase.FactionId).Select(c => c.Site).Distinct()
                .ToDictionary(s => s, s => (IReadOnlyList<RepTown>)RepTownsFor(world, s)),
            Member = _s.Member || !RadiantQuestsMod.Settings.Trials,
            TrialDue = TrialDue() is { } due ? due.Kind == 1 ? "Entry trial: an easy fight to join the guild." : $"Rank trial for rank {Ranks.Name(due.Rank)}: a fair fight of that rank." : "",
            RewardsDue = [.. _s.RewardsDue],
            RewardChoices = _s.RewardsDue.Count > 0 ? (_rewardChoices ??= RewardChoices()) : [],
            TargetFactions = TargetFactionSet(),
            HallPointers = _s.HallPointed ? new HashSet<CharacterId>() : _clerks.Values.Where(IsTownKeeper).Select(c => c.Id).ToHashSet(),
            Recipients = new Dictionary<CharacterId, int>(_recipients),
            Store = _storeClerk != CharacterId.None && _clerks.TryGetValue(_storeClerk, out var storeClerk) ? StoreViewOf(world, storeClerk) : null,
            TalkTexts = _talkTexts,
            TalkStamp = _talkStamp,
            PartyPick = _partyPick,
            PartyPickStamp = _partyPickStamp,
            TalkHandIn = _talkHandIn,
            TalkHandInStamp = _talkHandInStamp,
        });
    }

    public void Hash(ref StateHasher hasher)
    {
        _s.Hash(ref hasher);
        HashDefeats(ref hasher);
        hasher.Add(_tookIt);
        hasher.Add(_talkRank);
        hasher.Add(_chosenSlot);
    }

    // (NaN or infinity anywhere in the state must not stop the save: audit C2.)
    static readonly JsonSerializerOptions s_json = new() { IncludeFields = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>
    /// The save's guild data as read, when it could not be understood (audit C1): written back unchanged on every save, so the player's
    /// rep, ranks and quests are never overwritten by the fresh state this session runs on. Null when the data was read fine.
    /// </summary>
    byte[]? _unreadable;

    public void Write(Stream stream)
    {
        if (_unreadable is { } raw)
        {
            stream.Write(raw, 0, raw.Length);
            return;
        }
        KeepSiteKeys();
        JsonSerializer.Serialize(stream, _s, s_json);
    }

    public void Read(Stream stream)
    {
        byte[] raw;
        using (var copy = new MemoryStream()) { stream.CopyTo(copy); raw = copy.ToArray(); }
        _unreadable = null;
        try
        {
            _s = JsonSerializer.Deserialize<GuildState>(raw, s_json) ?? new GuildState();
            // (From a newer version of the mod: kept untouched, as unreadable data is, rather than half-read and saved over.)
            if (_s.Format > GuildState.CurrentFormat)
                throw new InvalidDataException($"the guild data is format {_s.Format}, from a newer Radiant Quests (this one reads up to {GuildState.CurrentFormat})");
            _s.Format = GuildState.CurrentFormat;
            _s.RewardsDue ??= [];
            _s.Quests ??= [];
            _s.Boards ??= [];
            _s.FactionPoints = new Dictionary<string, long>(_s.FactionPoints ?? [], StringComparer.Ordinal);
            _s.Served = new Dictionary<string, int>(_s.Served ?? [], StringComparer.Ordinal);
            _s.MissionsTaken = new Dictionary<string, int>(_s.MissionsTaken ?? [], StringComparer.Ordinal);
            _s.MissionLock = new Dictionary<string, double>(_s.MissionLock ?? [], StringComparer.Ordinal);
            _s.Occupations ??= [];
            _s.RefusedAllies ??= [];
            _s.SeenDefenders = new Dictionary<int, int>(_s.SeenDefenders ?? []);
            _s.SpawnDefeats ??= [];
            _s.RemoveNow ??= [];
            _s.Hits ??= [];
            _s.LastParty ??= [];
            _s.Shown ??= [];
            foreach (var sb in _s.Shown.Values) { sb.Keys ??= []; sb.PrevKeys ??= []; }
            _s.SpawnChecks ??= [];
            _s.SpawnStrikes = new Dictionary<string, int>(_s.SpawnStrikes ?? [], StringComparer.Ordinal);
            _s.Stores = new Dictionary<string, Store>(_s.Stores ?? [], StringComparer.Ordinal);
            _s.NoShopSites ??= [];
            foreach (var b in _s.Boards) b.FactionOffers ??= [];
            foreach (var q in _s.Quests)
            {
                q.Defeated ??= [];
                q.Aged ??= [];
                q.Broken ??= [];
                q.Skipped ??= [];
                q.LostToOthers ??= [];
                q.Roster ??= [];
                // Before 0.7.0 a group quest was a "cull" with Group set.
                if (q.Group && q.Kind == Catalog.Cull) q.Kind = GroupQuest.KindId;
                // (A deadline missing from the data means none, never "already over": audit C2.)
                if (q.Deadline <= 0) q.Deadline = double.MaxValue;
            }
            // (After the lists are mended, so a missing one can't stop the migration: audit C1.)
            _s.SiteKeys ??= [];
            MapSavedSites();
            MigrateProgression();
            _dirty = true;
        }
        catch (Exception e)
        {
            // Never lose the player's guild progress (audit C1): the data is kept exactly as it was and written back on every save; this
            // session runs on a fresh state, and the player is told. A later version that can read it gets it back.
            _unreadable = raw.Length > 0 ? raw : null;
            _s = new GuildState();
            RadiantQuestsMod.LogException("reading the saved guild state", e);
            if (_unreadable is not null)
                Notices.Post("Radiant Quests could not read this save's guild progress. It is kept safe and unchanged in the save, but nothing "
                    + "you do with the guild this session will be saved. Please report it with the game's log.");
        }
    }

    #endregion
}
