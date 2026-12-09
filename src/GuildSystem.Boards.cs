// Radiant Quests for Meitou. GPLv3 or later.
// Boards: each town's offers, built from what lives around it (the local survey) by asking every quest type for candidates.
//   - Variety: a target is used once per board while others are left (doubles only when the town has nothing else); targets actually
//     standing around the town are favoured over ones that would have to be spawned.
//   - Each tab always has work you can take at your own rank when anything around can make one.
//   - A board lasts the refresh period (setting, days). Taken offers stay taken: a cleared board stays cleared until it refreshes.
//   - Reroll: for a little guild rep, the offers not taken yet are replaced.
using System.Numerics;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed partial class GuildSystem
{
    /// <summary>The refresh period a moment falls in (boards are remade when it changes).</summary>
    long Period(World world) => (long)Math.Floor(world.GameHours / (24.0 * Math.Max(1, _set.RefreshDays)));

    /// <summary>What a reroll costs at <paramref name="rank"/>: the setting, a little more at higher ranks.</summary>
    int RerollCost(int rank) => _set.RerollCost * (1 + rank / 2);

    void Open(World world, CharacterId clerk)
    {
        if (_clerks.TryGetValue(clerk, out var info)) BoardFor(world, BoardClerk(info));
    }

    /// <summary>The town's clerk for a representative (the board is the town's, made from where its clerk stands), else the contact itself.</summary>
    ClerkInfo BoardClerk(ClerkInfo contact) =>
        !contact.Rep ? contact : _clerks.Values.Where(c => !c.Rep && c.Site == contact.Site).OrderBy(c => c.Id.Slot).FirstOrDefault() ?? contact;

    Board BoardFor(World world, ClerkInfo clerk)
    {
        using var timed = Perf.Time("board");
        long period = Period(world);
        _s.Boards.RemoveAll(b => b.Day != period);
        if (_s.Boards.FirstOrDefault(b => b.Site == clerk.Site) is { } have) return have;
        var board = new Board { Site = clerk.Site, Day = period, GiverFaction = clerk.Faction };
        Fill(world, board, new Vector2(clerk.Position.X, clerk.Position.Z));
        _s.Boards.Add(board);
        _dirty = true;
        return board;
    }

    /// <summary>
    /// Test channel only: puts one offer of quest kind <paramref name="kind"/> at rank <paramref name="rank"/> on the clerk's General board (its
    /// first candidate there), paid as the board pays, so one item quest can be tested alone. Logs what it made.
    /// </summary>
    void TestOffer(World world, CharacterId clerk, string kind, int rank, bool take = false, string filter = "", bool squad = false)
    {
        if (!_clerks.TryGetValue(clerk, out var info) || QuestTypes.Of(kind) is not { } type) { RadiantQuestsMod.Log($"test offer: no clerk or kind {kind}"); return; }
        var board = BoardFor(world, BoardClerk(info));
        var at = new Vector2(info.Position.X, info.Position.Z);
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)world.Tick + 0x7465));
        // Faction-only kinds (big missions) are made and taken as faction work.
        var tab = type.Offered(_set, Tab.General) ? Tab.General : Tab.Faction;
        var survey = Survey.Of(world, Access, Cat, at, _set.TargetRange);
        // With a filter: new rolls until an offer's target name has it (at most 60).
        Candidate? pick = null;
        for (int roll = 0; roll < 60 && pick is null; roll++)
        {
            var rctx = new BoardContext(world, this, survey, tab, _data.FactionIndex(info.Faction), info.Faction,
                new Dice(world.Seed ^ Rng.Mix((ulong)world.Tick * 131 + (ulong)roll + 0x7465)), info.Site);
            foreach (var c in type.Candidates(rctx, Math.Clamp(rank, 0, Ranks.Top)))
                if (filter.Length == 0 || c.Offer.TargetName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || c.Offer.Describe().Contains(filter, StringComparison.OrdinalIgnoreCase)) { pick = c; break; }
            if (filter.Length == 0) break;
        }
        if (pick is not { } made) { RadiantQuestsMod.Log($"test offer: no {kind} at {Ranks.Name(rank)}{(filter.Length > 0 ? $" matching {filter}" : "")}"); return; }
        var o = Clone(made.Offer);
        (o.Cats, o.Rep) = Difficulty.Pay(o.Score, o.Rank, dice.Double(), dice.Double());
        if (o.Kind == RaidQuest.KindId) { o.Cats = (long)Math.Round(o.Cats * RaidQuest.CatsPremium / 10) * 10; o.Rep = (int)Math.Round(o.Rep * RaidQuest.RepPremium);
                if (o.Outmatched) o.Cats = (long)Math.Round(o.Cats * RaidQuest.OutmatchedPremium / 10) * 10; }
        SetFar(o, survey, dice);
        var list = tab == Tab.Faction ? board.FactionOffers : board.Offers;
        o.Slot = list.Count;
        list.Add(o);
        _dirty = true;
        RadiantQuestsMod.Log($"test offer [{o.Slot}]: {Ranks.Name(o.Rank)} {o.Describe()} {o.Cats}c (score {o.Score:0}, target {o.TargetId}, min worth {o.MinWorth}, hours {o.Hours}, far {o.Far:0}{(o.HasAt ? " real" : "")})");
        if (take) Accept(world, new AcceptOffer(clerk, info.Site, o.Slot, tab == Tab.Faction, Squad: squad,
            Chosen: squad ? Access.YoursStanding(world, at, PartyReach) : null) { Tick = world.Tick }, test: true);   // (test channel: no membership needed)
    }

    /// <summary>Replaces the offers not taken yet, for a little rep.</summary>
    void Reroll(World world, CharacterId clerk)
    {
        if (ClerkInReach(world, clerk) is not { } info) return;
        var board = BoardFor(world, info);
        if (board.Offers.Concat(board.FactionOffers).All(o => o.Taken))
        {
            RadiantQuestsMod.Toast("Nothing left on this board to replace. New work comes when the board refreshes.");
            return;
        }
        int cost = RerollCost(Rank);
        if (!SpendRep(cost))
        {
            RadiantQuestsMod.Toast($"New quests cost {cost} rep to spend, and you have {_s.Balance}.");
            return;
        }
        board.Rerolls++;
        var takenGeneral = board.Offers.Where(o => o.Taken).ToList();
        var takenFaction = board.FactionOffers.Where(o => o.Taken).ToList();
        Fill(world, board, new Vector2(info.Position.X, info.Position.Z));
        // The taken ones stay (as taken), so a cleared rank stays cleared.
        board.Offers.InsertRange(0, takenGeneral);
        board.FactionOffers.InsertRange(0, takenFaction);
        for (int i = 0; i < board.Offers.Count; i++) board.Offers[i].Slot = i;
        for (int i = 0; i < board.FactionOffers.Count; i++) board.FactionOffers[i].Slot = i;
        RadiantQuestsMod.Toast($"The clerk puts up new work. -{cost} rep.");
        _dirty = true;
    }

    /// <summary>A guild hall's or outpost's board (General work only); every other is a faction representative's (that faction's work only).</summary>
    static bool HallBoard(Board board) => board.GiverFaction == Halls.HallsPhase.FactionId;

    /// <summary>Makes the board's offers for the tab its contact shows (replacing the untaken ones).</summary>
    void Fill(World world, Board board, Vector2 at)
    {
        using var timedFill = Perf.Time("board fill");
        var dice = new Dice(world.Seed ^ Rng.Mix((ulong)board.Day * 0x9E3779B97F4A7C15UL) ^ Rng.Mix((ulong)(board.Site + 1) * 0xC2B2AE3D27D4EB4FUL)
            ^ Rng.Mix((ulong)board.Rerolls + 0x51));
        var survey = Survey.Of(world, Access, Cat, at, _set.TargetRange);
        int giver = _data.FactionIndex(board.GiverFaction);
        // One quest is never on both tabs (his rule): a quest that fits both goes to one by a roll (General 60%, Faction 40%), and the tabs
        // share what is used, so nothing is ever on the board twice.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in board.Offers.Concat(board.FactionOffers).Where(o => o.Taken)) used.Add(KeyOf(o));
        var allGroups = _set.DangerShare > 0 ? Access.Groups(world) : [];
        // Only the tab its contact shows (audit H9; halls only since 0.24): a guild hall's board is General work only, a faction
        // representative's board that faction's work only (its war work, and the general kinds as its own: below). Both tabs were made
        // and shared quests split 60/40, so 40-60% of them landed on a tab nobody could see.
        bool hall = HallBoard(board);
        bool faction = !hall && giver >= 0 && _set.FactionQuests;
        _boardSite = board.Site;
        var generalPools = hall ? Pools(world, survey, Tab.General, giver, board.GiverFaction, dice, allGroups, board.Site) : null;
        var factionPools = faction ? Pools(world, survey, Tab.Faction, giver, board.GiverFaction, dice, allGroups, board.Site) : null;
        // Hall or factions (his design, 2026-12-08; GuildSystem.Share.cs): a job both a hall and nearby reps could offer rolls its home once
        // a period, the same on every board: the hall, or every rep board that can offer it (bounty-weighted). A faction's own war enemies
        // never reach a hall, so they always stay with the reps.
        var rolled = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool Factions(Offer o) => rolled.TryGetValue(KeyOf(o), out bool v) ? v : rolled[KeyOf(o)] = ToFactions(world, o, board.Day, survey.At);
        if (generalPools is not null)
        {
            int moved = 0;
            foreach (var pool in generalPools) moved += pool.RemoveAll(c => Factions(c.Offer));
            RadiantQuestsMod.Detail($"board for {TownName(board.Site)}: {moved} shared jobs went to the factions today");
        }
        if (factionPools is not null)
        {
            // The rep's work: its war work, plus the general kinds as its own (his rule: faction standing grows without a war) - but a job a
            // hall could offer too only when the roll gave it to the factions.
            var general = Pools(world, survey, Tab.General, giver, board.GiverFaction, dice, allGroups, board.Site);
            for (int r = 0; r < factionPools.Length; r++)
            {
                factionPools[r].RemoveAll(c => HallWork(c.Offer) && !Factions(c.Offer));
                var have = new HashSet<string>(factionPools[r].Select(c => KeyOf(c.Offer)), StringComparer.Ordinal);
                factionPools[r].AddRange(general[r].Where(c => (!HallWork(c.Offer) || Factions(c.Offer)) && have.Add(KeyOf(c.Offer))));
            }
        }
        var notGeneral = new HashSet<string>(StringComparer.Ordinal);
        var notFaction = new HashSet<string>(StringComparer.Ordinal);
        if (factionPools is not null && generalPools is not null)
        {
            var inFaction = new HashSet<string>(factionPools.SelectMany(p => p).Select(c => KeyOf(c.Offer)), StringComparer.Ordinal);
            foreach (var key in generalPools.SelectMany(p => p).Select(c => KeyOf(c.Offer)).Where(inFaction.Contains).Distinct().OrderBy(k => k, StringComparer.Ordinal))
                (dice.Chance(GeneralShare) ? notFaction : notGeneral).Add(key);
        }
        var brought = new int[Ranks.Top + 1];   // brought-in (spawned) offers per rank on this board, both tabs
        // Yesterday's jobs on this board (a reroll the same day looks at the day before, as the first board did).
        var memory = _s.Shown.GetValueOrDefault(board.Site);
        var yesterday = new HashSet<string>(memory is null ? [] : memory.Day == board.Day ? memory.PrevKeys : memory.Day == board.Day - 1 ? memory.Keys : [],
            StringComparer.Ordinal);
        board.FactionOffers = factionPools is not null
            ? MakeTab(world, survey, Tab.Faction, giver, board.GiverFaction, RankWith(board.GiverFaction), dice, used, factionPools, notFaction, brought, yesterday)
            : [];
        board.Offers = generalPools is not null
            ? MakeTab(world, survey, Tab.General, giver, board.GiverFaction, Rank, dice, used, generalPools, notGeneral, brought, yesterday)
            : [];
        // Remember today's jobs (and keep the day before's for a reroll today).
        var today = board.Offers.Concat(board.FactionOffers).Select(KeyOf).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (memory is { } m && m.Day == board.Day) m.Keys = today;
        else _s.Shown[board.Site] = new ShownBoard { Day = board.Day, Keys = today, PrevKeys = memory?.Day == board.Day - 1 ? memory.Keys : [] };
        RadiantQuestsMod.Detail($"board for {TownName(board.Site)} (period {board.Day}, reroll {board.Rerolls}): {survey.Groups.Count} groups near, "
            + $"{survey.Regions.Count} regions | " + string.Join("; ", board.Offers.Select(o => $"{Ranks.Name(o.Rank)} {o.Describe()}"
                + $" [score {o.Score:0}{(o.Far > 0 ? $", far {o.Far:0}{(o.HasAt ? " real" : "")}" : "")}{(Math.Abs(o.Age - 1) > 0.01 ? $", mean age {o.Age:0.00}" : "")}]"))
            + " | faction: " + string.Join("; ", board.FactionOffers.Select(o => $"{Ranks.Name(o.Rank)} {o.Describe()}")));
    }

    /// <summary>
    /// Test channel (his request, 2026-11-29: keep an eye on quest variety): the clerk's town's board made for <paramref name="days"/> days ahead
    /// (none kept), then per tab and rank: offers a board, the kinds, how many different targets, the most repeated ones, the difficulty bands.
    /// </summary>
    void TestVarietySurvey(World world, CharacterId clerk, int days)
    {
        if (!_clerks.TryGetValue(clerk, out var info)) { RadiantQuestsMod.Log("variety: no such clerk"); return; }
        long period = Period(world);
        var all = new List<(string Tab, Offer O)>();
        var kept = _s.Shown.TryGetValue(info.Site, out var realMemory) ? realMemory : null;   // (the survey's made-up days are not kept)
        for (int k = 0; k < Math.Clamp(days, 1, 60); k++)
        {
            var b = new Board { Site = info.Site, Day = period + 1000 + k, GiverFaction = info.Faction };
            Fill(world, b, new Vector2(info.Position.X, info.Position.Z));
            all.AddRange(b.Offers.Select(o => ("General", o)));
            all.AddRange(b.FactionOffers.Select(o => ("Faction", o)));
        }
        if (kept is null) _s.Shown.Remove(info.Site); else _s.Shown[info.Site] = kept;
        RadiantQuestsMod.Log($"variety at {info.TownName} ({info.FactionName}), {days} boards, your rank {Ranks.Name(Rank)}:");
        foreach (var tab in new[] { "General", "Faction" })
            for (int r = 0; r <= Ranks.Top; r++)
            {
                var os = all.Where(a => a.Tab == tab && a.O.Rank == r).Select(a => a.O).ToList();
                if (os.Count == 0) continue;
                string kinds = string.Join(", ", os.GroupBy(o => o.Kind).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));
                var targets = os.GroupBy(o => o.Kind + ":" + o.TargetName).OrderByDescending(g => g.Count()).ToList();
                string top = string.Join(", ", targets.Take(5).Select(g => $"{g.Key} x{g.Count()}"));
                string bands = string.Join(", ", os.GroupBy(o => Difficulty.Band(o.Score, o.Rank)).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
                RadiantQuestsMod.Log($"variety {tab} {Ranks.Name(r)}: {os.Count / (double)Math.Max(1, days):0.0} a board; kinds: {kinds}; "
                    + $"{targets.Count} different of {os.Count}; most: {top}; bands: {bands}");
            }
    }

    /// <summary>The site of the board being made (for the fallbacks that build their own context).</summary>
    int _boardSite = -1;

    /// <summary>A quest that fits both tabs goes to the General tab this often (else the Faction tab).</summary>
    const double GeneralShare = 0.6;

    /// <summary>Every quest type's candidates for <paramref name="tab"/>, by rank (after the area's danger, which may lift one a rank).</summary>
    List<Candidate>[] Pools(World world, Survey survey, Tab tab, int giver, string giverId, Dice dice, IReadOnlyList<GroupInfo> allGroups, int site = -1)
    {
        var ctx = new BoardContext(world, this, survey, tab, giver, giverId, dice, site);
        var byRank = new List<Candidate>[Ranks.Top + 1];
        for (int b = 0; b <= Ranks.Top; b++) byRank[b] = [];
        foreach (var type in QuestTypes.All.Where(t => t.Offered(_set, tab)))
            for (int b = 0; b <= Ranks.Top; b++)
            {
                try
                {
                    using var timedKind = Perf.Time("offers " + type.Kind);
                    foreach (var c in type.Candidates(ctx, b)) byRank[WithDanger(c.Offer, allGroups)].Add(c);
                }
                catch (Exception e) { RadiantQuestsMod.Log($"{type.Kind} offers skipped: {e.GetType().Name}: {e.Message}"); }
            }
        return byRank;
    }

    List<Offer> MakeTab(World world, Survey survey, Tab tab, int giver, string giverId, int myRank, Dice dice, HashSet<string> used,
        List<Candidate>[] pools, HashSet<string> banned, int[] brought, HashSet<string>? yesterday = null)
    {
        var offers = new List<Offer>();
        var byRank = pools.Select(p => p.Where(c => !banned.Contains(KeyOf(c.Offer))).ToList()).ToArray();
        // A faction's own work starts at the rank it opens at (his rule, 2026-11-24: C; E and D work is the guild's General work).
        int floor = tab == Tab.Faction ? Math.Clamp(_set.FactionFromRank, 0, Ranks.Top) : 0;
        for (int b = 0; b < floor; b++) byRank[b] = [];
        // Each rank (his rules, 2026-11-23): a cap of 5..7 (setting). Every target really around ALWAYS goes up first, to the cap. Then the
        // slots left may get new kinds of enemy brought in (spawned at accept; local kinds, each now and then one from outside the region:
        // setting), each slot by its own roll. A high rank you have reached with nothing real around gets brought-in work only rarely (A
        // under 50%, S under 20%, SS under 10%), so strong quests stay rare.
        for (int b = 0; b <= Ranks.Top; b++)
        {
            int most = Math.Max(1, _set.MostPerRank);
            int cap = dice.Int(Math.Min(5, most), most);
            // Item work is never "real things around" (his rule, 2026-11-24): it competes for the slots by a roll, fight or item, each slot.
            var items = byRank[b].Where(c => IsItemKind(c.Offer.Kind)).ToList();
            var present = byRank[b].Where(c => c.Present && !IsItemKind(c.Offer.Kind)).ToList();
            var local = byRank[b].Where(c => !c.Present && !c.Offer.Stray && !IsItemKind(c.Offer.Kind)).ToList();
            var stray = byRank[b].Where(c => c.Offer.Stray && !IsItemKind(c.Offer.Kind)).ToList();
            int have = offers.Count(o => o.Rank == b), itemsUp = 0;
            // More real jobs than slots (his rule, 2026-12-09): one that was up yesterday may make way for another real job of this rank. Never
            // when the rank has no other real job, so a lone real target stays while it lives.
            if (yesterday is { Count: > 0 } && present.Count > cap - have)
                foreach (var c in present.Where(c => yesterday.Contains(KeyOf(c.Offer))).OrderBy(c => KeyOf(c.Offer), StringComparer.Ordinal).ToList())
                    if (present.Count > cap - have && dice.Chance(SwapChance)) present.Remove(c);
            // Real fights around: each slot rolls fight or item work (real fights weigh RealFightWeight to 1); a fight while real ones last.
            if (present.Count > 0)
                while (have < cap)
                {
                    bool item = items.Count > 0 && dice.Chance(1.0 / (1 + RealFightWeight));
                    if (item && Pick(items, used, offers, dice)) { have++; itemsUp++; continue; }
                    if (!Pick(present, used, offers, dice)) break;
                    have++;
                }
            // After the real ones: each slot left up to the cap rolls to bring a new kind in (60% at or below your rank, 40% one above, 15%
            // higher). A rank with nothing real: above yours, rarely one or two (BoardCount); at yours, only by the high-rank odds.
            // At ranks you have reached, a minimum (E and D 3, C 2, B 1) is filled with brought-in work if the real ones fall short; the
            // slots above it roll (60% at or below your rank, 40% one above, 15% higher). A rank with nothing real: above yours, rarely one
            // or two (BoardCount); at yours (A and up), only by the high-rank odds. Brought-in A, S and SS work is capped per board (3, 2, 1).
            // A slot that passes then rolls fight or item work (even); a slot that fails its roll still becomes item work now and then
            // (ItemFallback), else it stays empty (his rule: a quiet place may have gaps).
            int must = b <= myRank ? Math.Max(0, MinimumAt(b) - have) : 0;
            int bring = must, failed = 0;
            if (have == 0 && b > myRank) bring = BoardCount(dice, b, myRank);
            else if (have > 0 || must > 0 || dice.Chance(EmptyRankChance(b, myRank)))
                for (int slot = have + must; slot < cap; slot++)
                    if (dice.Chance(BringChance(b, myRank))) bring++;
                    else failed++;
            int before = have, fights = 0;
            for (int i = 0; i < bring && have < cap; i++)
            {
                bool item = items.Count > 0 && dice.Chance(0.5);
                if (item && Pick(items, used, offers, dice)) { have++; itemsUp++; continue; }
                if (brought[b] + fights >= BroughtCap(b))
                {
                    if (!item && Pick(items, used, offers, dice)) { have++; itemsUp++; }
                    continue;
                }
                // The roll within the roll: now and then the new kind comes from outside the region.
                var pool = stray.Count > 0 && dice.Chance(_set.StrayChance) ? stray : local;
                if (Pick(pool, used, offers, dice) || Pick(pool == stray ? local : stray, used, offers, dice)) { have++; fights++; continue; }
                if (!item && Pick(items, used, offers, dice)) { have++; itemsUp++; continue; }
                break;
            }
            for (int i = 0; i < failed && have < cap; i++)
                if (items.Count > 0 && dice.Chance(ItemFallback) && Pick(items, used, offers, dice)) { have++; itemsUp++; }
            brought[b] += fights;
            RadiantQuestsMod.Detail($"{tab} {Ranks.Name(b)} (you {Ranks.Name(myRank)}): cap {cap}, real {present.Count} -> {before} up, "
                + $"brought in {fights}, item work {itemsUp} (minimum {must}, local {local.Count}, other regions {stray.Count}, item kinds {items.Count})");
        }
        // Always something you can take at your own rank, when anything around (or local) can make it.
        int own = Math.Clamp(myRank, floor, Ranks.Top);
        if (!offers.Any(o => o.Rank == own)) Pick([.. byRank[own].Where(c => !c.Offer.Stray)], used, offers, dice);
        // If nothing makes one at your rank either, the nearest rank below that can (always takeable, full pay) stands in.
        if (!offers.Any(o => o.Rank <= own))
            for (int b = own - 1; b >= floor; b--)
                if (Pick([.. byRank[b].Where(c => !c.Offer.Stray)], used, offers, dice)) break;
        // A Faction tab whose town's enemies around are all too strong for you: the town also wants its pests and outlaws dealt with, so the
        // General kinds of work (at your rank or below) are posted as its own work.
        if (tab == Tab.Faction && !offers.Any(o => o.Rank <= own))
        {
            var local = new BoardContext(world, this, survey, Tab.General, giver, giverId, dice, _boardSite);
            var generalTypes = QuestTypes.All.Where(t => t.Offered(_set, Tab.General)).ToList();
            for (int b = own; b >= floor; b--)
            {
                var pool = new List<Candidate>();
                foreach (var type in generalTypes)
                {
                    try { using var timedKind = Perf.Time("offers " + type.Kind); pool.AddRange(type.Candidates(local, b)); }
                    catch (Exception e) { RadiantQuestsMod.Log($"{type.Kind} offers skipped: {e.GetType().Name}: {e.Message}"); }
                }
                if (Pick([.. pool.Where(c => !c.Offer.Stray)], used, offers, dice)) break;
            }
        }

        foreach (var o in offers)
        {
            // The pay follows how hard it is within its rank (his rule, 2026-11-23: a very easy quest pays far less than a very hard one),
            // with a small spread so two alike quests don't pay the same.
            // The spread never leaves the rank's range, so a higher rank always pays more (his rule).
            (o.Cats, o.Rep) = Difficulty.Pay(o.Score, o.Rank, dice.Double(), dice.Double());
            // Big missions are turning points (his report, 2026-11-30: the pay was far too low): double cats, rep x1.5.
            if (o.Kind == RaidQuest.KindId) { o.Cats = (long)Math.Round(o.Cats * RaidQuest.CatsPremium / 10) * 10; o.Rep = (int)Math.Round(o.Rep * RaidQuest.RepPremium);
                if (o.Outmatched) o.Cats = (long)Math.Round(o.Cats * RaidQuest.OutmatchedPremium / 10) * 10; }
            o.Relation = tab == Tab.Faction ? Ranks.Relation(o.Rank, Difficulty.Within(o.Score)) : 0;
            // A quest against a faction that isn't hostile to you yet starts a war with it: labelled, and pays more. Bandits and outlaws
            // attack on sight whatever their recorded relation says, so they never count.
            if (o.Kind != Catalog.Hunt && o.Kind != RaidQuest.KindId && !Cat.Bandits.Contains(o.TargetId) && !Cat.IsOutlaw(o.TargetId)
                && _data.FactionIndex(o.TargetId) is var f && f >= 0 && !Access.Hostile(f, _data.PlayerFaction))
            {
                o.StartsWar = true;
                o.Cats = (long)Math.Round(o.Cats * (1 + _set.WarBonus) / 10) * 10;
            }
            // How far out (his rules, 2026-12-02): a real group where it is; targets brought in at a distance rolled now, close to random
            // across the quest area (not the nearest spot: nearly everything was "just outside town"). Further pays a little more (at most
            // +15% at the quest area's edge).
            SetFar(o, survey, dice);
        }
        offers = [.. offers.OrderBy(o => o.Rank)];
        for (int i = 0; i < offers.Count; i++) offers[i].Slot = i;
        return offers;
    }

    /// <summary>
    /// Area danger (his idea #9, his rules 2026-11-23): what ELSE that would attack you is close to the offer's place makes it harder. Only
    /// things hostile to you now count (groups whose faction is hostile to yours: animals that attack on sight included, grazers and neutral or
    /// friendly people never), within a small reach (the camp reach), and never the quest's own targets: roaming groups standing there and
    /// camps and nests. A share of their strength (setting, 1/4) is added to the quest's score; the rank rises at most one step, so a big
    /// group passing at the moment the board is made can't push a quest far. Any quest type gets this by saying where its targets are.
    /// Returns the rank.
    /// </summary>
    int WithDanger(Offer o, IReadOnlyList<GroupInfo> groups)
    {
        if (!o.HasAt || _set.DangerShare <= 0 || o.Rank >= Ranks.Top || _data.PlayerFaction < 0) return o.Rank;
        var at = new Vector2(o.AtX, o.AtZ);
        double danger = 0;
        // The quest's own camp (a camp to clear, or the camp a stolen item lies in) is the job itself, not extra danger: neither the camp
        // nor its own people count (audit M15: a Recover offer counted its own camp, +25% and a possible rank raise).
        int ownSite = o.Kind == LairQuest.KindId ? (int)o.PlatoonKey : o.Kind == ItemQuestKinds.Recover ? o.DestSite : -1;
        string? ownPeople = ownSite >= 0 && Access.Site(ownSite) is { } os && Cat.Lairs.TryGetValue(os.TownId, out var ol) ? ol.Owner : null;
        foreach (var g in groups)
        {
            // (A camp's own people are its camp's danger, counted below as the camp: not twice - audit M6.)
            if (g.Pinned || g.Standing <= 0 || Vector2.Distance(g.At, at) > DangerReach || !Access.Hostile(g.Faction, _data.PlayerFaction)) continue;
            if (IsOwnTarget(o, g)) continue;
            if (ownPeople is not null && g.FactionId == ownPeople) continue;
            danger += Catalog.Fight(GroupUnit(g), g.Standing);
        }
        foreach (var site in Access.SitesNear(at, DangerReach))
            if (site.Index != ownSite && Cat.Lairs.TryGetValue(site.TownId, out var lair) && HostileCamp(lair))
                danger += lair.Score;
        double score = o.Score + _set.DangerShare * danger;
        int rank = Math.Min(o.Rank + 1, Math.Min(Ranks.Top, Difficulty.RankOf(score)));
        if (rank > o.Rank)
        {
            RadiantQuestsMod.Detail($"dangerous area: {o.Describe()} {Ranks.Name(o.Rank)} -> {Ranks.Name(rank)} (danger {danger:0}, score {o.Score:0} -> {score:0})");
            o.Rank = rank;
            o.Dangerous = true;
        }
        o.Score = score;
        return o.Rank;
    }

    /// <summary>A group the quest itself is about (its group, or one of its kind of target): not extra danger.</summary>
    bool IsOwnTarget(Offer o, GroupInfo g)
    {
        if (o.Group || o.Kind == GroupQuest.KindId)
            return (o.PlatoonKey != 0 && g.Key == o.PlatoonKey) || (g.FactionId is { } f && Cat.Head(f) == o.TargetId)
                || Survey.KeysOf(Cat, g).Contains(Survey.Key(Catalog.Hunt, o.TargetId));
        if (o.Kind == Catalog.Hunt) return Survey.KeysOf(Cat, g).Contains(Survey.Key(Catalog.Hunt, o.TargetId));
        if (o.Kind == Catalog.Cull) return g.FactionId is { } f2 && Cat.Head(f2) == o.TargetId;
        return false;
    }

    /// <summary>A roaming group's fighter strength: its animals' (the strongest race in it), else its faction's typical fighter.</summary>
    double GroupUnit(GroupInfo g)
    {
        double unit = 0;
        if (Cat.TemplateRaces.TryGetValue(g.TemplateId, out var races))
            foreach (var r in races)
                if (Cat.FindTarget(Catalog.Hunt, r) is { Kind: Catalog.Hunt } h) unit = Math.Max(unit, h.Unit);
        if (unit <= 0 && g.FactionId is { } f) unit = Cat.UnitOf.GetValueOrDefault(Cat.Head(f), 0);
        return unit;
    }

    /// <summary>How near a group or camp must be to a quest's place to make it dangerous (the camp reach).</summary>
    const float DangerReach = 1500;

    /// <summary>The nearest a brought-in target's rolled distance may be, and the most the travel bonus gives (at the quest area's edge).</summary>
    const float MinFar = 3000;
    const double TravelBonus = 0.15;

    /// <summary>A fight offer's distance (a real group's, or rolled for targets brought in) and its travel bonus on the pay.</summary>
    void SetFar(Offer o, Survey survey, Dice dice)
    {
        if (!FightKind(o.Kind)) return;
        float range = Math.Max(1000, _set.TargetRange);
        o.Far = o.HasAt ? Vector2.Distance(new Vector2(o.AtX, o.AtZ), survey.At) : (float)(MinFar + dice.Double() * Math.Max(0, range - MinFar));
        double bonus = 1 + TravelBonus * Math.Clamp(o.Far / range, 0, 1);
        o.Cats = (long)Math.Round(o.Cats * bonus / 10) * 10;
        o.Rep = (int)Math.Round(o.Rep * bonus);
    }

    /// <summary>The quests whose targets are groups out in the world (hunts, culls, wipe-outs, captures).</summary>
    static bool FightKind(string kind) => kind is Catalog.Hunt or Catalog.Cull or GroupQuest.KindId or CaptureQuest.KindId;

    /// <summary>A camp that would fight you: a wild nest, an outlaw camp, or one of a faction hostile to you.</summary>
    bool HostileCamp(Lair lair) => lair.Owner is null || Cat.Bandits.Contains(lair.Owner)
        || (_data.FactionIndex(lair.Owner) is var f && f >= 0 && Access.Hostile(f, _data.PlayerFaction));

    /// <summary>The fewest quests a rank you have reached shows (his numbers): E and D 3, C 2, B 1, higher none (they stay rare).</summary>
    static int MinimumAt(int b) => b switch { 0 or 1 => 3, 2 => 2, 3 => 1, _ => 0 };

    /// <summary>The most brought-in (spawned) quests one board may hold at a rank (his numbers): A 3, S 2, SS 1. Real ones never count.</summary>
    static int BroughtCap(int b) => b switch { 4 => 3, 5 => 2, 6 => 1, _ => int.MaxValue };

    /// <summary>The chance a rank that has work from what is around also gets one new kind brought in.</summary>
    static double BringChance(int b, int rank) => b <= rank ? 0.6 : b == rank + 1 ? 0.4 : 0.15;

    /// <summary>
    /// A rank with nothing real around: the chance it gets brought-in quests at all, for a rank you have reached (his rule, 2026-11-23): strong
    /// enemies are rare, so A under 50%, S under 20%, SS under 10%. Lower ranks always do; ranks above yours keep their own rarity (BoardCount).
    /// </summary>
    static double EmptyRankChance(int b, int rank) => b > rank ? 1 : b switch { 4 => 0.45, 5 => 0.18, 6 => 0.09, _ => 1 };

    /// <summary>Adds one candidate whose target isn't on this rank of the board yet (weighted). False when there is none.</summary>
    static bool Pick(List<Candidate> pool, HashSet<string> used, List<Offer> offers, Dice dice)
    {
        if (pool.Count == 0) return false;
        // At most one loner per tab (his rule, 2026-11-23).
        bool lonerUp = offers.Any(IsLoner);
        // One brought-in fight per enemy per rank (his report, 2026-11-24: "Defeat 2 Cannibals", "Wipe out a group of 3 Cannibals" and a
        // Cannibal Loner all at E): an enemy that already has a job at a rank gets no brought-in one there. Real groups are exempt (two
        // different real groups of one enemy are fine, his rule 2026-11-23).
        var from = pool.Where(c => !used.Contains(KeyOf(c.Offer)) && !(c.Offer.PlatoonKey != 0 && used.Contains(GroupKeyOf(c.Offer)))
            && !(lonerUp && IsLoner(c.Offer))
            && !(c.Offer.PlatoonKey == 0 && FightKeyOf(c.Offer) is { } fight && used.Contains(fight))).ToList();
        // Each kind of quest gets a fair turn (a town with thirty kinds of animal around still shows its camps and groups): a kind first,
        // evenly among those with something to offer, then one of its offers by weight.
        // Item work is one family of kinds (supply, gear, find, courier, recover) sharing about a third of the turns, so its five kinds don't
        // crowd out the fights.
        if (from.Any(c => IsItemKind(c.Offer.Kind)) && from.Any(c => !IsItemKind(c.Offer.Kind)))
        {
            bool items = dice.Chance(ItemShare);
            from = [.. from.Where(c => IsItemKind(c.Offer.Kind) == items)];
        }
        var kinds = from.Select(c => c.Offer.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (kinds.Count == 0) return false;
        // (Courier work weighs more among the item kinds: his call, 2026-11-29, a setting.)
        int ki = dice.Weighted([.. kinds.Select(k => k == ItemQuestKinds.Courier ? Math.Max(0, RadiantQuestsMod.Settings.CourierWeight) : 1.0)]);
        if (ki < 0) return false;
        string kind = kinds[ki];
        var within = from.Where(c => c.Offer.Kind == kind).ToList();
        int i = dice.Weighted([.. within.Select(c => c.Weight)]);
        if (i < 0) return false;
        var o = within[i].Offer;
        used.Add(KeyOf(o));
        if (o.PlatoonKey != 0) used.Add(GroupKeyOf(o));
        if (FightKeyOf(o) is { } fightKey) used.Add(fightKey);
        offers.Add(Clone(o));
        return true;
    }

    /// <summary>The chance a real job up yesterday makes way for another real job of its rank that didn't fit (his rule, 2026-12-09).</summary>
    const double SwapChance = 0.5;

    /// <summary>The share of the board's turns item work gets when fights are on offer too.</summary>
    const double ItemShare = 0.33;

    /// <summary>
    /// The board's fight and item mix (his rule, 2026-11-24: variety, nothing locked; settings since 0.10.5): with real fights around, a slot
    /// is a fight this many times to one item; a slot whose bring-in roll failed becomes item work at this chance (else it stays empty).
    /// </summary>
    static double RealFightWeight => Math.Max(0, RadiantQuestsMod.Settings.RealFightWeight);

    static double ItemFallback => Math.Clamp(RadiantQuestsMod.Settings.ItemFallback, 0, 1);

    static bool IsItemKind(string kind) => kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find or ItemQuestKinds.Courier
        or ItemQuestKinds.Recover;

    /// <summary>The enemy and rank of a fight (hunt, defeat, wipe-out, loner alike), or null for other work.</summary>
    static string? FightKeyOf(Offer o) => o.Kind is Catalog.Hunt or Catalog.Cull or GroupQuest.KindId ? $"fight:{o.Rank}:{o.TargetId}" : null;

    /// <summary>A "Defeat a ... Loner" offer: one person alone.</summary>
    static bool IsLoner(Offer o) => o.Kind == Catalog.Cull && o.Need == 1 && o.GroupSize == 1;

    /// <summary>The real group or camp an offer is about: one group is never the subject of two quests on a board (a hunt and a wipe-out).</summary>
    static string GroupKeyOf(Offer o) => (o.Kind == LairQuest.KindId ? "camp:" : "group:") + o.PlatoonKey;

    /// <summary>
    /// What makes two offers the SAME quest (his rules, 2026-11-23): never twice on a board, within a tab or across both tabs. A quest on one
    /// specific group or camp is that group or camp (two "Wipe out" quests on different Dust Bandit groups are fine); any other quest is its
    /// kind and target at its rank (Defeat Starving Bandits at E once; at E and at D is fine). New quest types get this for free.
    /// </summary>
    static string KeyOf(Offer o) => (o.Group || o.Kind == GroupQuest.KindId) && o.PlatoonKey != 0 ? "group:" + o.PlatoonKey
        : o.Kind is LairQuest.KindId or RaidQuest.KindId ? "camp:" + o.PlatoonKey
        : o.Rank + ":" + o.Kind + ":" + o.TargetId;

    static Offer Clone(Offer o) => new()
    {
        Kind = o.Kind, TargetId = o.TargetId, TargetName = o.TargetName, Rank = o.Rank, Need = o.Need, Group = o.Group, GroupSize = o.GroupSize,
        PlatoonKey = o.PlatoonKey, Score = o.Score, Stray = o.Stray, HasAt = o.HasAt, AtX = o.AtX, AtZ = o.AtZ, Dangerous = o.Dangerous,
        Age = o.Age, Strays = o.Strays, DestSite = o.DestSite, Recipient = o.Recipient, RecipientTemplate = o.RecipientTemplate, Carrier = o.Carrier, MinWorth = o.MinWorth, Hours = o.Hours, Trial = o.Trial, Note = o.Note, Far = o.Far,
        Occupy = o.Occupy, Enemy = o.Enemy, RandomMission = o.RandomMission, Outmatched = o.Outmatched,
    };

    /// <summary>
    /// How many quests a board of rank <paramref name="b"/> gets for someone of <paramref name="rank"/>: E and D always 2-4 (up to 5 while you are
    /// E or D); a rank below yours 1-3; your own almost always 1-2; one above sometimes; higher ones rarely.
    /// </summary>
    static int BoardCount(Dice dice, int b, int rank)
    {
        if (b <= 1) return dice.Int(2, rank <= 1 ? 5 : 4);
        if (b < rank) return dice.Int(1, 3);
        if (b == rank) return dice.Chance(0.9) ? dice.Int(1, 2) : 0;
        if (b == rank + 1) return dice.Chance(0.4) ? 1 : 0;
        return dice.Chance(0.15) ? 1 : 0;
    }

    /// <summary>A faction the giver is hostile to now (its wars and the outlaws), never yours or itself.</summary>
    public bool FactionEnemy(Target t, int giver)
    {
        int f = _data.FactionIndex(t.Id);
        if (f < 0 || f == giver || f == _data.PlayerFaction) return false;
        // Bandit-type factions attack on sight whatever their recorded relation says: the town's enemies too, unless friendly with it.
        if (Cat.Bandits.Contains(t.Id)) return Access.Relation(giver, f) < 0;
        return Access.Hostile(giver, f);
    }

    /// <summary>
    /// A faction General quests may ask to cull: not a guild faction, hostile to the giver and to at least three in four guild factions (or marked
    /// as bandits and not friendly with the giver), so bandits and cannibals qualify but a faction you are only at war with does not.
    /// </summary>
    public bool GeneralCull(Target t, int giver)
    {
        int f = _data.FactionIndex(t.Id);
        if (f < 0 || f == _data.PlayerFaction || Array.BinarySearch(_guildFactions, f) >= 0) return false;
        if (Cat.Bandits.Contains(t.Id)) return giver < 0 || Access.Relation(giver, f) < 0;
        if (giver >= 0 && !Access.Hostile(giver, f)) return false;
        if (_guildFactions.Length == 0) return true;
        int hostile = _guildFactions.Count(g => Access.Hostile(g, f));
        return hostile * 4 >= _guildFactions.Length * 3;
    }
}
