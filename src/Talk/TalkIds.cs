// Radiant Quests for Meitou. GPLv3 or later.
// The guild's own conversations (dialogue framework, 2026-12-02): the record ids in RadiantQuests.mod (made by test\MakeData) and the dialogue
// codes the mod answers. Shared by the mod and the data maker, so the two never disagree.
namespace RadiantQuests.Talk;

public static class TalkIds
{
    /// <summary>Our record ids (1-7 are the parcel, the guild's faction, the hall's town and crews).</summary>
    public const string Package = "8-RadiantQuests.mod", Root = "9-RadiantQuests.mod", Greeting = "10-RadiantQuests.mod",
        AskWork = "11-RadiantQuests.mod", WorkIntro = "12-RadiantQuests.mod", TakeYes = "16-RadiantQuests.mod",
        NothingForMe = "17-RadiantQuests.mod", ComeBack = "18-RadiantQuests.mod", Goodbye = "19-RadiantQuests.mod", Farewell = "20-RadiantQuests.mod",
        ActOpenWork = "22-RadiantQuests.mod", ActTake = "23-RadiantQuests.mod",
        TakeNo = "26-RadiantQuests.mod", CondTookIt = "27-RadiantQuests.mod", CondRefused = "28-RadiantQuests.mod";

    /// <summary>The offer replies, one per slot (their text is the offer, shown live: GuildUi's text source). The dialogue list scrolls.</summary>
    public static readonly string[] Offers =
        ["13-RadiantQuests.mod", "14-RadiantQuests.mod", "15-RadiantQuests.mod",
         "29-RadiantQuests.mod", "30-RadiantQuests.mod", "31-RadiantQuests.mod", "32-RadiantQuests.mod", "33-RadiantQuests.mod"];

    /// <summary>The offer slots' conditions (one record each: the slot is the record's tag).</summary>
    public static readonly string[] OfferConditions =
        ["21-RadiantQuests.mod", "24-RadiantQuests.mod", "25-RadiantQuests.mod",
         "34-RadiantQuests.mod", "35-RadiantQuests.mod", "36-RadiantQuests.mod", "37-RadiantQuests.mod", "38-RadiantQuests.mod"];

    /// <summary>The rank replies (E to SS) and their conditions (the board has work of that rank: the rank is the tag).</summary>
    public static readonly string[] RankReplies =
        ["39-RadiantQuests.mod", "40-RadiantQuests.mod", "41-RadiantQuests.mod", "42-RadiantQuests.mod", "43-RadiantQuests.mod",
         "44-RadiantQuests.mod", "45-RadiantQuests.mod"];
    public static readonly string[] RankConditions =
        ["46-RadiantQuests.mod", "47-RadiantQuests.mod", "48-RadiantQuests.mod", "49-RadiantQuests.mod", "50-RadiantQuests.mod",
         "51-RadiantQuests.mod", "52-RadiantQuests.mod"];

    /// <summary>A rank picked: its work (within your standing) or a refusal; their conditions; the pick's action; "Something else".</summary>
    public const string RankAllowedLine = "53-RadiantQuests.mod", RankLockedLine = "54-RadiantQuests.mod", CondRankAllowed = "55-RadiantQuests.mod",
        CondRankLocked = "56-RadiantQuests.mod", ActPickRank = "57-RadiantQuests.mod", SomethingElse = "58-RadiantQuests.mod";

    /// <summary>Trials: join / be tested for a rank (conditions: the trial due), the take action and the answers; giving one up.</summary>
    public const string JoinReply = "59-RadiantQuests.mod", CondJoinDue = "60-RadiantQuests.mod", ActTakeTrial = "61-RadiantQuests.mod",
        TrialYes = "62-RadiantQuests.mod", TrialNo = "63-RadiantQuests.mod", RankTrialReply = "64-RadiantQuests.mod",
        CondRankTrialDue = "65-RadiantQuests.mod", GiveUpReply = "66-RadiantQuests.mod", CondTrialRunning = "67-RadiantQuests.mod",
        ActGiveUpTrial = "68-RadiantQuests.mod", GiveUpAnswer = "69-RadiantQuests.mod";

    /// <summary>
    /// Squad or solo (his design, 2026-12-02: asked only when it matters): each offer slot's second reply, shown instead of the first when the
    /// quest takes a squad and others of yours stand by the clerk (same live text); its condition; "Just you, or the lot of you?", "Just me.",
    /// "All of us." and "Choose who goes, then." (the portrait picker opens: who goes is chosen every time); the actions.
    /// </summary>
    public static readonly string[] SquadOffers =
        ["70-RadiantQuests.mod", "71-RadiantQuests.mod", "72-RadiantQuests.mod", "73-RadiantQuests.mod", "74-RadiantQuests.mod",
         "75-RadiantQuests.mod", "76-RadiantQuests.mod", "77-RadiantQuests.mod"];
    public static readonly string[] SquadConditions =
        ["78-RadiantQuests.mod", "79-RadiantQuests.mod", "80-RadiantQuests.mod", "81-RadiantQuests.mod", "82-RadiantQuests.mod",
         "83-RadiantQuests.mod", "84-RadiantQuests.mod", "85-RadiantQuests.mod"];
    public const string SquadAsk = "86-RadiantQuests.mod", JustMe = "87-RadiantQuests.mod", AllOfUs = "88-RadiantQuests.mod",
        ChooseWho = "89-RadiantQuests.mod", ActPickOffer = "90-RadiantQuests.mod", ActTakeChosen = "91-RadiantQuests.mod",
        ActPartyPick = "92-RadiantQuests.mod";

    /// <summary>"All of us." then (his design, 2026-12-07): the clerk asks which; "The usual crew." (last time's squad, when all are here) takes
    /// it at once, "Let me choose." opens the picker. Ids after the hall styles' 100-199.</summary>
    public const string SquadWho = "200-RadiantQuests.mod", UsualCrew = "201-RadiantQuests.mod", LetMeChoose = "202-RadiantQuests.mod",
        CondUsualHere = "203-RadiantQuests.mod", ActTakeUsual = "204-RadiantQuests.mod";

    /// <summary>Hand-ins by talk (his decision #1, 2026-12-07): a line per goods job ready to hand in (the pick window opens for it), and one
    /// line for every finished fight and courier job at once.</summary>
    public static readonly string[] GoodsReplies = ["205-RadiantQuests.mod", "206-RadiantQuests.mod", "207-RadiantQuests.mod", "208-RadiantQuests.mod"];
    public static readonly string[] GoodsConditions = ["209-RadiantQuests.mod", "210-RadiantQuests.mod", "211-RadiantQuests.mod", "212-RadiantQuests.mod"];
    public const string ActHandInGoods = "213-RadiantQuests.mod", HandInShow = "214-RadiantQuests.mod", WorkDoneReply = "215-RadiantQuests.mod",
        CondWorkDone = "216-RadiantQuests.mod", ActHandInWork = "217-RadiantQuests.mod", WorkPaid = "218-RadiantQuests.mod",
        WorkNotPaid = "219-RadiantQuests.mod";

    /// <summary>The last record id used (the data file's NextId is this + 1). 93-95: the guild outpost (Halls.HallsPhase.Outpost*); 100-199 the
    /// hall styles (HallRules.LastRecordId); 200-204 the remembered squad's lines; 205-219 hand-ins by talk.</summary>
    public const int LastId = 219;

    /// <summary>
    /// Dialogue codes (Meitou: a code another mod already holds refuses this mod as a whole, so they sit in an unusual range).
    /// Conditions: an offer in slot <c>tag</c>; the take just made went through; work of rank <c>tag</c> on the board; the rank picked is within
    /// your standing; a trial of kind <c>tag</c> (1 entry, 2 rank) is due; a trial is running.
    /// Effects: put the clerk's work up; take the offer in slot val0; pick rank val0; take the trial due; give up the running trial.
    /// </summary>
    public const int OfferOpen = 47301, TookIt = 47302, RankOffered = 47303, RankAllowed = 47304, TrialDueKind = 47305, TrialRunning = 47306,
        SquadPossible = 47307, UsualHere = 47308, GoodsReady = 47309, WorkDone = 47321;
    public const int OpenWork = 47310, TakeOffer = 47311, PickRank = 47312, TakeTrial = 47313, GiveUpTrial = 47314, PickOffer = 47315,
        TakeChosen = 47316, PartyPick = 47317, TakeUsual = 47318, HandInGoods = 47319, HandInWork = 47320;
}
