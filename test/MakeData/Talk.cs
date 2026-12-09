// Radiant Quests data file maker: the guild's own conversations (dialogue framework, 2026-12-02). GPLv3 or later.
// A Kenshi dialogue tree on the hall secretary (its squad's "dialog leader"):
//   greeting -> "What work do you have?" -> the ranks the board has work of -> that rank's offers (the list scrolls) -> take;
//            -> "I want to join the guild." / "I've earned a higher rank. Test me." (when that trial is due) -> the trial;
//            -> "I want to give up my trial." (while one runs);
//            -> goodbye.
// The offers' text is put in live by the mod (a shown-text source keyed by the reply's id); which lines show and what choosing them does are
// the mod's dialogue codes (TalkIds). Our own records only: no base-game dialogue is changed, so other dialogue mods can't collide with it.
using Meitou.Data.Fcs;
using RadiantQuests.Talk;

static class Talk
{
    const int Me = 0, Target = 1;   // TalkerEnum: the NPC, the player character
    const int PlayerTalkToMe = 1;   // EventTriggerEnum

    /// <summary>The rank letters, E to SS (the rank replies' words).</summary>
    static readonly string[] RankNames = ["E", "D", "C", "B", "A", "S", "SS"];

    public static List<FcsRecord> Records()
    {
        var records = new List<FcsRecord>();
        FcsRecord Line(string id, string name, int speaker, string text, params string[] children)
        {
            var r = new FcsRecord { RecordType = FcsRecordType.DialogueLine, Name = name, StringId = id };
            r.Ints["speaker"] = speaker;
            r.Strings["text0"] = text;
            if (children.Length > 0) r.References["lines"] = [.. children.Select(c => new FcsReference(c, 0, 0, 0))];
            records.Add(r);
            return r;
        }
        static void When(FcsRecord line, string condition, int value = 1) => line.References["conditions"] = [new FcsReference(condition, value, 0, 0)];
        static void Does(FcsRecord line, string action, int value = 0) => line.References["effects"] = [new FcsReference(action, value, 0, 0)];

        var pkg = new FcsRecord { RecordType = FcsRecordType.DialoguePackage, Name = "RQ guild secretary", StringId = TalkIds.Package };
        pkg.References["dialogs"] = [new FcsReference(TalkIds.Root, PlayerTalkToMe, 0, 0)];
        records.Add(pkg);

        var root = new FcsRecord { RecordType = FcsRecordType.Dialogue, Name = "RQ guild secretary talk", StringId = TalkIds.Root };
        root.Ints["score bonus"] = 100;   // ours first, over anything else the bar crew answers with
        root.References["lines"] = [new FcsReference(TalkIds.Greeting, 0, 0, 0)];
        records.Add(root);

        // The greeting and its choices (hand-ins first: his decision #1, 2026-12-07).
        string[] greetChoices = [TalkIds.WorkDoneReply, .. TalkIds.GoodsReplies, TalkIds.AskWork, TalkIds.JoinReply, TalkIds.RankTrialReply,
            TalkIds.GiveUpReply, TalkIds.Goodbye];
        Line(TalkIds.Greeting, "RQ greeting", Me, "Welcome to the Adventurers' Guild. Looking for work?", greetChoices);

        // Hand-ins by talk: every finished fight and courier job at once ("I've finished some work."), and one line per goods job ready
        // ("About the job: Bring 5 Hemp (5/5)", the text from the game) that opens the inventory pick window for it.
        var workDone = Line(TalkIds.WorkDoneReply, "RQ work done", Target, "I've finished some work.", TalkIds.WorkPaid, TalkIds.WorkNotPaid);
        When(workDone, TalkIds.CondWorkDone);
        Does(workDone, TalkIds.ActHandInWork);
        records.Add(Condition(TalkIds.CondWorkDone, "RQ work done", TalkIds.WorkDone, tag: 0));
        When(Line(TalkIds.WorkPaid, "RQ work paid", Me, "Good work. Here's what the guild owes you. Anything else?", greetChoices), TalkIds.CondTookIt, 1);
        When(Line(TalkIds.WorkNotPaid, "RQ work not paid", Me, "Not so fast. That isn't finished.", greetChoices), TalkIds.CondRefused, 0);
        for (int k = 0; k < TalkIds.GoodsReplies.Length; k++)
        {
            var goods = Line(TalkIds.GoodsReplies[k], $"RQ hand in goods {k + 1}", Target, $"(goods {k + 1})", TalkIds.HandInShow);
            When(goods, TalkIds.GoodsConditions[k]);
            Does(goods, TalkIds.ActHandInGoods, k);
            records.Add(Condition(TalkIds.GoodsConditions[k], $"RQ goods {k + 1} ready", TalkIds.GoodsReady, tag: k));
        }
        Line(TalkIds.HandInShow, "RQ hand in show", Me, "Let's see what you've brought.");

        // Work: which rank, then that rank's offers.
        Does(Line(TalkIds.AskWork, "RQ ask work", Target, "What work do you have?", TalkIds.WorkIntro), TalkIds.ActOpenWork, 1);
        string[] rankChoices = [.. TalkIds.RankReplies, TalkIds.NothingForMe];
        Line(TalkIds.WorkIntro, "RQ work intro", Me, "What sort? The board's sorted by how dangerous the work is.", rankChoices);
        for (int k = 0; k < TalkIds.RankReplies.Length; k++)
        {
            var reply = Line(TalkIds.RankReplies[k], $"RQ rank {RankNames[k]}", Target, $"Rank {RankNames[k]} work.",
                TalkIds.RankAllowedLine, TalkIds.RankLockedLine);
            When(reply, TalkIds.RankConditions[k]);
            Does(reply, TalkIds.ActPickRank, k);
            records.Add(Condition(TalkIds.RankConditions[k], $"RQ rank {RankNames[k]} offered", TalkIds.RankOffered, tag: k));
        }
        string[] offerChoices = [.. TalkIds.Offers, .. TalkIds.SquadOffers, TalkIds.SomethingElse, TalkIds.NothingForMe];
        When(Line(TalkIds.RankAllowedLine, "RQ rank allowed", Me, "Here's what's on the board.", offerChoices), TalkIds.CondRankAllowed, 1);
        When(Line(TalkIds.RankLockedLine, "RQ rank locked", Me, "That's above your standing. Prove yourself on lighter work first.", rankChoices),
            TalkIds.CondRankLocked, 0);
        records.Add(Condition(TalkIds.CondRankAllowed, "RQ rank allowed", TalkIds.RankAllowed, tag: 0));
        records.Add(Condition(TalkIds.CondRankLocked, "RQ rank locked", TalkIds.RankAllowed, tag: 0));
        Line(TalkIds.SomethingElse, "RQ something else", Target, "Something else.", TalkIds.WorkIntro);
        for (int k = 0; k < TalkIds.Offers.Length; k++)
        {
            // Solo (no squad possible here): taken at once.
            var offer = Line(TalkIds.Offers[k], $"RQ offer {k + 1}", Target, $"(offer {k + 1})", TalkIds.TakeYes, TalkIds.TakeNo);
            offer.References["conditions"] = [new FcsReference(TalkIds.OfferConditions[k], 1, 0, 0), new FcsReference(TalkIds.SquadConditions[k], 0, 0, 0)];
            Does(offer, TalkIds.ActTake, k);
            records.Add(Condition(TalkIds.OfferConditions[k], $"RQ offer {k + 1} open", TalkIds.OfferOpen, tag: k));
            // A squad could go: asked "Just you, or the lot of you?".
            var squad = Line(TalkIds.SquadOffers[k], $"RQ offer {k + 1} squad", Target, $"(offer {k + 1})", TalkIds.SquadAsk);
            squad.References["conditions"] = [new FcsReference(TalkIds.OfferConditions[k], 1, 0, 0), new FcsReference(TalkIds.SquadConditions[k], 1, 0, 0)];
            Does(squad, TalkIds.ActPickOffer, k);
            records.Add(Condition(TalkIds.SquadConditions[k], $"RQ offer {k + 1} squad possible", TalkIds.SquadPossible, tag: k));
        }
        // The answer follows the take (the effect runs before the answer is picked): taken, or refused (the guild's message says why).
        // (His design, 2026-12-07: the talk stays open, back at that rank's list, the job just taken gone from it.)
        When(Line(TalkIds.TakeYes, "RQ take yes", Me, "Then it's yours. Don't make the guild regret it. Anything else?", offerChoices), TalkIds.CondTookIt, 1);
        When(Line(TalkIds.TakeNo, "RQ take no", Me, "Not that one. Not for you, not yet.", offerChoices), TalkIds.CondRefused, 0);
        records.Add(Condition(TalkIds.CondTookIt, "RQ took it", TalkIds.TookIt, tag: 0));
        records.Add(Condition(TalkIds.CondRefused, "RQ refused", TalkIds.TookIt, tag: 0));

        Line(TalkIds.SquadAsk, "RQ squad ask", Me, "Just you, or the lot of you?", TalkIds.JustMe, TalkIds.AllOfUs);
        Does(Line(TalkIds.JustMe, "RQ just me", Target, "Just me.", TalkIds.TakeYes, TalkIds.TakeNo), TalkIds.ActTakeChosen);
        // "All of us." (his design, 2026-12-07): the usual crew (last time's squad, all of them here) at once, or the picker.
        Line(TalkIds.AllOfUs, "RQ all of us", Target, "All of us.", TalkIds.SquadWho);
        Line(TalkIds.SquadWho, "RQ squad who", Me, "The same lot as last time, or others?", TalkIds.UsualCrew, TalkIds.LetMeChoose);
        var usual = Line(TalkIds.UsualCrew, "RQ usual crew", Target, "The usual crew.", TalkIds.TakeYes, TalkIds.TakeNo);
        When(usual, TalkIds.CondUsualHere);
        Does(usual, TalkIds.ActTakeUsual);
        records.Add(Condition(TalkIds.CondUsualHere, "RQ usual crew here", TalkIds.UsualHere, tag: 0));
        Does(Line(TalkIds.LetMeChoose, "RQ let me choose", Target, "Let me choose.", TalkIds.ChooseWho), TalkIds.ActPartyPick);
        Line(TalkIds.ChooseWho, "RQ choose who", Me, "Choose who goes, then. I'll put the names down.");

        // Trials (his request, 2026-12-02: a line for the trial, and giving it up through the clerk).
        var join = Line(TalkIds.JoinReply, "RQ join", Target, "I want to join the guild.", TalkIds.TrialYes, TalkIds.TrialNo);
        When(join, TalkIds.CondJoinDue);
        Does(join, TalkIds.ActTakeTrial);
        records.Add(Condition(TalkIds.CondJoinDue, "RQ entry trial due", TalkIds.TrialDueKind, tag: 1));
        var rankTrial = Line(TalkIds.RankTrialReply, "RQ rank trial", Target, "I've earned a higher rank. Test me.", TalkIds.TrialYes, TalkIds.TrialNo);
        When(rankTrial, TalkIds.CondRankTrialDue);
        Does(rankTrial, TalkIds.ActTakeTrial);
        records.Add(Condition(TalkIds.CondRankTrialDue, "RQ rank trial due", TalkIds.TrialDueKind, tag: 2));
        When(Line(TalkIds.TrialYes, "RQ trial yes", Me, "Then prove it. Do this one right and the guild will know your name."), TalkIds.CondTookIt, 1);
        When(Line(TalkIds.TrialNo, "RQ trial no", Me, "I've nothing to test you with today. Ask at another hall or outpost."),
            TalkIds.CondRefused, 0);
        var giveUp = Line(TalkIds.GiveUpReply, "RQ give up trial", Target, "I want to give up my trial.", TalkIds.GiveUpAnswer);
        When(giveUp, TalkIds.CondTrialRunning);
        Does(giveUp, TalkIds.ActGiveUpTrial);
        records.Add(Condition(TalkIds.CondTrialRunning, "RQ trial running", TalkIds.TrialRunning, tag: 0));
        Line(TalkIds.GiveUpAnswer, "RQ give up answer", Me, "So be it. Come back when you're ready.");

        Line(TalkIds.NothingForMe, "RQ nothing", Target, "Nothing for me today.", TalkIds.ComeBack);
        Line(TalkIds.ComeBack, "RQ come back", Me, "Come back when you're ready.");
        Line(TalkIds.Goodbye, "RQ goodbye", Target, "Goodbye.", TalkIds.Farewell);
        Line(TalkIds.Farewell, "RQ farewell", Me, "Safe travels.");

        records.Add(Action(TalkIds.ActOpenWork, "RQ open work", effect: TalkIds.OpenWork));
        records.Add(Action(TalkIds.ActTake, "RQ take offer", effect: TalkIds.TakeOffer));
        records.Add(Action(TalkIds.ActPickRank, "RQ pick rank", effect: TalkIds.PickRank));
        records.Add(Action(TalkIds.ActTakeTrial, "RQ take trial", effect: TalkIds.TakeTrial));
        records.Add(Action(TalkIds.ActGiveUpTrial, "RQ give up trial", effect: TalkIds.GiveUpTrial));
        records.Add(Action(TalkIds.ActPickOffer, "RQ pick offer", effect: TalkIds.PickOffer));
        records.Add(Action(TalkIds.ActTakeChosen, "RQ take chosen", effect: TalkIds.TakeChosen));
        records.Add(Action(TalkIds.ActPartyPick, "RQ party pick", effect: TalkIds.PartyPick));
        records.Add(Action(TalkIds.ActTakeUsual, "RQ take usual crew", effect: TalkIds.TakeUsual));
        records.Add(Action(TalkIds.ActHandInGoods, "RQ hand in goods", effect: TalkIds.HandInGoods));
        records.Add(Action(TalkIds.ActHandInWork, "RQ hand in work", effect: TalkIds.HandInWork));
        return records;
    }

    /// <summary>A condition record: our code, asked about the NPC (who = T_ME), with its tag.</summary>
    static FcsRecord Condition(string id, string name, int code, int tag)
    {
        var r = new FcsRecord { RecordType = FcsRecordType.DialogAction, Name = name, StringId = id };
        r.Ints["condition name"] = code;
        r.Ints["compare by"] = 0;
        r.Ints["who"] = Me;
        r.Ints["tag"] = tag;
        return r;
    }

    static FcsRecord Action(string id, string name, int effect)
    {
        var r = new FcsRecord { RecordType = FcsRecordType.DialogAction, Name = name, StringId = id };
        r.Ints["action name"] = effect;
        return r;
    }
}
