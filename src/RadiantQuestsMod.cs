// Radiant Quests for Meitou. GPLv3 or later.
// Repeatable guild quests: talk to a Guild Clerk at a guild hall or outpost, take a quest of your rank, do it,
// hand it in for cats and guild rep. Guild rep sets your rank (D to S) and is spent at the rep store (a later step).
using System.Collections.Concurrent;
using Meitou.Modding;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed class RadiantQuestsMod : IMod, IModDataPhase
{
    /// <summary>The data phase: the guild halls are placed from the player's own world and mod list (Halls\HallsPhase).</summary>
    public void EditData(ModDataContext context) => Halls.HallsPhase.Run(context);

    /// <summary>The late data pass: the guild hall map, sold wherever the game's own maps are (Halls\HallMap).</summary>
    public void EditLateData(ModDataContext context) => Halls.HallMap.Run(context);

    static ModContext? s_ctx;

    /// <summary>The player's settings (the page writes them; the world copies what it needs each tick).</summary>
    public static GuildSettings Settings { get; } = new();

    /// <summary>The journal's key action (GuildUi.ApplyJournalKey rebinds it from the settings).</summary>
    internal static Meitou.Game.Host.Input.ModKeyAction? JournalKey { get; private set; }

    /// <summary>The quest targets read from the game data at start (every faction, animal and squad of the load order).</summary>
    public static Catalog Catalog { get; private set; } = Catalog.Empty;

    /// <summary>Every item of the load order as item quests see it (read at start from the game data).</summary>
    public static ItemCatalog Items { get; private set; } = ItemCatalog.Empty;

    public static ModContext? Context => s_ctx;

    public void Initialize(ModContext c)
    {
        s_ctx = c;
        c.AddSettings(Settings);

        var overrides = Overrides.Load(c.Folder, Log);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // (Odd modded data must never stop the whole mod from starting - audit H4: without the catalog no fight work is offered, and the
        // log says why.)
        try { Catalog = Catalog.Build(c.Data, Log, overrides); }
        catch (Exception e) { LogException("building the quest catalog (fight quests are off this session)", e); }
        long fightMs = sw.ElapsedMilliseconds;
        // Items: the shared base of every item quest (supply, courier, recover, rare finds) and of item rewards. A failure leaves item quests
        // off and the fighting quests running.
        try { Items = ItemCatalog.Build(c.Data, Log, overrides); }
        catch (Exception e) { Log($"items: catalog failed, item quests off: {e.GetType().Name}: {e.Message}"); }
        Log($"catalogs built in {sw.ElapsedMilliseconds} ms (fights {fightMs} ms, items {sw.ElapsedMilliseconds - fightMs} ms)");
        if (Settings.Debug) foreach (var note in Items.Checks.Take(40)) Log("check: " + note);
        if (Settings.Debug) foreach (var note in Catalog.Checks) Log("check: " + note);
        Log($"catalog: {Catalog.Hunts.Count} animal kinds to hunt, {Catalog.Culls.Count} groups to cull, {Catalog.GuildFactions.Count} guild factions, {Catalog.Lairs.Count} lairs");

        c.AddSystem("guild", ctx => new GuildSystem(ctx.Data, ctx.Find<Meitou.Simulation.Population.PopulationSystem>()), SystemAnchor.End);
        // The guild's own conversations (GuildSystem.Talk; the tree is in the data file). A code another mod holds would refuse the whole mod,
        // so the codes sit in an unusual range (TalkIds).
        c.AddDialogueCondition(Talk.TalkIds.OfferOpen, GuildSystem.OfferOpen);
        c.AddDialogueCondition(Talk.TalkIds.TookIt, GuildSystem.TookIt);
        c.AddDialogueEffect(Talk.TalkIds.OpenWork, GuildSystem.OpenWork);
        c.AddDialogueEffect(Talk.TalkIds.TakeOffer, GuildSystem.TakeOffer);
        c.AddDialogueCondition(Talk.TalkIds.RankOffered, GuildSystem.RankOffered);
        c.AddDialogueCondition(Talk.TalkIds.RankAllowed, GuildSystem.RankAllowed);
        c.AddDialogueCondition(Talk.TalkIds.TrialDueKind, GuildSystem.TrialDueKind);
        c.AddDialogueCondition(Talk.TalkIds.TrialRunning, GuildSystem.TrialRunningNow);
        c.AddDialogueEffect(Talk.TalkIds.PickRank, GuildSystem.PickRank);
        c.AddDialogueEffect(Talk.TalkIds.TakeTrial, GuildSystem.TakeTrialTalk);
        c.AddDialogueEffect(Talk.TalkIds.GiveUpTrial, GuildSystem.GiveUpTrialTalk);
        c.AddDialogueCondition(Talk.TalkIds.SquadPossible, GuildSystem.SquadPossible);
        c.AddDialogueEffect(Talk.TalkIds.PickOffer, GuildSystem.PickOffer);
        c.AddDialogueEffect(Talk.TalkIds.TakeChosen, GuildSystem.TakeChosen);
        c.AddDialogueEffect(Talk.TalkIds.PartyPick, GuildSystem.PartyPick);
        c.AddDialogueCondition(Talk.TalkIds.UsualHere, GuildSystem.UsualHere);
        c.AddDialogueEffect(Talk.TalkIds.TakeUsual, GuildSystem.TakeUsual);
        c.AddDialogueCondition(Talk.TalkIds.GoodsReady, GuildSystem.GoodsReady);
        c.AddDialogueCondition(Talk.TalkIds.WorkDone, GuildSystem.WorkDone);
        c.AddDialogueEffect(Talk.TalkIds.HandInGoods, GuildSystem.HandInGoods);
        c.AddDialogueEffect(Talk.TalkIds.HandInWork, GuildSystem.HandInWork);
        c.AddUi(new GuildUi());
        c.AddFrame(GuildUi.Frame);
        // The quest journal: G by default (free in Meitou's and the mods' keys), rebindable on the Controls page (its row follows the map's) and
        // from the settings' Journal key (GuildUi.ApplyJournalKey).
        JournalKey = c.AddKeyAction("journal", "Guild quest journal", _ => GuildUi.ToggleJournal(), Meitou.Game.Host.Input.Key.G);
        JournalKey.After = Meitou.Game.Host.Input.InputAction.ToggleMap;
        // Testing high-rank work without the grind (his request, 2026-11-24): only while the Debug setting is on.
        c.AddKeyAction("debugrank", "Guild debug: rep to rank SS (Debug on)", _ =>
        {
            if (!Settings.Debug) { Toast("Turn on the Debug setting first (Radiant Quests settings) to use this."); return; }
            Context?.Enqueue(new TestRep(Settings.RankSS + 1000) { Tick = Context.Tick });
        }, Meitou.Game.Host.Input.Key.F10);
        Log("paused commands: on (Meitou's paused step)");
        Log(Notices.Patch(c.Harmony));
        try { Log(ItemTooltips.Find()); }
        catch (Exception e) { Log($"store tooltips: off ({e.GetType().Name}: {e.Message})"); }
        try { Log(ItemPictures.Patch(c.Harmony)); }
        catch (Exception e) { Log($"store pictures: off ({e.GetType().Name}: {e.Message})"); }
        Log("ready: talk to a Guild Clerk at a guild hall or outpost");
    }

    static readonly ConcurrentQueue<string> s_toasts = new();

    /// <summary>Queues a message for the screen (any thread); the interface shows it for a few seconds.</summary>
    /// <summary>While above 0, messages are held in <see cref="Held"/>, not shown (a step that tries several things shows only the one that
    /// worked).</summary>
    public static int Quiet;

    /// <summary>The messages held while <see cref="Quiet"/>.</summary>
    public static readonly List<string> Held = [];

    public static void Toast(string text)
    {
        if (Quiet > 0) { Held.Add(text); if (Settings.Debug || TestChannel.On) Log("message (held): " + text); return; }
        if (s_toasts.Count < 16) s_toasts.Enqueue(text);
        if (Settings.Debug || TestChannel.On) Log("message: " + text);
    }

    /// <summary>The next queued message, or null.</summary>
    public static string? NextToast() => s_toasts.TryDequeue(out var text) ? text : null;

    public static void Log(string line)
    {
        if (s_ctx is { } c) c.Log(line);
        else Console.WriteLine($"mod       radiantquests: {line}");
    }

    public static void Detail(string line)
    {
        if (Settings.Debug || TestChannel.On) Log(line);
    }

    static long s_lastErrorTick = long.MinValue;

    /// <summary>A failure in interface code: logged (at most about once a second) and never passed to the game.</summary>
    public static void LogException(string where, Exception e)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref s_lastErrorTick) < 1000) return;
        Interlocked.Exchange(ref s_lastErrorTick, now);
        string line = $"{where} failed: {e}";
        if (s_ctx is { } c) c.LogError(line);
        else Console.Error.WriteLine($"mod       radiantquests: {line}");
    }
}
