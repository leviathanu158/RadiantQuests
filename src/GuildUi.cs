// Radiant Quests for Meitou. GPLv3 or later.
// The interface: the "Adventurers' Guild" row in a clerk's right-click menu, the guild window, the quest journal, the quest tracker and the
// guild's messages. Everything here runs on the interface's thread and only reads GuildSystem.View; a button queues a command for the world.
//
// Windows (his requests, 2026-11-23/24): the tracker, the guild window and the journal can each be moved (drag the title bar; the tracker by
// its "::" grip), resized (drag the "//" corner grip) and have their text made smaller or larger (A- / A+ step through Kenshi's own four
// standard font sizes). Lists scroll. Backgrounds can be switched off (setting). The layout is the player's own and is kept in
// window-layout.json in the mod's folder (WindowLayout), never in the world or the save.
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed class GuildUi : IUiExtension
{
    public string Id => "radiantquests";

    // What the window shows (interface state only, never the world's).
    static bool s_open;
    static CharacterId s_clerk;
    static int s_site = -1;
    static int s_rankTab;
    static string s_tab = "general";
    /// <summary>The quest journal (key G, or the tracker's title): every quest you hold, with its details, from anywhere.</summary>
    static bool s_journal;
    /// <summary>A clerk your characters were sent walking to (the menu row chosen from afar): its window opens when they arrive.</summary>
    static CharacterId s_walkingTo;
    static long s_walkUntil;

    static readonly List<(string Text, long Until)> s_toasts = [];

    string _close = "", _tab = "", _rank = "", _accept = "", _handIn = "", _abandon = "", _reroll = "", _journal = "", _rumour = "", _hide = "", _pickOpen = "", _pickToggle = "", _pickGive = "", _pickCancel = "", _cellPick = "", _cellOk = "", _cellOn = "", _cellBad = "", _cellMark = "", _cellHit = "", _trial = "", _reward = "",
        _storeBuy = "", _storeReserve = "", _storeCrate = "", _storeMap = "", _rumourRep = "", _extend = "",
        _storeOpen = "", _storeClose = "", _storeTile = "", _tile = "", _tileOn = "", _badge = "", _tip = "";

    /// <summary>The pick window's ticked lines (keys), for the quest it was opened for; a quest id whose window was closed here.</summary>
    static readonly HashSet<string> s_picks = new(StringComparer.Ordinal);
    static int s_pickQuest = -1, s_pickClosed = -1;
    string _move = "", _resize = "", _scale = "", _hint = "", _findRep = "", _findReps = "", _acceptSquad = "", _partyToggle = "", _partyTake = "", _partyCancel = "";
    /// <summary>The town whose representative the clerk pointed you to, and until when (game ticks; was the host clock - audit L13): a gold map marker on them.</summary>
    static int s_repMarkSite = -1;

    /// <summary>The guild hall whose known faction reps are marked on the map (until s_repMarkUntil), or -1.</summary>
    static int s_repMarkHall = -1;

    /// <summary>The store window alone (opened at a guild hall's quartermaster, his rule 2026-12-02: the store isn't in the quest window there).</summary>
    static bool s_storeOnly;

    /// <summary>Whether <paramref name="clerk"/> is a guild hall's secretary (the hall is an outpost of the guild's own faction).</summary>
    static bool AtHall(ClerkInfo? clerk) => clerk?.Faction == Halls.HallsPhase.FactionId;
    /// <summary>Your selected characters and where they stand (each frame): a squad contract's party.</summary>
    static volatile (Meitou.Simulation.CharacterId Id, string Name, Vector2 At)[] s_yours = [];

    /// <summary>Each frame: your characters, their names and places (the squad picker shows those standing by the clerk).</summary>
    /// <summary>The world the interface state belongs to (ModFrame.WorldNumber): a load or new game starts it afresh (audit M22).</summary>
    static int s_world = -1;

    static string? s_journalKey;

    /// <summary>
    /// Binds the journal to the settings' Journal key when that changes (his request 2026-12-21), on the host's thread like the Controls page.
    /// At start the default (G) is left alone, so a key chosen on the Controls page stays; a choice made here is bound once, and Meitou keeps it
    /// with the other keys. Before the game takes the mods' keys Rebind says no: tried again next frame.
    /// </summary>
    static void ApplyJournalKey()
    {
        string want = RadiantQuestsMod.Settings.JournalKey;
        if (want == s_journalKey || RadiantQuestsMod.JournalKey is not { } action) return;
        if (s_journalKey is null && want == "G") { s_journalKey = want; return; }
        if (!Enum.TryParse<Meitou.Game.Host.Input.Key>(want, out var key)) { s_journalKey = want; return; }
        if (action.Keys.Count == 1 && action.Keys[0] == Meitou.Game.Host.Input.Binding.Of(key)) { s_journalKey = want; return; }
        if (action.Rebind(Meitou.Game.Host.Input.Binding.Of(key)))
        {
            s_journalKey = want;
            RadiantQuestsMod.Log($"journal key: {want}");
        }
    }

    internal static void Frame(Meitou.Modding.ModFrame f)
    {
        try
        {
            // (The test channel is read here, every frame: the overlay isn't drawn while a conversation is open, and a test talking to a clerk
            // went deaf there.)
            TestChannel.Poll();
            ApplyJournalKey();
            if (f.WorldNumber != s_world)
            {
                s_world = f.WorldNumber;
                ResetForNewWorld();
            }
            // A talk started from a menu row (audit M21: done here, not in the reply source): a townsperson asked about guild work ends the talk
            // and the answer comes as a message; a clerk walked to ends it and opens the guild window.
            if (f.Snapshot.Conversation is { } conv && GuildSystem.View is { } cv)
            {
                if (s_askingTo == conv.Npc && !cv.Clerks.ContainsKey(conv.Npc))
                {
                    s_askingTo = default;
                    if (Tick <= s_askUntil)
                    {
                        Send(new Meitou.Simulation.Dialogue.EndConversation { Tick = Tick });
                        Send(new AskTownsfolk(conv.Npc) { Tick = Tick });
                    }
                }
                else if (s_walkingTo == conv.Npc && !s_open && cv.Clerks.TryGetValue(conv.Npc, out var walked))
                {
                    s_walkingTo = default;
                    Send(new Meitou.Simulation.Dialogue.EndConversation { Tick = Tick });
                    if (walked.Rep) MeetRep(cv, walked);
                    else OpenAt(walked);
                }
            }
            s_yours = [.. f.Snapshot.Characters.Where(c => c.IsPlayer).Select(c => (c.Id, c.Name, new Vector2(c.Position.X, c.Position.Z)))];
            // New offers for the guild conversation: the reply buttons' texts are asked again.
            if (GuildSystem.View is { } v && v.TalkStamp != s_talkStamp)
            {
                s_talkStamp = v.TalkStamp;
                s_reg?.RefreshText();
            }
            // A goods line in the guild conversation (his decision #1): the guild window with that job's pick window and the inventory.
            if (GuildSystem.View is { } hv2 && hv2.TalkHandInStamp != s_talkHandInStamp)
            {
                bool first = s_talkHandInStamp < 0;
                s_talkHandInStamp = hv2.TalkHandInStamp;
                if (!first && hv2.Clerks.TryGetValue(hv2.TalkHandIn.Clerk, out var handClerk))
                {
                    OpenAt(handClerk);
                    s_picks.Clear();
                    s_pickQuest = hv2.TalkHandIn.QuestId;
                    s_pickClosed = -1;
                    Send(new ShowHandIn(handClerk.Id, s_pickQuest) { Tick = Tick });
                    Notices.OpenInventory();
                }
            }
            // "All of us." in the guild conversation: the guild window with the portrait picker, everyone of yours nearby ticked.
            if (GuildSystem.View is { } pv && pv.PartyPickStamp != s_partyPickStamp)
            {
                bool first = s_partyPickStamp < 0;
                s_partyPickStamp = pv.PartyPickStamp;
                if (!first && pv.Clerks.TryGetValue(pv.PartyPick.Clerk, out var pickClerk))
                {
                    OpenAt(pickClerk);
                    s_partySlot = pv.PartyPick.Slot;
                    s_party.Clear();
                    foreach (var y in YoursBy(pickClerk).Take(GuildSystem.MostParty)) s_party.Add(y.Id);
                }
            }
        }
        catch { s_yours = []; }
    }

    /// <summary>Every guild window closes (the journal key uses it; Esc is Meitou's own, and his call 2026-12-08: the x buttons are enough).</summary>
    internal static void CloseWindows()
    {
        if (s_open && s_pickQuest >= 0 && s_pickClosed != s_pickQuest) Send(new CancelHandIn(s_pickQuest) { Tick = Tick });
        s_open = false;
        s_journal = false;
        s_storeOpen = false;
        s_storeOnly = false;
        s_partySlot = -1;
        s_pickClosed = s_pickQuest;
        s_hint = null;
    }

    /// <summary>The armed button (its action and argument) and until when (host clock): the next click on it within that time does it.</summary>
    static (string Key, long Until) s_armed;

    /// <summary>A click on a costly action: true when it was armed just before (do it), else it is armed now (audit M25).</summary>
    static bool Confirmed(string key)
    {
        if (s_armed.Key == key && Environment.TickCount64 <= s_armed.Until) { s_armed = default; return true; }
        s_armed = (key, Environment.TickCount64 + 4000);
        return false;
    }

    /// <summary>Whether the button for <paramref name="key"/> is armed now (it shows what the next click costs).</summary>
    static bool Armed(string key) => s_armed.Key == key && Environment.TickCount64 <= s_armed.Until;

    /// <summary>The interface state of the world before (windows, picks, walks, markers): gone with a load or a new game (audit M22).</summary>
    static void ResetForNewWorld()
    {
        s_open = false;
        s_journal = false;
        s_storeOpen = false;
        s_storeOnly = false;
        s_storeSel = -1;
        s_storeTip = null;
        s_clerk = default;
        s_site = -1;
        s_walkingTo = default;
        s_askingTo = default;
        s_picks.Clear();
        s_pickQuest = -1;
        s_pickClosed = -1;
        s_party.Clear();
        s_partySlot = -1;
        s_partyPickStamp = -1;
        s_talkHandInStamp = -1;
        s_talkStamp = -1;
        s_hint = null;
        s_repMarkSite = -1;
        s_repMarkHall = -1;
        s_repMarkUntil = 0;
        lock (s_toasts) s_toasts.Clear();
    }

    /// <summary>Your characters standing by <paramref name="clerk"/>, in a steady order.</summary>
    static List<(Meitou.Simulation.CharacterId Id, string Name)> YoursBy(ClerkInfo? clerk) => clerk is null ? []
        : [.. s_yours.Where(c => Vector2.Distance(c.At, new Vector2(clerk.Position.X, clerk.Position.Z)) <= GuildSystem.PartyReach)
            .OrderBy(c => c.Id.Slot).Select(c => (c.Id, c.Name))];

    /// <summary>The squad picker: the offer it is for (-1 closed) and who is chosen.</summary>
    static int s_partySlot = -1;
    static readonly HashSet<Meitou.Simulation.CharacterId> s_party = [];
    static long s_repMarkUntil;
    /// <summary>A hint shown beside the pointer while it is over a control that has one (Meitou has no tooltips for mod controls).</summary>
    static (string Text, Vector2 At)? s_hint;
    /// <summary>The store window: open, the selected tile's slot (-1 none), the tile under the pointer and where.</summary>
    static bool s_storeOpen;
    static int s_storeSel = -1;
    static (int Slot, Vector2 At)? s_storeTip;
    string _window = "", _row = "", _toast = "", _tracker = "", _grip = "";
    /// <summary>Per font step (WindowLayout.Fonts): text, dim text, titles (one step bigger), buttons, pressed buttons.</summary>
    readonly string[] _text = new string[4], _dim = new string[4], _title = new string[4], _button = new string[4], _buttonOn = new string[4],
        _buttonGrey = new string[4];

    /// <summary>The registration (for RefreshText when the guild conversation's offers change) and the offers' counter last seen.</summary>
    static UiRegistration? s_reg;
    static long s_talkStamp = -1;

    /// <summary>The last "All of us." the interface acted on (-1: none seen yet, so an old one from a load isn't acted on).</summary>
    static long s_partyPickStamp = -1;
    /// <summary>The last talk hand-in seen (GuildView.TalkHandInStamp; -1: none yet, the first one seen is from before).</summary>
    static long s_talkHandInStamp = -1;

    /// <summary>
    /// The guild conversation's offer replies (GuildSystem.Talk): their text is the offer, put in as shown (the data line says "(offer k)").
    /// Display only; asked on any thread, so it reads only the published view.
    /// </summary>
    static string? TalkText(Meitou.Localisation.ShownTextContext t)
    {
        if (t.Kind != Meitou.Localisation.ShownTextKind.DialogueLine) return null;
        // A member is greeted by their guild title (his wish, 2026-12-09: titles people use); others get the data file's welcome.
        if (t.Key == Talk.TalkIds.Greeting)
            return GuildSystem.View is { Member: true } gv ? $"Welcome back, {GuildSystem.Title(gv.Rank)}. Looking for work?" : null;
        // A goods job to hand in by talk: the same jobs, in the same order, as the game's GuildSystem.TalkGoods.
        int gk = Array.IndexOf(Talk.TalkIds.GoodsReplies, t.Key);
        if (gk >= 0)
            return GuildSystem.View is { } hv && hv.Quests.Where(q => q.General && q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find
                && q.Have > q.Delivered).OrderBy(q => q.Id).ElementAtOrDefault(gk) is { } gq ? $"About the job: {gq.Text} ({gq.Have}/{gq.Need})" : null;
        int k = Array.IndexOf(Talk.TalkIds.Offers, t.Key);
        if (k < 0) k = Array.IndexOf(Talk.TalkIds.SquadOffers, t.Key);
        return k >= 0 && GuildSystem.View is { } v && k < v.TalkTexts.Count ? v.TalkTexts[k] : null;
    }

    public void Register(UiRegistration r)
    {
        s_reg = r;
        r.AddText(TalkText);
        var gold = new Vector4(0.93f, 0.80f, 0.45f, 1);
        _window = r.RegisterStyle("window", new UiStyle { Background = new(0.07f, 0.065f, 0.055f, 0.95f) });
        _row = r.RegisterStyle("row", new UiStyle { Background = new(1, 1, 1, 0.04f) });
        // The inventory cells of a hand-in (his idea, 2026-11-25): gold tint = counts (click to pick), bright gold = picked, red = doesn't count.
        _cellOk = r.RegisterStyle("cell-ok", new UiStyle { Background = new(0.95f, 0.75f, 0.2f, 0.22f), Hover = new(0.95f, 0.75f, 0.2f, 0.4f) });
        _cellOn = r.RegisterStyle("cell-on", new UiStyle { Background = new(0.95f, 0.75f, 0.2f, 0.55f), Hover = new(0.95f, 0.75f, 0.2f, 0.65f),
            Text = new(0.1f, 0.08f, 0.02f, 1) });
        _cellBad = r.RegisterStyle("cell-bad", new UiStyle { Background = new(0.85f, 0.2f, 0.15f, 0.28f), Hover = new(0.85f, 0.2f, 0.15f, 0.42f) });
        _cellMark = r.RegisterStyle("cell-mark", new UiStyle { Text = new(0.1f, 0.08f, 0.02f, 1) });
        _cellHit = r.RegisterStyle("cell-hit", new UiStyle { Background = new(0, 0, 0, 0), Hover = new(1, 0.85f, 0.3f, 0.12f) });
        for (int i = 0; i < WindowLayout.Fonts.Length; i++)
        {
            string font = WindowLayout.Fonts[i], bigger = WindowLayout.Fonts[Math.Min(i + 1, WindowLayout.Fonts.Length - 1)];
            _text[i] = r.RegisterStyle($"text{i}", new UiStyle { FontName = font });
            _dim[i] = r.RegisterStyle($"dim{i}", new UiStyle { FontName = font, Text = new(0.65f, 0.63f, 0.58f, 1) });
            _title[i] = r.RegisterStyle($"title{i}", new UiStyle { FontName = bigger, Text = gold });
            _button[i] = r.RegisterStyle($"button{i}", new UiStyle
            {
                FontName = font,
                Background = new(0.24f, 0.21f, 0.17f, 1),
                Hover = new(0.38f, 0.32f, 0.22f, 1),
                Active = new(0.48f, 0.40f, 0.26f, 1),
                Disabled = new(0.13f, 0.12f, 0.11f, 1),
                TextAlign = "Center",
            });
            _buttonGrey[i] = r.RegisterStyle($"button-grey{i}", new UiStyle
            {
                FontName = font,
                Background = new(0.13f, 0.12f, 0.11f, 1),
                Hover = new(0.16f, 0.15f, 0.13f, 1),
                Text = new(0.45f, 0.43f, 0.40f, 1),
                TextAlign = "Center",
            });
            _buttonOn[i] = r.RegisterStyle($"button-on{i}", new UiStyle
            {
                FontName = font,
                Background = new(0.55f, 0.44f, 0.22f, 1),
                Hover = new(0.62f, 0.50f, 0.26f, 1),
                Text = new(1, 0.97f, 0.88f, 1),
                TextAlign = "Center",
            });
        }
        _grip = r.RegisterStyle("grip", new UiStyle
        {
            FontName = WindowLayout.Fonts[0],
            Background = new(1, 1, 1, 0.08f),
            Hover = new(0.62f, 0.50f, 0.26f, 0.8f),
            Text = new(0.75f, 0.73f, 0.68f, 1),
            TextAlign = "Center",
        });
        _toast = r.RegisterStyle("toast", new UiStyle { Background = new(0, 0, 0, 0.72f), Text = gold, TextAlign = "Center" });
        _tracker = r.RegisterStyle("tracker", new UiStyle { Background = new(0, 0, 0, 0.55f) });

        // (The guild window's x closes all of it cleanly: an open hand-in list in the game too, the store, the squad picker.)
        _close = r.RegisterAction("close", _ => CloseWindows());
        // The clerk points you to the faction's representative (his rule, 2026-11-30): who, and a marker on the map for a while.
        _findRep = r.RegisterAction("findrep", a =>
        {
            s_repMarkSite = s_site;
            s_repMarkUntil = Tick + 10 * 60 * 30;
            RadiantQuestsMod.Toast(a.Argument);
        });
        // A guild hall points you to the faction reps it knows of: all marked on the map for a while (his rule, 2026-12-02).
        _findReps = r.RegisterAction("findreps", a =>
        {
            s_repMarkHall = s_site;
            s_repMarkUntil = Tick + 10 * 60 * 30;
            RadiantQuestsMod.Toast(a.Argument);
        });
        _tab = r.RegisterAction("tab", a => { s_tab = a.Argument; s_partySlot = -1; });
        // The store (his design, 2026-11-29): its own window beside the guild's, opened by the Store button; its stock is rolled (or kept) then.
        _storeOpen = r.RegisterAction("storeopen", _ =>
        {
            s_storeOpen = !s_storeOpen;
            s_storeSel = -1;
            if (s_storeOpen)
            {
                StoreIcons.Start();
                Send(new OpenStore(s_clerk) { Tick = Tick });
            }
        });
        _storeClose = r.RegisterAction("storeclose", _ =>
        {
            s_storeOpen = false;
            if (s_storeOnly)
            {
                s_storeOnly = false;
                s_open = false;
            }
        });
        // A tile: hover shows what it is, a click selects it (Buy and Reserve act on the selected one).
        _storeTile = r.RegisterAction("storetile", a =>
        {
            if (!int.TryParse(a.Argument, out int slot)) return;
            if (a.Kind == UiEventKind.Enter) s_storeTip = (slot, a.Position);
            else if (a.Kind == UiEventKind.Leave) { if (s_storeTip?.Slot == slot) s_storeTip = null; }
            else if (a.Kind == UiEventKind.Press) s_storeSel = s_storeSel == slot ? -1 : slot;
        });
        _tile = r.RegisterStyle("tile", new UiStyle { Background = new(0.05f, 0.05f, 0.04f, 0.85f), Hover = new(0.16f, 0.14f, 0.09f, 0.95f) });
        _tileOn = r.RegisterStyle("tile-on", new UiStyle { Background = new(0.30f, 0.23f, 0.08f, 0.95f), Hover = new(0.36f, 0.28f, 0.10f, 0.95f) });
        _badge = r.RegisterStyle("badge", new UiStyle { Background = new(0.08f, 0.06f, 0.03f, 0.9f), Text = new(1f, 0.82f, 0.35f, 1), TextAlign = "Center" });
        _tip = r.RegisterStyle("tip", new UiStyle { Background = new(0.03f, 0.03f, 0.03f, 0.94f) });
        _storeBuy = r.RegisterAction("storebuy", a => { if (int.TryParse(a.Argument, out int v)) Send(new BuyStore(s_clerk, v) { Tick = Tick }); });
        _storeReserve = r.RegisterAction("storereserve", a => { if (int.TryParse(a.Argument, out int v)) Send(new ReserveStore(s_clerk, v) { Tick = Tick }); });
        _storeCrate = r.RegisterAction("storecrate", a => { if (int.TryParse(a.Argument, out int v)) Send(new BuyCrate(s_clerk, v) { Tick = Tick }); });
        _storeMap = r.RegisterAction("storemap", a => Send(new BuyStoreMap(s_clerk, a.Argument) { Tick = Tick }));
        _rumourRep = r.RegisterAction("rumourrep", a => { if (int.TryParse(a.Argument, out int v)) Send(new BuyRumourRep(s_clerk, v) { Tick = Tick }); });
        _extend = r.RegisterAction("extend", a => { if (int.TryParse(a.Argument, out int v)) Send(new ExtendQuestCmd(s_clerk, v) { Tick = Tick }); });
        _rank = r.RegisterAction("rank", a => s_rankTab = int.TryParse(a.Argument, out int v) ? Math.Clamp(v, 0, Ranks.Top) : 0);
        _journal = r.RegisterAction("journal", _ => ToggleJournal());
        // A greyed-out control's reason: shown beside the pointer while over it, and as a message when clicked.
        _hint = r.RegisterAction("hint", a =>
        {
            if (a.Kind == UiEventKind.Enter) s_hint = (a.Argument, a.Position);
            else if (a.Kind == UiEventKind.Leave) s_hint = null;
            else if (a.Kind == UiEventKind.Press) RadiantQuestsMod.Toast(a.Argument);
        });
        _accept = r.RegisterAction("accept", a =>
        {
            if (int.TryParse(a.Argument, out int slot)) Send(new AcceptOffer(s_clerk, s_site, slot, s_tab == "faction") { Tick = Tick });
        });
        // "Squad": opens the picker with everyone of yours by the clerk chosen (up to 10); click portraits to change it, then take it.
        _acceptSquad = r.RegisterAction("acceptsquad", a =>
        {
            if (!int.TryParse(a.Argument, out int slot)) return;
            s_partySlot = slot;
            s_party.Clear();
            foreach (var y in YoursBy(GuildSystem.View?.Clerks.GetValueOrDefault(s_clerk)).Take(GuildSystem.MostParty)) s_party.Add(y.Id);
        });
        _partyToggle = r.RegisterAction("partytoggle", a =>
        {
            // (By the character, not the place in the list: someone walking in or out shifted the list - audit L14.)
            var who = YoursBy(GuildSystem.View?.Clerks.GetValueOrDefault(s_clerk)).Select(y => y.Id).Where(id => id.ToString() == a.Argument)
                .DefaultIfEmpty(Meitou.Simulation.CharacterId.None).First();
            if (who.IsNone) return;   // (an empty id is slot 0: a real character - never fall back to it)
            if (!s_party.Remove(who))
            {
                if (s_party.Count >= GuildSystem.MostParty) { RadiantQuestsMod.Toast($"A squad contract takes at most {GuildSystem.MostParty}."); return; }
                s_party.Add(who);
            }
        });
        _partyTake = r.RegisterAction("partytake", _ =>
        {
            var by = YoursBy(GuildSystem.View?.Clerks.GetValueOrDefault(s_clerk)).Select(y => y.Id).ToHashSet();
            var chosen = s_party.Where(by.Contains).ToList();
            if (s_partySlot < 0 || chosen.Count < 2) return;
            Send(new AcceptOffer(s_clerk, s_site, s_partySlot, s_tab == "faction", Squad: true, Chosen: chosen) { Tick = Tick });
            s_partySlot = -1;
        });
        _partyCancel = r.RegisterAction("partycancel", _ => s_partySlot = -1);
        // Costly one-click actions (audit M25): the first click arms the button, which then says what it costs; a second within a few
        // seconds does it.
        _reroll = r.RegisterAction("reroll", _ => { if (Confirmed("reroll")) Send(new RerollBoard(s_clerk) { Tick = Tick }); });
        _handIn = r.RegisterAction("handin", a =>
        {
            if (int.TryParse(a.Argument, out int id)) Send(new HandIn(s_clerk, id) { Tick = Tick });
        });
        _rumour = r.RegisterAction("rumour", a =>
        {
            if (int.TryParse(a.Argument, out int id)) Send(new BuyRumour(s_clerk, id) { Tick = Tick });
        });
        _pickOpen = r.RegisterAction("pickopen", a =>
        {
            if (!int.TryParse(a.Argument, out int id)) return;
            s_picks.Clear();
            s_pickQuest = id;
            s_pickClosed = -1;
            Send(new ShowHandIn(s_clerk, id) { Tick = Tick });
            Notices.OpenInventory();   // the goods are picked in the inventory (his idea, 2026-11-25)
        });
        _pickToggle = r.RegisterAction("picktoggle", a =>
        {
            if (a.Argument.Length > 0 && !s_picks.Remove(a.Argument)) s_picks.Add(a.Argument);
        });
        _pickGive = r.RegisterAction("pickgive", _ =>
        {
            if (s_pickQuest < 0 || s_picks.Count == 0) return;
            Send(new HandInPicked(s_clerk, s_pickQuest, [.. s_picks.Order(StringComparer.Ordinal)]) { Tick = Tick });
            s_picks.Clear();
            // The inventory closes with the hand-in (his rule, 2026-11-25; while paused the items would show until the game runs on).
            Notices.CloseInventory();
        });
        _pickCancel = r.RegisterAction("pickcancel", _ =>
        {
            s_pickClosed = s_pickQuest;
            s_picks.Clear();
            Send(new CancelHandIn(s_pickQuest) { Tick = Tick });
        });
        // A click on a marked inventory cell picks or unpicks its line; hovering a red one shows why it doesn't count.
        _cellPick = r.RegisterAction("cellpick", a =>
        {
            if (a.Kind == UiEventKind.Enter && a.Argument.StartsWith('!')) s_hint = (a.Argument[1..], a.Position);
            else if (a.Kind == UiEventKind.Leave) s_hint = null;
            else if (a.Kind == UiEventKind.Press && a.Argument.Length > 0 && !a.Argument.StartsWith('!') && !s_picks.Remove(a.Argument)) s_picks.Add(a.Argument);
        });
        foreach (var screen in new[] { "inventory", "bag" })
            r.AddScreenControls(screen, UiScreens.ItemCells, UiAnchorPlacement.Inside, Cell);
        // A gold check on shop goods that count for a Supply or Find quest (his idea, 2026-11-25), on the trader window's stock grid.
        r.AddScreenControls("trader", "backpack_content", UiAnchorPlacement.Inside, TradeMarks);
        // The hand-in button on the inventory window itself (above its Arrange button), while goods are being picked.
        r.AddScreenControls("inventory", "ArrangeButton", UiAnchorPlacement.Above, InventoryHandIn);
        _trial = r.RegisterAction("trial", _ => Send(new TakeTrialCmd(s_clerk) { Tick = Tick }));
        _reward = r.RegisterAction("reward", a =>
        {
            int bar = a.Argument.IndexOf('|');
            if (bar > 0 && int.TryParse(a.Argument[..bar], out int rank) && Confirmed("reward:" + a.Argument))
                Send(new ClaimRankReward(s_clerk, rank, a.Argument[(bar + 1)..]) { Tick = Tick });
        });
        _hide = r.RegisterAction("hide", a =>
        {
            if (int.TryParse(a.Argument, out int id)) Send(new ToggleMarkers(id) { Tick = Tick });
        });
        _abandon = r.RegisterAction("abandon", a =>
        {
            if (int.TryParse(a.Argument, out int id) && Confirmed("abandon:" + id)) Send(new Abandon(id) { Tick = Tick });
        });
        // Moving and resizing (argument: the window's name), and text size ("tracker+" / "tracker-"). Kept on letting go.
        _move = r.RegisterAction("move", a => Pointer(a, (w, d) => { w.X += d.X; w.Y += d.Y; }));
        _resize = r.RegisterAction("resize", a => Pointer(a, (w, d) => { w.W += d.X; w.H += d.Y; }));
        _scale = r.RegisterAction("scale", a =>
        {
            if (a.Argument.Length < 2 || a.Kind != UiEventKind.Press) return;
            var w = WindowLayout.Get(a.Argument[..^1]);
            w.Font = Math.Clamp(w.Font + (a.Argument[^1] == '+' ? 1 : -1), 0, WindowLayout.Fonts.Length - 1);
            WindowLayout.Save();
        });

        r.AddCharacterMenuVerbs(Verbs);
        r.AddDialogueReplies(Replies);
        r.AddMapMarkers(Markers);
        r.Contribute(UiSlots.Overlay, Overlay, order: 50);
        // The hand-in window over the game's windows (audit M26: it drew under the inventory its items are picked in).
        r.Contribute(UiSlots.Overlay, PickOverlay, order: 51);
        // No button of its own on the HUD (his rule, 2026-11-23: many mods adding buttons would clutter it): the journal opens with its key
        // (G) or from the quest tracker's title, which shows only while you hold quests.
    }

    /// <summary>A drag on a title bar or grip changes the window; letting go keeps the layout.</summary>
    static void Pointer(UiActionContext a, Action<WindowLayout.Window, Vector2> change)
    {
        var w = WindowLayout.Get(a.Argument);
        if (a.Kind == UiEventKind.Drag) change(w, a.Delta);
        else if (a.Kind == UiEventKind.Release) WindowLayout.Save();
    }

    static long Tick => RadiantQuestsMod.Context?.Tick ?? 0;

    static void Send(SimCommand c) => RadiantQuestsMod.Context?.Enqueue(c);

    /// <summary>Opens the window at <paramref name="clerk"/> (the menu row; the test channel).</summary>
    /// <summary>Whether <paramref name="clerk"/> is a guild hall's clerk (not a rep).</summary>
    static bool AtHallClerk(ClerkInfo clerk) => !clerk.Rep && AtHall(clerk);

    /// <summary>The rep store alone, for a guild hall (its clerk's board holds the stock).</summary>
    static void OpenStoreAt(ClerkInfo clerk)
    {
        s_open = true;
        s_journal = false;
        s_clerk = clerk.Id;
        s_site = clerk.Site;
        s_partySlot = -1;
        s_storeOnly = true;
        s_storeOpen = true;
        s_storeSel = -1;
        StoreIcons.Start();
        Send(new OpenStore(clerk.Id) { Tick = Tick });
    }

    internal static void OpenAt(ClerkInfo clerk)
    {
        s_open = true;
        s_journal = false;
        s_walkingTo = default;
        s_clerk = clerk.Id;
        s_site = clerk.Site;
        s_tab = clerk.Rep ? "faction" : "general";
        s_partySlot = -1;
        s_storeOpen = false;
        s_storeOnly = false;
        s_rankTab = GuildSystem.View?.Rank ?? 0;
        Send(new OpenBoard(clerk.Id) { Tick = Tick });
    }

    internal static void Close() { s_open = false; s_partySlot = -1; }

    /// <summary>Opens or closes the quest journal (the key, the tracker's title).</summary>
    /// <summary>The journal key: open it (closing the guild window, which hid it - audit L12), or close it.</summary>
    internal static void ToggleJournal()
    {
        if (s_open) { CloseWindows(); s_journal = true; return; }
        s_journal = !s_journal;
    }

    internal static bool IsOpen => s_open;

    /// <summary>
    /// "Adventurers' Guild" on every guild clerk, at any distance, acting as talking to him (his rule, 2026-11-24): the game's own Talk order
    /// for the first selected character, so it walks up as for any conversation (counters included); when the conversation opens, the guild
    /// window opens over it (DialogueReplies).
    /// </summary>
    /// <summary>
    /// Whether this person will talk about your work today (his rule, 2026-11-25: not everyone): half of them, the same all day.
    /// </summary>
    static bool WillTalk(Meitou.Simulation.CharacterId npc, double hours)
    {
        ulong h = ((ulong)(uint)npc.Slot << 32 | (uint)npc.Generation) * 0x9E3779B97F4A7C15UL ^ (ulong)Math.Floor(hours / 24) * 0xC2B2AE3D27D4EB4FUL;
        h ^= h >> 29;
        return h % 100 < 50;
    }

    /// <summary>The townsperson one of yours was sent to ask about guild work (the row above), and until when (host clock).</summary>
    static Meitou.Simulation.CharacterId s_askingTo;
    static long s_askUntil;

    /// <summary>Whether you hold quests a townsperson could have heard of.</summary>
    static bool Askable(GuildView view) => view.Quests.Any(q => !q.Done && q.Rumour.Length > 0);

    static IEnumerable<UiMenuVerb> Verbs(UiMenuContext m)
    {
        if (GuildSystem.View is not { } v) return [];
        // A courier's recipient: "Deliver the guild parcel"; the selected walk over and it is handed over on arrival (his rule, 2026-12-02: no
        // conversation, so a sleeper or a person with nothing to say can't stop it).
        if (v.Recipients.TryGetValue(m.Target.Id, out int parcelQuest))
        {
            var t = m.Target;
            var who = m.Selected.ToList();
            return [new UiMenuVerb("Deliver the guild parcel", () =>
            {
                if (who.Count == 0)
                {
                    RadiantQuestsMod.Toast("Select the one carrying the parcel.");
                    return;
                }
                m.Enqueue(new Meitou.Simulation.MoveOrder(who, t.Position) { Tick = m.Tick });
                Send(new DeliverParcel(parcelQuest, t.Id) { Tick = m.Tick, OnArrival = true });
            })];
        }
        // Townsfolk (his rules, 2026-11-25): a right-click row "Ask about guild work", shown only on people who will talk about it today (so
        // the row itself tells you who), never enemies, animals or the people your quests are after. One of yours walks over and asks.
        if (!v.Clerks.ContainsKey(m.Target.Id))
        {
            var t = m.Target;
            // (A barman who can still point you to the nearest guild hall is always asked, quests or not: his rule, 2026-12-09.)
            bool pointer = v.HallPointers.Contains(t.Id);
            if (t.IsPlayer || t.Animal || t.HostileToPlayer || t.Down || v.TargetFactions.Contains(t.Faction)
                || !pointer && (!Askable(v) || !WillTalk(t.Id, v.Hours))) return [];
            var who = m.Selected.ToList();
            return [new UiMenuVerb("Ask about guild work", () =>
            {
                if (who.Count == 0)
                {
                    RadiantQuestsMod.Toast("Select a character to ask.");
                    return;
                }
                m.Enqueue(new Meitou.Simulation.Dialogue.TalkOrder(who[0], t.Id) { Tick = m.Tick });
                s_askingTo = t.Id;
                s_askUntil = Tick + 5 * 60 * 30;
            })];
        }
        var view = v;
        if (!view.Clerks.TryGetValue(m.Target.Id, out var clerk)) return [];
        var selected = m.Selected.ToList();
        return [new UiMenuVerb(clerk.Rep ? "Faction contracts" : "Adventurers' Guild", () =>
        {
            if (selected.Count == 0)
            {
                RadiantQuestsMod.Toast(clerk.Rep ? $"Select a character to talk to {clerk.Name}." : "Select a character to talk to the guild clerk.");
                return;
            }
            m.Enqueue(new Meitou.Simulation.Dialogue.TalkOrder(selected[0], clerk.Id) { Tick = m.Tick });
            s_walkingTo = clerk.Id;
            s_walkUntil = Tick + 5 * 60 * 30;
        })];
    }

    /// <summary>
    /// In a conversation with a guild clerk (his request, 2026-11-24): a reply line that ends the conversation (Meitou's Leave, as closing the
    /// talk window does) and opens the guild window in its place; and when the talk came from the menu row, the same happens by itself as the
    /// conversation starts.
    /// </summary>
    static IEnumerable<UiDialogueReply> Replies(UiDialogueContext d)
    {
        if (GuildSystem.View is not { } view) yield break;
        // A townsperson sent to be asked (the menu row): as the talk starts it ends, and the answer comes as a message (and in the journal).
        // A guild hall's quartermaster runs the rep store (his rule, 2026-12-02): "Let me see the guild's store." opens it alone.
        if (d.Npc is { } qm && (qm.Name ?? "").EndsWith("(Guild Quartermaster)", StringComparison.Ordinal)
            && view.Clerks.Values.Where(AtHallClerk).OrderBy(c => Vector2.Distance(new(c.Position.X, c.Position.Z), new(qm.Position.X, qm.Position.Z)))
                .FirstOrDefault() is { } hallClerk)
        {
            yield return new UiDialogueReply("Let me see the guild's store.", () =>
            {
                d.Leave();
                OpenStoreAt(hallClerk);
            });
            yield break;
        }
        // (The talks started from the menu rows end by themselves in the frame hook: a reply source only answers what to offer - audit M21.)
        if (!view.Clerks.ContainsKey(d.Conversation.Npc)) yield break;
        var clerk = view.Clerks[d.Conversation.Npc];
        if (s_walkingTo == clerk.Id && !s_open) yield break;
        // (Hall and outpost clerks have the guild's own talk - work, hand-ins, trials - so their extra "I'm looking for guild work" line is gone:
        // his decision 8, 2026-12-07. A faction rep keeps its line; the right-click "Adventurers' Guild" row still opens the window.)
        if (!clerk.Rep) yield break;
        yield return new UiDialogueReply($"The guild sent me. I'm here for {clerk.FactionName} contracts.", () =>
        {
            d.Leave();
            if (clerk.Rep) MeetRep(view, clerk);
            else OpenAt(clerk);
        });
    }

    /// <summary>
    /// Talking to a faction's representative (his design, 2026-11-30): they turn you away until the guild vouches for you (guild rank C by
    /// default) and while your relations with them are poor; otherwise their contracts open (the faction tab alone).
    /// </summary>
    static void MeetRep(GuildView view, ClerkInfo rep)
    {
        int from = Math.Clamp(RadiantQuestsMod.Settings.FactionFromRank, 0, Ranks.Top);
        float relation = view.Factions.TryGetValue(rep.Faction, out var st) ? st.Relation : 0;
        string? no = view.Rank < from
            ? $"{rep.Name}: \"The guild hasn't put its name behind you yet. We hire their proven people, rank {Ranks.Name(from)} and up. Come back then.\""
            : relation < RadiantQuestsMod.Settings.RepMinRelation
                ? $"{rep.Name}: \"After what's passed between you and {rep.FactionName}? Mend that first, then we'll talk contracts.\""
                : null;
        if (no is not null) { Notices.Post(no); return; }   // (once: it showed twice, as a notice and a toast - audit L10)
        OpenAt(rep);
    }

    /// <summary>The nearest groups of each hunt and kill quest's target, red, with the quest as label and tooltip.</summary>
    static IEnumerable<UiMapMarker> Markers(UiMapContext m) => Perf.Time("ui map markers", () => MarkersOf(m).ToList());

    static IEnumerable<UiMapMarker> MarkersOf(UiMapContext m)
    {
        if (!RadiantQuestsMod.Settings.MapMarkers || GuildSystem.View is not { } view) yield break;
        var colour = new Vector4(0.95f, 0.30f, 0.20f, 1);
        foreach (var q in view.Quests.Where(q => !q.MarkersHidden))
            foreach (var at in q.Targets)
                yield return new UiMapMarker(at, "Character", colour, q.Text, $"Guild quest\t{q.Text}\nProgress\t{q.Have}/{q.Need}", 0, 1.2f);
        if (s_repMarkSite >= 0 && Tick <= s_repMarkUntil
            && view.Clerks.Values.FirstOrDefault(c => c.Rep && c.Site == s_repMarkSite) is { } rep)
            yield return new UiMapMarker(new Vector2(rep.Position.X, rep.Position.Z), "Character", new Vector4(0.95f, 0.78f, 0.25f, 1),
                rep.Name, $"{rep.FactionName} representative\t{rep.Name}", 0, 1.2f);
        if (s_repMarkHall >= 0 && Tick <= s_repMarkUntil && view.HallReps.TryGetValue(s_repMarkHall, out var reps))
            foreach (var r in reps)
                yield return new UiMapMarker(r.At, "Character", new Vector4(0.95f, 0.78f, 0.25f, 1), $"{r.FactionName} representative",
                    $"{r.FactionName} representative\t{r.TownName}", 0, 1.2f);
    }

    #region Overlay

    /// <summary>Adds one window to <paramref name="root"/>; a failure is logged, the window closed (<paramref name="close"/>) and the
    /// player told once, and everything else keeps drawing (audit M23).</summary>
    static void Part(UiNode root, string what, Func<UiNode> build, Action? close = null)
    {
        try { root.Children.Add(build()); }
        catch (Exception e)
        {
            RadiantQuestsMod.LogException(what, e);
            close?.Invoke();
            if (close is not null) RadiantQuestsMod.Toast($"The {what} hit an error and was closed (see the log).");
        }
    }

    static void CloseAll()
    {
        s_open = false;
        s_storeOnly = false;
        s_storeOpen = false;
        s_partySlot = -1;
    }

    UiNode Overlay(UiFrameContext f)
    {
        using var timed = Perf.Time("ui overlay");
        try
        {
            while (RadiantQuestsMod.NextToast() is { } t)
            {
                s_toasts.Add((t, Environment.TickCount64 + 6000));
                if (s_toasts.Count > 4) s_toasts.RemoveAt(0);
            }
            s_toasts.RemoveAll(t => t.Until < Environment.TickCount64);

            var root = new UiNode("rq-root") { Placement = UiPlacement.Fill, Pickable = false };
            var view = GuildSystem.View;
            // Sent to talk to a clerk from the menu row: given up after a few minutes (another order, or the talk never started).
            if (s_walkingTo != default && Tick > s_walkUntil) s_walkingTo = default;
            // Each window on its own (audit M23): one that fails is closed and logged, the tracker and the rest keep showing.
            if (view is not null && RadiantQuestsMod.Settings.Tracker && view.Quests.Count > 0 && !s_open && !s_journal) Part(root, "tracker", () => Tracker(f, view));
            if (s_open && view is not null)
            {
                if (!view.Clerks.ContainsKey(s_clerk)) s_open = false;
                else
                {
                    if (s_storeOnly) Part(root, "store window", () => StoreWindow(f, view), CloseAll);
                    else Part(root, "guild window", () => Window(f, view), CloseAll);
                    if (s_storeOnly) { }
                    else if (s_partySlot >= 0) Part(root, "squad picker", () => PartyWindow(f, view), () => s_partySlot = -1);
                    else if (PickShown(view)) { }   // (its own overlay root, above the inventory: PickOverlay)
                    else if (s_storeOpen) Part(root, "store window", () => StoreWindow(f, view), () => s_storeOpen = false);
                    else if (view.TrialDue.Length > 0 || view.RewardsDue.Count > 0) Part(root, "trial and rewards window", () => GuildSideWindow(f, view));
                }
            }
            else if (s_journal && view is not null) Part(root, "journal", () => Journal(f, view), () => s_journal = false);
            if (s_toasts.Count > 0) root.Children.Add(Toasts());
            if (s_open && view is not null && StoreTip(view) is { } storeTip) root.Children.Add(storeTip);
            if (s_hint is { } hint && (s_open || s_journal))
                root.Children.Add(new UiNode("rq-hint", UiNodeKind.Label)
                {
                    Placement = new UiPlacement(Math.Min(620, 14 + hint.Text.Length * 8), 30, Left: hint.At.X + 18, Top: hint.At.Y + 20),
                    Style = _toast,
                    Text = hint.Text,
                    Pickable = false,
                });
            else if (!s_open && !s_journal) s_hint = null;
            return root;
        }
        catch (Exception e)
        {
            RadiantQuestsMod.LogException("guild window", e);
            return new UiNode("rq-root") { Placement = UiPlacement.Fill, Pickable = false };
        }
    }

    UiNode Toasts()
    {
        var box = new UiNode("rq-toasts")
        {
            Placement = new UiPlacement(1000, s_toasts.Sum(t => Wrap(t.Text, ToastChars).Count) * 28, Left: new UiLength(-500, 0.5f), Top: 90),
            Flow = UiFlow.Column,
            Pickable = false,
        };
        int i = 0;
        foreach (var (text, _) in s_toasts)
            foreach (var part in Wrap(text, ToastChars))
                box.Children.Add(new UiNode($"rq-toast{i++}", UiNodeKind.Label)
                {
                    Placement = new UiPlacement(UiLength.Fill, 28),
                    Style = _toast,
                    Text = part,
                });
        return box;
    }

    /// <summary>About how many letters fit on one message line (his finding, 2026-11-30: long messages were cut off).</summary>
    const int ToastChars = 95;

    /// <summary><paramref name="text"/> broken into lines of at most <paramref name="most"/> letters, at spaces where it can.</summary>
    static List<string> Wrap(string text, int most)
    {
        var lines = new List<string>();
        string rest = text.Trim();
        while (rest.Length > most)
        {
            int cut = rest.LastIndexOf(' ', most);
            if (cut <= 0) cut = most;
            lines.Add(rest[..cut].TrimEnd());
            rest = rest[cut..].TrimStart();
        }
        lines.Add(rest);
        return lines;
    }

    /// <summary>The background of a window (none when the player switched backgrounds off).</summary>
    string Back(string style) => RadiantQuestsMod.Settings.WindowBackgrounds ? style : "";

    /// <summary>
    /// The quest tracker: a "::" grip to move it, the title (opens the journal), A- / A+, then as many quests as fit its height (the rest
    /// counted), and a corner grip to resize it. Only its bars take the pointer, so it never blocks the world under it.
    /// </summary>
    UiNode Tracker(UiFrameContext f, GuildView view)
    {
        var win = WindowLayout.Place("tracker", f.Viewport, 230, 100);
        int lv = win.Font;
        float line = 22 * win.Scale;
        var wrap = new UiNode("rq-tracker-wrap") { Placement = new UiPlacement(win.W, win.H, Left: win.X, Top: win.Y), Pickable = false };
        var box = new UiNode("rq-tracker")
        {
            Placement = UiPlacement.Fill,
            Style = Back(_tracker),
            Flow = UiFlow.Column,
            Padding = 6,
            Pickable = false,
        };
        float headH = Math.Max(26, line + 4);
        var head = Row("rq-tr-head", headH);
        head.Children.Add(Grip("rq-tr-move", "::", _move, "tracker", 26, headH, drag: true));
        head.Children.Add(new UiNode("rq-tr-h", UiNodeKind.Button)
        {
            Placement = new UiPlacement(new UiLength(-26 - 2 * 32 - 3 * 6, 1), headH),
            Style = _title[lv],
            Text = $"Guild quests ({Ranks.Name(view.Rank)})",
            Action = _journal,
        });
        head.Children.Add(Grip("rq-tr-s-", "A-", _scale, "tracker-", 32, headH));
        head.Children.Add(Grip("rq-tr-s+", "A+", _scale, "tracker+", 32, headH));
        box.Children.Add(head);
        int fits = Math.Max(1, (int)((win.H - 12 - headH - 18) / line));
        int rows = Math.Min(view.Quests.Count, view.Quests.Count > fits ? fits - 1 : fits);
        foreach (var q in view.Quests.Take(rows))
            box.Children.Add(Label($"rq-tr{q.Id}", $"{q.Text}  {q.Have}/{q.Need}  {(q.Done ? "hand in" : Left(q.HoursLeft))}", q.Done ? _title[Math.Max(0, lv - 1)] : _text[lv], line));
        if (view.Quests.Count > rows) box.Children.Add(Label("rq-tr-more", $"...and {view.Quests.Count - rows} more (journal: G)", _dim[lv], line));
        wrap.Children.Add(box);
        // The corner grip, pinned to the bottom right.
        wrap.Children.Add(Grip("rq-tr-size", "//", _resize, "tracker", 18, 18, drag: true, at: new UiPlacement(18, 18, Right: 2, Bottom: 2)));
        return wrap;
    }

    /// <summary>A window's frame: a title bar to drag (with A- / A+ and Close), the body, and a corner grip to resize.</summary>
    UiNode Frame(string id, string name, WindowLayout.Window win, string title, string closeAction, out UiNode body)
    {
        int lv = win.Font;
        float headH = Math.Max(32, 30 * win.Scale);
        var w = new UiNode(id)
        {
            Placement = new UiPlacement(win.W, win.H, Left: win.X, Top: win.Y),
            Style = Back(_window),
            Flow = UiFlow.Column,
            Padding = 12,
            Gap = 6,
        };
        // The title bar moves the window (its label doesn't take the pointer, so a press on it goes to the bar).
        var head = new UiNode(id + "-head")
        {
            Placement = new UiPlacement(UiLength.Fill, headH),
            Flow = UiFlow.Row,
            Gap = 6,
            Style = _row,
            Action = _move,
            Argument = name,
            Pointer = UiPointerEvents.Drag | UiPointerEvents.Release,
        };
        head.Children.Add(Label(id + "-title", title, _title[lv], headH, new UiLength(-(100 + 2 * 40 + 3 * 6), 1)));
        head.Children.Add(Button(id + "-s-", "A-", _scale, name + "-", true, 40, lv, height: headH));
        head.Children.Add(Button(id + "-s+", "A+", _scale, name + "+", true, 40, lv, height: headH));
        head.Children.Add(Button(id + "-close", "Close", closeAction, "", true, 100, lv, height: headH));
        w.Children.Add(head);
        body = new UiNode(id + "-body") { Placement = new UiPlacement(UiLength.Fill, new UiLength(-headH - 6 - 6 - 18, 1)), Flow = UiFlow.Column, Gap = 6 };
        w.Children.Add(body);
        var foot = Row(id + "-foot", 18);
        foot.Children.Add(new UiNode(id + "-gap", UiNodeKind.Panel) { Placement = new UiPlacement(new UiLength(-24, 1), 18), Pickable = false });
        foot.Children.Add(Grip(id + "-size", "//", _resize, name, 18, 18, drag: true));
        w.Children.Add(foot);
        return w;
    }

    UiNode Window(UiFrameContext f, GuildView view)
    {
        view.Clerks.TryGetValue(s_clerk, out var clerk);
        var win = WindowLayout.Place("guild", f.Viewport, 640, 420);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s), small = 24 * s;
        var w = Frame("rq-window", "guild", win,
            clerk?.Rep == true ? $"{clerk.FactionName} contracts  -  {clerk.Name}{(clerk.TownName.Length > 0 ? ", " + clerk.TownName : "")}"
                : AtHall(clerk) ? (clerk!.TownName.Trim() is { Length: > 0 } hallName ? hallName : "Adventurers' Guild Hall")   // (a hall or an outpost: his report, 2026-12-02)
                : $"Adventurers' Guild  -  {clerk?.FactionName}{(clerk is { TownName.Length: > 0 } ? ", " + clerk.TownName : "")}", _close, out var body);

        string next = view.NextRankAt < 0 ? "top rank" : $"next rank at {view.NextRankAt}";
        body.Children.Add(Label("rq-rep", $"Guild rank {Ranks.Name(view.Rank)}{(view.Member ? $" ({GuildSystem.Title(view.Rank)})" : " (not a member yet)")}   ·   Rep to spend {view.Balance}   ·   Lifetime rep {view.Lifetime} ({next})",
            _text[lv], small));

        // The faction tab ranks by your points with the clerk's faction.
        // A faction's own work opens at a guild rank (his rule, 2026-11-24): before it, its tab is greyed out with the reason on hover; its
        // rank buttons are only those its work comes at (C up by default).
        int factionFrom = Math.Clamp(RadiantQuestsMod.Settings.FactionFromRank, 0, Ranks.Top);
        bool factionOpen = view.Rank >= factionFrom;
        if ((!factionOpen || AtHall(clerk)) && s_tab == "faction") s_tab = "general";   // (a hall gives no faction work of its own)
        bool factionTab = s_tab == "faction" && RadiantQuestsMod.Settings.FactionQuests;
        int firstRank = factionTab ? factionFrom : 0;
        if (s_rankTab < firstRank) s_rankTab = firstRank;
        var standing = clerk is not null && view.Factions.TryGetValue(clerk.Faction, out var st) ? st : new FactionStanding(0, 0, RadiantQuestsMod.Settings.RankC);
        if (factionTab)
            body.Children.Add(Label("rq-frep", $"{clerk?.FactionName}: rank {Ranks.Name(standing.Rank)}   ·   {standing.Points} points"
                + (standing.NextRankAt < 0 ? " (top rank)" : $" (next rank at {standing.NextRankAt})")
                + $"   ·   contracts done: {standing.Served}", _text[lv], small));

        var tabs = Row("rq-tabs", line);
        bool storeTab = false;
        bool atRep = clerk?.Rep == true;
        var siteRep = atRep ? clerk : view.Clerks.Values.FirstOrDefault(c => c.Rep && c.Site == s_site);
        if (!atRep) tabs.Children.Add(Button("rq-tab-g", "General", _tab, "general", true, 150 * s, lv, !factionTab, line));
        bool atHall = AtHall(clerk);
        if (atHall && RadiantQuestsMod.Settings.FactionQuests)
        {
            // A guild hall gives no faction's own work: it points you to the faction representatives it knows of (his rule, 2026-12-02).
            var known = view.HallReps.GetValueOrDefault(s_site) ?? [];
            string text = known.Count == 0 ? "The guild knows of no faction looking for help near here."
                : "Faction work comes from the factions' own people. Near here: "
                    + string.Join(", ", known.Select(k => $"{k.FactionName} in {k.TownName}")) + ". Marked on your map.";
            tabs.Children.Add(Button("rq-tab-f", "Faction contracts", _findReps, text, true, 240 * s, lv, false, line));
        }
        else if (!atRep && siteRep is not null && RadiantQuestsMod.Settings.FactionQuests)
            tabs.Children.Add(Button("rq-tab-f", $"{clerk?.FactionName} work", _findRep,
                $"{siteRep.Name} handles {clerk?.FactionName} contracts here. Marked on your map.",
                true, Math.Max(260, 24 + (clerk?.FactionName.Length ?? 0) * 11 + 55) * s, lv, false, line));
        else if (RadiantQuestsMod.Settings.FactionQuests)
            tabs.Children.Add(factionOpen
                ? Button("rq-tab-f", $"{clerk?.FactionName} work", _tab, "faction", true, 260 * s, lv, factionTab, line)
                : new UiNode("rq-tab-f", UiNodeKind.Button)
                {
                    Placement = new UiPlacement(260 * s, line),
                    Style = _buttonGrey[lv],
                    Text = $"{clerk?.FactionName} work",
                    Action = _hint,
                    Argument = $"Rank up first: {clerk?.FactionName} gives its own work from guild rank {Ranks.Name(factionFrom)} (you are {Ranks.Name(view.Rank)}).",
                    Pointer = UiPointerEvents.Hover,
                });
        // The rep store (his design, 2026-11-29): its own tab.
        if (!atRep && !atHall) tabs.Children.Add(Button("rq-tab-s", "Store", _storeOpen, "", true, 120 * s, lv, s_storeOpen, line));
        if (!atRep && !storeTab && view.Boards.TryGetValue(s_site, out var bv))
            tabs.Children.Add(Button("rq-reroll", Armed("reroll") ? $"Sure? -{bv.RerollCost} rep" : $"New quests ({bv.RerollCost} rep)", _reroll, "", bv.RerollCost <= view.Balance, 220 * s, lv, Armed("reroll"), line));
        body.Children.Add(tabs);


        // Rank boards.
        view.Boards.TryGetValue(s_site, out var board);
        var tabOffers = factionTab ? board?.FactionOffers : board?.Offers;
        int myRank = factionTab ? standing.Rank : view.Rank;
        var ranks = Row("rq-ranks", line);
        for (int b = firstRank; b <= Ranks.Top; b++)
        {
            int n = tabOffers?.Count(o => o.Rank == b && !o.Taken) ?? 0;
            string caption = $"{Ranks.Name(b)} ({n})" + (b > myRank ? " locked" : "");
            ranks.Children.Add(Button($"rq-rank{b}", caption, _rank, b.ToString(), true, 110 * s, lv, s_rankTab == b, line));
        }
        body.Children.Add(ranks);

        // The two lists share what is left of the window's height and scroll.
        float headH = Math.Max(32, 30 * s);
        float fixedH = (small + 6) * (factionTab ? 2 : 1) + 2 * (line + 6) + (28 * s + 6);
        float listH = Math.Max(60, (win.H - 12 * 2 - headH - 6 - 18 - 6 - fixedH - 6) / 2);

        // The selected board's quests (taken ones leave the board).
        var offers = tabOffers?.Where(o => o.Rank == s_rankTab && !o.Taken).ToList() ?? [];
        var list = Scroll("rq-offers", listH, line);
        // (Faction offers below its first rank, from a board made before this rule, are never shown.)
        if (factionTab) offers = [.. offers.Where(o => o.Rank >= factionFrom)];
        if (board is null) list.Children.Add(Label("rq-wait", "The clerk is fetching today's board...", _dim[lv], line));
        else if (offers.Count == 0)
            list.Children.Add(Label("rq-none", s_rankTab > myRank
                ? $"No rank {Ranks.Name(s_rankTab)} work today. You need rank {Ranks.Name(s_rankTab)} for these."
                : $"No rank {Ranks.Name(s_rankTab)} work today. The board changes every day.", _dim[lv], line));
        foreach (var o in offers)
        {
            var row = Row($"rq-o{o.Slot}", line, _row);
            string pay = o.Rep > 0 ? $"{o.Cats} cats, {o.Rep} rep" + (factionTab ? $" + {o.Rep} points" + (o.Relation > 0 ? $", relations +{o.Relation}" : "") : "") : $"{o.Cats} cats, no rep (below your rank)";
            string band = o.Band.Length > 0 ? $"{o.Band}:  " : "";
            bool elsewhere = o.Elsewhere.Length > 0;
            row.Children.Add(Label($"rq-ot{o.Slot}", $"  {band}{o.Text}   ·   {pay}", elsewhere ? _dim[lv] : _text[lv], line,
                new UiLength((o.Squads && !o.Locked && !elsewhere ? -230 : -130) * s, 1)));
            // The same job taken at another board (his rule, 2026-12-08): greyed, saying where (hover).
            if (elsewhere)
                row.Children.Add(new UiNode($"rq-oa{o.Slot}", UiNodeKind.Button)
                {
                    Placement = new UiPlacement(120 * s, line),
                    Style = _buttonGrey[lv],
                    Text = "Taken",
                    Action = _hint,
                    Argument = $"You took this from {o.Elsewhere}: abandon it there to take it here.",
                    Pointer = UiPointerEvents.Hover,
                });
            else if (o.Squads && !o.Locked)
            {
                // Squad contracts (his design, 2026-11-30): two clearly different buttons; "Alone" only with exactly one of yours here.
                // "Squad...": opens the squad picker (portraits of yours by the clerk; choose 2 to 10).
                int party = clerk?.Party ?? 0, near = YoursBy(clerk).Count;
                row.Children.Add(Button($"rq-oa{o.Slot}", "Alone", _accept, o.Slot.ToString(), party == 1, 90 * s, lv, false, line));
                row.Children.Add(new UiNode($"rq-osp{o.Slot}") { Placement = new UiPlacement(14 * s, line), Pickable = false });
                row.Children.Add(near >= 2
                    ? Button($"rq-os{o.Slot}", "Squad...", _acceptSquad, o.Slot.ToString(), true, 120 * s, lv, true, line)
                    : new UiNode($"rq-os{o.Slot}", UiNodeKind.Button)
                    {
                        Placement = new UiPlacement(120 * s, line),
                        Style = _buttonGrey[lv],
                        Text = "Squad",
                        Action = _hint,
                        Argument = $"Bring 2 to {GuildSystem.MostParty} of your characters to the clerk to take it as a squad.",
                        Pointer = UiPointerEvents.Hover,
                    });
            }
            else
                row.Children.Add(Button($"rq-oa{o.Slot}", o.Locked ? "Locked" : "Accept", _accept, o.Slot.ToString(), !o.Locked, 120 * s, lv, false, line));
            list.Children.Add(row);
        }
        body.Children.Add(list);

        AddYourQuests(body, view, listH, lv, s, line);
        return w;
    }

    /// <summary>The window's "Your quests" list (both the boards and the store show it): hand in, abandon, rumours (cats or rep), a day more.</summary>
    void AddYourQuests(UiNode body, GuildView view, float listH, int lv, float s, float line)
    {
        body.Children.Add(Label("rq-mine-h", $"Your quests ({view.Quests.Count})", _title[lv], 28 * s));
        var mine = Scroll("rq-mine", listH, line);
        if (view.Quests.Count == 0) mine.Children.Add(Label("rq-mine-none", "None yet. Accept one above.", _dim[lv], line));
        foreach (var q in view.Quests)
        {
            var row = Row($"rq-q{q.Id}", line, _row);
            // General work at any guild clerk; faction work where it was taken; a courier at its destination.
            bool atRep = view.Clerks.GetValueOrDefault(s_clerk)?.Rep == true;
            // (General work at any guild clerk, not at a faction's rep: the button was on there and the hand-in refused - audit L11.)
            bool here = q.Kind == ItemQuestKinds.Courier || (q.General ? !atRep : q.Site == s_site);
            string state = q.Done ? (here ? "done, hand it in" : $"done, hand it in at {q.Town}") : $"{q.Have}/{q.Need}, {Left(q.HoursLeft)}"
                + (here ? "" : $", taken in {q.Town}");
            float extra = (q.RumourCost > 0 ? 184 + 110 : 0) + (q.ExtendCost > 0 ? 150 : 0);
            row.Children.Add(Label($"rq-qt{q.Id}", $"  {RankBand(q.Rank, q.Band)}  {q.Text}   ·   {state}   ·   {q.Cats} cats, {q.Rep} rep",
                q.Done ? _title[Math.Max(0, lv - 1)] : _text[lv], line, new UiLength(-(250 + extra) * s, 1)));
            // A better rumour of where to get the goods, for cats or for guild rep (the clerk's; read again in the journal).
            if (q.RumourCost > 0)
            {
                row.Children.Add(Button($"rq-qr{q.Id}", $"Ask more ({q.RumourCost}c)", _rumour, q.Id.ToString(), true, 184 * s, lv, false, line));
                row.Children.Add(Button($"rq-qrr{q.Id}", $"or {q.RumourRep} rep", _rumourRep, q.Id.ToString(), q.RumourRep <= view.Balance, 110 * s, lv, false, line));
            }
            // A day more (the store's service, once per quest).
            if (q.ExtendCost > 0)
                row.Children.Add(Button($"rq-qe{q.Id}", $"+1 day ({q.ExtendCost} rep)", _extend, q.Id.ToString(), q.ExtendCost <= view.Balance, 150 * s, lv, false, line));
            bool goods = q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find;
            // (Goods: open as soon as anything carried counts, so part of an order can be handed in - audit H8; the pick window says
            // "Hand in part".)
            bool canHand = goods ? here && q.Have > q.Delivered : q.Done && here;
            row.Children.Add(Button($"rq-qh{q.Id}", "Hand in", goods ? _pickOpen : _handIn, q.Id.ToString(), canHand, 120 * s, lv, false, line));
            row.Children.Add(Button($"rq-qx{q.Id}", Armed("abandon:" + q.Id) ? q.AbandonNote : "Abandon", _abandon, q.Id.ToString(), true, 160 * s, lv, Armed("abandon:" + q.Id), line));
            mine.Children.Add(row);
        }
        body.Children.Add(mine);
    }

    /// <summary>
    /// The store window (his design, 2026-11-29: "a window, similar to the hand in, that looks like and works like the store menu"): the faction's
    /// stock as tiles with the items' own pictures (their name when the game has none yet), each with its rank badge and price; hover for what it
    /// is, click to select, then Buy or Reserve. Guild crates and guild maps below. Prices in guild rep (your rank never drops).
    /// </summary>
    UiNode StoreWindow(UiFrameContext f, GuildView view)
    {
        var win = WindowLayout.Place("store", f.Viewport, 620, 600);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s), small = 24 * s;
        var st = view.Store;
        var w = Frame("rq-store", "store", win, $"{st?.FactionName ?? "Guild"} store   ·   guild rep to spend {view.Balance}", _storeClose, out var body);
        if (st is null)
        {
            body.Children.Add(Label("rq-sw-wait", "The clerk is fetching the store's stock...", _dim[lv], line));
            return w;
        }
        string reroll = st.HoursToReroll >= 24 ? $"{st.HoursToReroll / 24:0.#} days" : $"{Math.Max(0, st.HoursToReroll):0} hours";
        body.Children.Add(Label("rq-sw-h", $"New stock in {reroll}   ·   reservations left {st.ReservesLeft}", _dim[lv], small));

        // The tiles: five to a row in a list that scrolls (8 to 20 items, his layout), each the item's picture (kept to its shape), its rank,
        // its price.
        float inner = win.W - 24 - 18;
        int cols = 5;
        float gap = 6 * s, tile = (inner - gap * (cols - 1)) / cols, priceH = 22 * s;
        int rows = Math.Max(1, (st.Items.Count + cols - 1) / cols);
        float fixedH = small + 6 + (line + 6) * 2 + (small + 6) + (st.Maps.Count > 0 ? (small + 6) + st.Maps.Count * (line + 6) : 0);
        float gridH = Math.Max(tile + gap, Math.Min(rows * (tile + gap), win.H - 24 - Math.Max(32, 30 * s) - 18 - fixedH - 12));
        var grid = Scroll("rq-sw-grid", gridH, tile + gap);
        UiNode? rowNode = null;
        int n = 0;
        foreach (var i in st.Items)
        {
            if (n % cols == 0) grid.Children.Add(rowNode = new UiNode($"rq-sw-row{n / cols}") { Placement = new UiPlacement(UiLength.Fill, tile), Flow = UiFlow.Row, Gap = gap, Pickable = false });
            n++;
            var t = new UiNode($"rq-sw-t{i.Slot}")
            {
                Placement = new UiPlacement(tile, tile),
                Style = s_storeSel == i.Slot ? _tileOn : _tile,
                Action = _storeTile,
                Argument = i.Slot.ToString(),
                Pointer = UiPointerEvents.Hover | UiPointerEvents.Release,
                Flow = UiFlow.Absolute,
                Opacity = i.Sold ? 0.45f : 1,
            };
            float pic = tile - priceH - 10 * s;
            // The item's picture as the game's inventory gets it (drawn from its model on request); its name until it is ready.
            bool painted = ItemPictures.Ready(i.Record);
            string? file = painted ? ItemPictures.Prefix + i.Record : StoreIcons.Of(i.Record);
            if (file is not null)
            {
                var facts = RadiantQuestsMod.Items.Items.GetValueOrDefault(i.Record);
                float iw = Math.Max(1, facts?.Width ?? 1), ih = Math.Max(1, facts?.Height ?? 1);
                float pw = pic * Math.Min(1, iw / ih), ph = pic * Math.Min(1, ih / iw);
                t.Children.Add(new UiNode($"rq-sw-i{i.Slot}", UiNodeKind.Image)
                {
                    Image = file,
                    Placement = new UiPlacement(pw, ph, (tile - pw) / 2, 4 * s + (pic - ph) / 2),
                });
            }
            else
                t.Children.Add(new UiNode($"rq-sw-n{i.Slot}", UiNodeKind.Label)
                {
                    Text = i.Name,
                    Style = _text[Math.Max(0, lv - 1)],
                    Placement = new UiPlacement(tile - 12 * s, pic, 6 * s, 4 * s),
                });
            t.Children.Add(new UiNode($"rq-sw-r{i.Slot}", UiNodeKind.Label)
            {
                Text = Ranks.Name(i.Rank),
                Style = _badge,
                Placement = new UiPlacement(28 * s, 20 * s, 3, 3),
            });
            if (i.Qty > 1)
                t.Children.Add(new UiNode($"rq-sw-q{i.Slot}", UiNodeKind.Label)
                {
                    Text = $"x{i.Qty}",
                    Style = _badge,
                    Placement = new UiPlacement(40 * s, 20 * s, Right: 3, Top: 3),
                });
            string price = i.Sold ? "Sold" : i.Reserved ? $"Held · {i.Price - i.Deposit} rep" : $"{i.Price} rep";
            t.Children.Add(new UiNode($"rq-sw-p{i.Slot}", UiNodeKind.Label)
            {
                Text = price,
                Style = _badge,
                Placement = new UiPlacement(UiLength.Fill, priceH, 0, Bottom: 0),
            });
            rowNode!.Children.Add(t);
        }
        body.Children.Add(grid);

        // The selected item: what it is, Buy, Reserve.
        var sel = st.Items.FirstOrDefault(i => i.Slot == s_storeSel);
        var act = Row("rq-sw-act", line);
        if (sel is null)
            act.Children.Add(Label("rq-sw-sel", st.Items.Count == 0 ? "Nothing for sale at your rank right now." : "Click an item to choose it.", _dim[lv], line));
        else
        {
            long due = sel.Price - (sel.Reserved ? sel.Deposit : 0);
            long deposit = (long)Math.Ceiling(sel.Price * 0.1);
            string selGrade = GuildSystem.GradeName(sel.Record, sel.Grade);
            act.Children.Add(Label("rq-sw-sel", $"{(sel.Qty > 1 ? $"{sel.Qty} x " : "")}{sel.Name}{(selGrade.Length > 0 ? $" ({selGrade})" : "")}",
                _title[Math.Max(0, lv - 1)], line, new UiLength(-(200 + 190 + 12) * s, 1)));
            act.Children.Add(Button("rq-sw-buy", sel.Sold ? "Sold" : $"Buy ({due} rep)", _storeBuy, sel.Slot.ToString(), !sel.Sold && due <= view.Balance, 200 * s, lv, false, line));
            act.Children.Add(Button("rq-sw-res", sel.Reserved ? "Held for you" : $"Reserve ({deposit} rep)", _storeReserve, sel.Slot.ToString(),
                !sel.Sold && !sel.Reserved && st.ReservesLeft > 0 && deposit <= view.Balance, 190 * s, lv, sel.Reserved, line));
        }
        body.Children.Add(act);

        // Guild crates, one per rank up to yours.
        body.Children.Add(Label("rq-sw-ch", "Guild crates: a random item of the rank, now and then better", _title[Math.Max(0, lv - 1)], small));
        var crates = Row("rq-sw-crates", line);
        foreach (var c in st.Crates)
            crates.Children.Add(Button($"rq-sw-c{c.Key}", $"{Ranks.Name(int.Parse(c.Key))} · {c.Price}", _storeCrate, c.Key, c.Enabled,
                Math.Min(150 * s, (inner - 6 * (st.Crates.Count - 1)) / Math.Max(1, st.Crates.Count)), lv, false, line));
        body.Children.Add(crates);

        // Guild maps.
        if (st.Maps.Count > 0)
        {
            body.Children.Add(Label("rq-sw-mh", "Guild maps", _title[Math.Max(0, lv - 1)], small));
            foreach (var m in st.Maps)
            {
                var row = Row($"rq-sw-m{m.Key}", line, _row);
                row.Children.Add(Label($"rq-sw-mt{m.Key}", $"  {m.Label}", _text[lv], line, new UiLength(-160 * s, 1)));
                row.Children.Add(Button($"rq-sw-mb{m.Key}", $"Buy ({m.Price})", _storeMap, m.Key, m.Enabled, 150 * s, lv, false, line));
                body.Children.Add(row);
            }
        }
        return w;
    }

    /// <summary>The store tile's tooltip beside the pointer: what the item is, its rank and price, where it comes from.</summary>
    UiNode? StoreTip(GuildView view)
    {
        if (!s_storeOpen || s_storeTip is not { } tip || view.Store?.Items.FirstOrDefault(i => i.Slot == tip.Slot) is not { } i) return null;
        var facts = RadiantQuestsMod.Items.Items.GetValueOrDefault(i.Record);
        var lines = new List<string> { $"{(i.Qty > 1 ? $"{i.Qty} x " : "")}{i.Name}" };
        // The game's own rows for the item (his request: stats and grade as in the store menu), else our short ones.
        if (ItemTooltips.Lines(ItemPictures.Player, i.Record, i.Name, i.Qty, i.Grade, facts?.Weight ?? 0) is { Count: > 0 } game)
            lines.AddRange(game.Skip(1).Take(16).Select(l => l.Value.Length > 0 ? $"{l.Key}: {l.Value}" : l.Key));
        else
        {
            string g = GuildSystem.GradeName(i.Record, i.Grade);
            lines.Add($"{i.Type}{(g.Length > 0 ? $", {g}" : "")}");
            if (facts is not null) lines.Add($"Weight {facts.Weight * Math.Max(1, i.Qty):0.#} kg");
        }
        lines.Add($"Guild store: rank {Ranks.Name(i.Rank)}   ·   "
            + (i.Sold ? "Sold" : i.Reserved ? $"held for you, {i.Price - i.Deposit} rep left to pay ({i.Deposit} paid)" : $"{i.Price} guild rep"));
        if (i.Afar) lines.Add("From afar: not this faction's own goods");
        if (!i.Sold && i.Price - (i.Reserved ? i.Deposit : 0) > view.Balance) lines.Add("Not enough rep yet: reserve it to hold it");
        var box = new UiNode("rq-sw-tip")
        {
            Placement = new UiPlacement(380, 12 + lines.Count * 26, Left: tip.At.X + 18, Top: tip.At.Y + 18),
            Style = _tip,
            Flow = UiFlow.Column,
            Padding = 6,
            Pickable = false,
        };
        int k = 0;
        foreach (var l in lines)
            box.Children.Add(new UiNode($"rq-sw-tl{k++}", UiNodeKind.Label) { Text = l, Style = k == 1 ? _title[1] : _text[1], Placement = new UiPlacement(UiLength.Fill, 24) });
        return box;
    }

    /// <summary>
    /// The mark on one inventory cell while a hand-in's goods are being picked (his idea, 2026-11-25: pick them in the inventory itself):
    /// nothing for items that don't matter; gold for one that counts (a click picks it, again unpicks), bright gold with a check once picked; red
    /// for one that matches but can't go (worn, stolen from this faction, worth too little: hover for why).
    /// </summary>
    UiNode? Cell(UiScreenContext ctx)
    {
        using var timed = Perf.Time("ui cells");
        if (!s_open || ctx.Item is not { } cell || GuildSystem.View is not { } view || !PickShown(view)) return null;
        // The item in this cell now (what it is and where it lies), not the cell's place in a list: a moved or swapped item keeps its mark.
        var it = cell.Item;
        var choice = view.HandIn!.Choices.FirstOrDefault(c => c.Who == cell.Owner.Character && c.Record == it.Record
            && c.Spots.Contains((it.Section, it.X, it.Y)));
        if (choice is null || RadiantQuestsMod.Context?.Folder is not { } folder) return null;
        // One that matches but can't go: red, and hovering it says why (audit M24: worn, stolen, worth too little).
        if (choice.Problem.Length > 0)
            return new UiNode($"rq-cellx-{it.Index}")
            {
                Style = _cellBad,
                Action = _cellPick,
                Argument = "!" + choice.Problem,
                Pointer = UiPointerEvents.Hover,
                Placement = UiPlacement.Fill,
            };
        bool on = s_picks.Contains(choice.Id);
        // The whole cell takes the click (his call, 2026-11-29: click the item, not the circle; marked items are not dragged while picking).
        var root = new UiNode($"rq-cell-{it.Index}") { Pickable = false };
        var dot = new UiNode($"rq-celld-{it.Index}")
        {
            Style = _cellHit,
            Action = _cellPick,
            Argument = choice.Id,
            Pointer = UiPointerEvents.Release,
            Placement = UiPlacement.Fill,
        };
        dot.Children.Add(new UiNode($"rq-cellc-{it.Index}", UiNodeKind.Image)
        {
            Image = System.IO.Path.Combine(folder, on ? "circle-full.png" : "circle-open.png"),
            Placement = new UiPlacement(14, 14, new UiLength(-16, 1), 2),
        });
        root.Children.Add(dot);
        return root;
    }

    /// <summary>
    /// The checks on a trader's stock (his idea, 2026-11-25: "a checkmark in the top right of an item"): every stock item that counts for a running
    /// Supply or Find quest. Gear isn't marked (his call: gear quests needn't point to a shop; its worth also depends on the maker, which the
    /// trade window doesn't tell). The checks don't take the mouse: buying works as usual.
    /// </summary>
    UiNode? TradeMarks(UiScreenContext ctx)
    {
        using var timed = Perf.Time("ui trade marks");
        if (ctx.Snapshot.Trade is not { } trade || GuildSystem.View is not { } view || RadiantQuestsMod.Context?.Folder is not { } folder) return null;
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in view.Quests)
            if (!q.Done && q.Have < q.Need && q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Find)
                wanted.UnionWith(RadiantQuestsMod.Items.MembersOf(q.TargetId));
        if (wanted.Count == 0) return null;
        float columns = Math.Max(1, trade.StockWidth), rows = Math.Max(1, trade.StockHeight);
        var root = new UiNode("rq-trade-marks") { Pickable = false };
        string image = System.IO.Path.Combine(folder, "check.png");
        foreach (var item in trade.Stock)
        {
            if (!wanted.Contains(item.Record) || root.Children.Count >= 120) continue;
            root.Children.Add(new UiNode($"rq-tm-{item.Index}", UiNodeKind.Image)
            {
                Image = image,
                Pickable = false,
                Placement = new UiPlacement(16, 16, new UiLength(-17, (item.X + item.Width) / columns), new UiLength(1, item.Y / rows)),
            });
        }
        return root.Children.Count == 0 ? null : root;
    }

    /// <summary>The hand-in button on the inventory window: "Hand in (picked/needed)", enabled once enough are picked.</summary>
    UiNode? InventoryHandIn(UiScreenContext ctx)
    {
        using var timed = Perf.Time("ui hand-in button");
        if (!s_open || GuildSystem.View is not { } view || !PickShown(view)) return null;
        var hv = view.HandIn!;
        int units = hv.Choices.Where(c => s_picks.Contains(c.Id) && c.Problem.Length == 0).Sum(c => c.Units);
        return Button("rq-inv-give", units >= hv.Need ? $"Hand in ({units}/{hv.Need})" : $"Hand in {units} (part)", _pickGive, "", units >= 1, 170, 1, false, 30);
    }

    /// <summary>Whether the pick window is open now: its list came for the quest it was opened for, and it was not closed here.</summary>
    static bool PickShown(GuildView view) => view.HandIn is { } hv && hv.QuestId == s_pickQuest && s_pickClosed != hv.QuestId
        && view.Quests.Any(q => q.Id == hv.QuestId);

    /// <summary>
    /// The pick window (his rule, 2026-11-24): its own window beside the clerk's (his report: drawn inside the clerk window it fell below the
    /// window's edge and never showed). Choose which goods go; worn ones and ones that don't count say why.
    /// </summary>
    /// <summary>
    /// The squad picker (his design, 2026-11-30, like the hand-in): the portraits of your characters standing by the clerk; click to choose
    /// who takes the contract (2 to 10, all chosen at first). Your others who fight for it anyway cut the pay.
    /// </summary>
    UiNode PartyWindow(UiFrameContext f, GuildView view)
    {
        view.Clerks.TryGetValue(s_clerk, out var clerk);
        var by = YoursBy(clerk);
        var board = view.Boards.GetValueOrDefault(s_site);
        var offer = (s_tab == "faction" ? board?.FactionOffers : board?.Offers)?.FirstOrDefault(o => o.Slot == s_partySlot);
        if (offer is null || offer.Taken) s_partySlot = -1;
        var win = WindowLayout.Place("party", f.Viewport, 560, 330);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s), small = Math.Max(24, 24 * s);
        var w = Frame("rq-party-win", "party", win, "Choose your squad", _partyCancel, out var body);
        int chosen = by.Count(y => s_party.Contains(y.Id));
        var head = Row("rq-party-h", line);
        head.Children.Add(Label("rq-party-t", $"{offer?.Text ?? "Quest"}   ·   {chosen} chosen (2 to {GuildSystem.MostParty})", _title[lv], line, new UiLength(-190 * s, 1)));
        head.Children.Add(Button("rq-party-take", chosen >= 2 ? $"Take with {chosen}" : "Take", _partyTake, "", chosen >= 2, 180 * s, lv, true, line));
        body.Children.Add(head);
        body.Children.Add(Label("rq-party-help", "Click a portrait to add or remove them. The job grows with the squad. Others of yours who fight for it anyway cut the pay.",
            _dim[lv], small));
        float tile = 96 * s, nameH = 22 * s, gap = 8 * s;
        int cols = Math.Max(1, (int)((win.W - 24 * s) / (tile + gap)));
        var grid = Scroll("rq-party-grid", Math.Max(tile + nameH + 10, win.H - 12 * 2 - Math.Max(32, 30 * s) - line - small - 24), tile + nameH + gap);
        UiNode? rowNode = null;
        for (int i = 0; i < by.Count; i++)
        {
            if (i % cols == 0) grid.Children.Add(rowNode = new UiNode($"rq-party-row{i / cols}") { Placement = new UiPlacement(UiLength.Fill, tile + nameH), Flow = UiFlow.Row, Gap = gap, Pickable = false });
            bool on = s_party.Contains(by[i].Id);
            var t = new UiNode($"rq-party-t{i}")
            {
                Placement = new UiPlacement(tile, tile + nameH),
                Style = on ? _tileOn : _tile,
                Action = _partyToggle,
                Argument = by[i].Id.ToString(),
                Pointer = UiPointerEvents.Release,
                Flow = UiFlow.Absolute,
                Opacity = on ? 1 : 0.55f,
            };
            t.Children.Add(new UiNode($"rq-party-p{i}", UiNodeKind.Image)
            {
                PortraitOf = by[i].Id,
                Placement = new UiPlacement(tile - 8 * s, tile - 8 * s, 4 * s, 4 * s),
                Pickable = false,
            });
            t.Children.Add(new UiNode($"rq-party-n{i}", UiNodeKind.Label)
            {
                Text = (on ? "+ " : "") + by[i].Name,
                Style = _text[Math.Max(0, lv - 1)],
                Placement = new UiPlacement(tile - 6 * s, nameH, 3 * s, tile),
                Pickable = false,
            });
            rowNode!.Children.Add(t);
        }
        if (by.Count == 0) grid.Children.Add(Label("rq-party-none", "None of yours stand by the clerk.", _dim[lv], line));
        body.Children.Add(grid);
        return w;
    }

    /// <summary>The hand-in window's own overlay root, on the Popup layer (over the game's windows): empty while it isn't shown (Meitou takes
    /// no null from an overlay: it would fail and be logged every frame).</summary>
    UiNode PickOverlay(UiFrameContext f)
    {
        var root = new UiNode("rq-pick-root") { Placement = UiPlacement.Fill, Pickable = false, Layer = UiOverlayLayer.Popup };
        try
        {
            if (!s_open || s_storeOnly || s_partySlot >= 0 || GuildSystem.View is not { } view || !view.Clerks.ContainsKey(s_clerk) || !PickShown(view)) return root;
            Part(root, "hand-in window", () => PickWindow(f, view), () => { s_pickClosed = s_pickQuest; Send(new CancelHandIn(s_pickQuest) { Tick = Tick }); });
        }
        catch (Exception e)
        {
            RadiantQuestsMod.LogException("the hand-in window", e);
        }
        return root;
    }

    UiNode PickWindow(UiFrameContext f, GuildView view)
    {
        var hv = view.HandIn!;
        var win = WindowLayout.Place("pick", f.Viewport, 460, 120);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s);
        var w = Frame("rq-pick-win", "pick", win, "Hand in goods", _pickCancel, out var body);
        int units = hv.Choices.Where(c => s_picks.Contains(c.Id) && c.Problem.Length == 0).Sum(c => c.Units);
        var head = Row("rq-pick-h", line);
        head.Children.Add(Label("rq-pick-t", $"{hv.Quest}   ·   picked {units} of {hv.Need}", _title[lv], line, new UiLength(-160 * s, 1)));
        head.Children.Add(Button("rq-pick-give", units >= hv.Need ? "Hand in" : "Hand in part", _pickGive, "", units >= 1, 150 * s, lv, false, line));
        body.Children.Add(head);
        body.Children.Add(Label("rq-pick-help", hv.Choices.Any(c => c.Problem.Length == 0)
            ? "Click the items with a yellow circle in your inventory, then Hand in. Fewer than needed is a part delivery: it counts, and the quest can't fail after it."
            : "None of your characters at the clerk carry anything that counts.", _dim[lv], Math.Max(24, 24 * s)));
        return w;
    }

    /// <summary>
    /// The guild side window beside the clerk's (his design, 2026-11-25): the trial now due (entry or rank) with its button, and a rank
    /// reward to pick, from a wide list: every weapon kind, every armour class and slot, a backpack, medical supplies, a purse of cats.
    /// </summary>
    UiNode GuildSideWindow(UiFrameContext f, GuildView view)
    {
        var win = WindowLayout.Place("guildside", f.Viewport, 520, 320);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s), small = Math.Max(24, 24 * s);
        var w = Frame("rq-side", "guildside", win, view.Member ? $"Guild rank {Ranks.Name(view.Rank)}: {GuildSystem.Title(view.Rank)}" : "Join the guild", _close, out var body);
        if (view.TrialDue.Length > 0)
        {
            var row = Row("rq-side-trial", line);
            row.Children.Add(Label("rq-side-tt", view.TrialDue, _text[lv], line, new UiLength(-170 * s, 1)));
            row.Children.Add(Button("rq-side-tb", "Take the trial", _trial, "", true, 160 * s, lv, false, line));
            body.Children.Add(row);
            body.Children.Add(Label("rq-side-th", "Win it and hand it in here. Failing or giving it up costs nothing.", _dim[lv], small));
        }
        if (view.RewardsDue.Count > 0)
        {
            int rank = view.RewardsDue[0];
            body.Children.Add(Label("rq-side-rh", $"Rank {Ranks.Name(rank)} reward: pick one (gear comes at a grade for the rank).", _title[lv], line));
            var list = Scroll("rq-side-rl", Math.Max(line * 3, win.H - 12 * 2 - Math.Max(32, 30 * s) - line * 2 - small - 12), line);
            foreach (var group in new[] { "Weapon", "Armour", "Other" })
            {
                var picks = view.RewardChoices.Where(c => c.Group == group).ToList();
                for (int i = 0; i < picks.Count; i += 3)
                {
                    var row = Row($"rq-side-r{group}{i}", line);
                    row.Children.Add(Label($"rq-side-rg{group}{i}", i == 0 ? group : "", _dim[lv], line, new UiLength(90 * s, 0)));
                    foreach (var c in picks.Skip(i).Take(3))
                        row.Children.Add(Button($"rq-side-rc-{c.Key}", Armed($"reward:{rank}|{c.Key}") ? "Sure? Take it" : c.Label, _reward, $"{rank}|{c.Key}", true, 170 * s, lv, Armed($"reward:{rank}|{c.Key}"), line));
                    list.Children.Add(row);
                }
            }
            body.Children.Add(list);
        }
        return w;
    }

    /// <summary>
    /// The quest journal (key G, or click the tracker's title): every quest you hold, two lines each (what, how far, time; for whom, where,
    /// pay), with Abandon, in a list that scrolls. Handing in still needs a clerk.
    /// </summary>
    UiNode Journal(UiFrameContext f, GuildView view)
    {
        var win = WindowLayout.Place("journal", f.Viewport, 560, 300);
        int lv = win.Font;
        float s = win.Scale, line = Math.Max(30, 30 * s), small = 26 * s;
        var w = Frame("rq-journal", "journal", win, $"Guild quests  -  rank {Ranks.Name(view.Rank)}{(view.Member ? $", {GuildSystem.Title(view.Rank)}" : "")}   ·   {view.Quests.Count} taken", _journal, out var body);
        float headH = Math.Max(32, 30 * s);
        var list = Scroll("rq-j-list", Math.Max(60, win.H - 12 * 2 - headH - 6 - 18 - 6), line + small + 12);
        if (view.Quests.Count == 0) list.Children.Add(Label("rq-j-none", "No quests. Talk to a Guild Clerk at a guild hall or outpost (right click > Adventurers' Guild).", _dim[lv], line));
        foreach (var q in view.Quests)
        {
            bool rumour = q.Rumour.Length > 0 && !q.Done;
            var box = new UiNode($"rq-j{q.Id}") { Placement = new UiPlacement(UiLength.Fill, line + small * (rumour ? 2 : 1) + 10), Flow = UiFlow.Column, Style = _row, Padding = 4 };
            string state = q.Done ? "done: hand it in at a guild clerk" : $"{q.Have}/{q.Need}   ·   {Left(q.HoursLeft)}";
            var top = Row($"rq-j{q.Id}a", line);
            bool marked = q.Targets.Count > 0 && !q.Done;
            top.Children.Add(Label($"rq-j{q.Id}t", $"  {RankBand(q.Rank, q.Band)}   {q.Text}   ·   {state}", q.Done ? _title[Math.Max(0, lv - 1)] : _text[lv], line,
                new UiLength(-(marked ? 256 : 130) * s, 1)));
            if (marked)
                top.Children.Add(Button($"rq-j{q.Id}h", q.MarkersHidden ? "Show" : "Hide", _hide, q.Id.ToString(), true, 120 * s, lv, q.MarkersHidden, line));
            top.Children.Add(Button($"rq-j{q.Id}x", Armed("abandon:" + q.Id) ? q.AbandonNote : "Abandon", _abandon, q.Id.ToString(), true, 160 * s, lv, Armed("abandon:" + q.Id), line));
            box.Children.Add(top);
            string who = q.General ? $"Guild work, taken in {q.Town}" : $"For {q.GiverName}, taken in {q.Town}";
            string pay = $"{q.Cats} cats, {q.Rep} rep" + (q.General ? "" : $" + {q.Rep} points" + (q.Relation > 0 ? $", relations +{q.Relation}" : ""));
            // Quests found by rumour (goods, and fights whose markers show only when close) say what was heard instead.
            bool items = q.Kind is ItemQuestKinds.Supply or ItemQuestKinds.Gear or ItemQuestKinds.Find || q.Rumour.Length > 0;
            string where = q.Done || items ? "" : q.Targets.Count > 0 ? (q.MarkersHidden ? "   ·   markers hidden" : "   ·   marked on the map")
                : "   ·   none found nearby (abandoning is free)";
            box.Children.Add(Label($"rq-j{q.Id}d", $"      {who}   ·   {pay}{where}", _dim[lv], small));
            if (rumour) box.Children.Add(Label($"rq-j{q.Id}r", $"      Heard: {q.Rumour}" + (q.RumourCost > 0 ? "  (a clerk can tell you more)" : ""), _dim[lv], small));
            list.Children.Add(box);
        }
        body.Children.Add(list);
        return w;
    }

    /// <summary>"D, Hard" (just the rank for an older quest with no difficulty).</summary>
    static string RankBand(int rank, string band) => band.Length > 0 ? $"{Ranks.Name(rank)}, {band}" : Ranks.Name(rank);

    #endregion

    #region Helpers

    static string Left(double hours)
    {
        if (double.IsInfinity(hours)) return "no time limit";
        if (hours <= 0) return "out of time";
        int h = (int)Math.Ceiling(hours);
        return h >= 24 ? $"{h / 24}d {h % 24}h left" : $"{h}h left";
    }

    static UiNode Row(string id, float height, string style = "") =>
        new(id) { Placement = new UiPlacement(UiLength.Fill, height), Flow = UiFlow.Row, Gap = 6, Style = style };

    static UiNode Scroll(string id, float height, float step) =>
        new(id, UiNodeKind.ScrollView) { Placement = new UiPlacement(UiLength.Fill, height), Flow = UiFlow.Column, Gap = 4, ScrollStep = Math.Max(8, step) };

    static UiNode Label(string id, string text, string style, float height, UiLength? width = null) => new(id, UiNodeKind.Label)
    {
        Placement = new UiPlacement(width ?? UiLength.Fill, height),
        Style = style,
        Text = text,
    };

    UiNode Button(string id, string text, string action, string argument, bool enabled, float width, int font, bool on = false, float height = 30) =>
        new(id, UiNodeKind.Button)
        {
            Placement = new UiPlacement(width, height),
            Style = on ? _buttonOn[font] : _button[font],
            Text = text,
            Action = enabled ? action : "",
            Argument = argument,
            Enabled = enabled,
        };

    /// <summary>A small handle: drags (moving, resizing) with <paramref name="drag"/>, else a plain click (text size).</summary>
    UiNode Grip(string id, string text, string action, string argument, float width, float height, bool drag = false, UiPlacement? at = null) =>
        new(id, UiNodeKind.Button)
        {
            Placement = at ?? new UiPlacement(width, height),
            Style = _grip,
            Text = text,
            Action = action,
            Argument = argument,
            Pointer = drag ? UiPointerEvents.Drag | UiPointerEvents.Release : UiPointerEvents.None,
        };

    #endregion
}
