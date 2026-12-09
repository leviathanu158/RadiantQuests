// Radiant Quests for Meitou. GPLv3 or later.
// Hall or factions (his design with mine, 2026-12-08). A job a guild hall's board and nearby faction representatives' boards could all offer
// rolls its home each period, the same answer whichever board is made first: the hall, or "the factions" (every rep board that can offer it;
// repeats there are allowed, taking it at one greys it out at the others). How likely the factions take it follows how much a faction would
// care: the largest single bounty it has on the people (not the sum, and not merely having one: most bandits do). A faction's own war enemies
// never reach a hall at all (General work is only for the commonly hated), so this only decides the shared work.
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;

namespace RadiantQuests;

public sealed partial class GuildSystem
{
    /// <summary>Per squad template, per booking faction: the largest bounty one of its people carries (record data, chance-weighted).</summary>
    readonly Dictionary<string, Dictionary<int, int>> _templateBounty = new(StringComparer.Ordinal);

    /// <summary>The faction whose book a bounty from <paramref name="faction"/> goes into: its legal system, else itself if it books bounties.</summary>
    int Booking(int faction)
    {
        if (faction < 0 || faction >= _data.Factions.Count) return -1;
        var fd = _data.Factions[faction];
        int legal = fd.LegalSystem is { } l ? _data.FactionIndex(l) : -1;
        return legal >= 0 ? legal : fd.BooksBounties ? faction : -1;
    }

    /// <summary>The largest bounty from booking faction <paramref name="booking"/> on one of template <paramref name="template"/>'s people.</summary>
    int TemplateBounty(string template, int booking)
    {
        if (booking < 0) return 0;
        if (!_templateBounty.TryGetValue(template, out var byFaction))
        {
            byFaction = [];
            _templateBounty[template] = byFaction;
            var db = RadiantQuestsMod.Context?.Data;
            if (db?.Find(template) is { Type: FcsRecordType.SquadTemplate } rec)
            {
                SquadTemplate t;
                try { t = SquadTemplate.From(rec); }
                catch { return 0; }
                var ids = new List<string>();
                if (t.Leader is { } ld) ids.Add(ld.Id);
                ids.AddRange(t.Squad.Concat(t.Squad2).Concat(t.ChooseFrom).Select(x => x.Id));
                foreach (var id in ids.Distinct(StringComparer.Ordinal))
                {
                    if (db.Find(id) is not { Type: FcsRecordType.Character } person) continue;
                    int chance = IntOf(person, "bounty chance"), amount = IntOf(person, "bounty amount");
                    if (chance <= 0 || amount <= 0) continue;
                    // (A bounty most of them never carry counts for less: full from a 50% chance up.)
                    int value = (int)Math.Round(amount * Math.Min(1.0, chance / 50.0));
                    var refs = person.GetReferences("bounty factions");
                    var listed = refs.Count == 0 ? [_data.FactionIndex("defaultEmpireFactionSID")] : refs.Select(r => _data.FactionIndex(r.TargetStringId)).ToList();
                    foreach (int f in listed)
                        if (Booking(f) is var b && b >= 0) byFaction[b] = Math.Max(byFaction.GetValueOrDefault(b), value);
                }
            }
        }
        return byFaction.GetValueOrDefault(booking);
    }

    static int IntOf(GameRecord r, string key) => r.Ints.TryGetValue(key, out int v) ? v : r.Floats.TryGetValue(key, out float f) ? (int)MathF.Round(f) : 0;

    /// <summary>The squad templates of the people a job is about (none for animals and item work).</summary>
    IEnumerable<string> TemplatesOf(World world, Offer o)
    {
        int camp = o.Kind == LairQuest.KindId ? (int)o.PlatoonKey : o.Kind == ItemQuestKinds.Recover ? o.DestSite : -1;
        if (camp >= 0 && camp < _data.Sites.Count)
        {
            var site = _data.Sites[camp];
            return (site.Replacement ?? site.Town).Residents.Select(l => l.Id);
        }
        if (o.PlatoonKey != 0 && Access.Groups(world).FirstOrDefault(g => g.Key == o.PlatoonKey) is { } g) return [g.TemplateId];
        return [];
    }

    /// <summary>How much faction <paramref name="faction"/> cares about a job: the largest bounty it has on one of the people.</summary>
    int Care(World world, Offer o, int faction)
    {
        int b = Booking(faction);
        if (b < 0) return 0;
        // (For the brought-in fallback the ordinary template is the one with the least bounty from this faction.)
        if (o.PlatoonKey == 0 && o.Kind is Catalog.Cull or GroupQuest.KindId or CaptureQuest.KindId && Cat.CullTemplates.TryGetValue(o.TargetId, out var all) && all.Count > 0)
            return all.Min(t => TemplateBounty(t, b));
        int most = 0;
        foreach (var t in TemplatesOf(world, o)) most = Math.Max(most, TemplateBounty(t, b));
        return most;
    }

    /// <summary>The chance the factions take a job a faction cares about this much (settings: his table, 2026-12-08).</summary>
    static double FactionShare(int care)
    {
        var s = RadiantQuestsMod.Settings;
        double low = s.FactionCareLow, high = Math.Max(s.FactionCareLow + 1, s.FactionCareHigh);
        double x = Math.Clamp((care - low) / (high - low), 0, 1);
        return Math.Clamp(s.FactionShareBase + (s.FactionShareMost - s.FactionShareBase) * Math.Sqrt(x), 0, 1);
    }

    /// <summary>
    /// The factions that could post a job: owners of a town or village within the board reach of where it is (a real faction, not yours, not
    /// the guild's, not hostile to you), whose own work it can be (their enemy, or the commonly hated, or animals and item work). From the
    /// game's data, not from who happens to be loaded, so every board gets the same answer.
    /// </summary>
    List<int> FactionsFor(Offer o, Vector2 at)
    {
        var list = new List<int>();
        if (!_set.FactionQuests || o.Rank < _set.FactionFromRank) return list;   // (reps give no E or D work)
        for (int i = 0; i < _data.Sites.Count; i++)
        {
            var site = _data.Sites[i];
            var town = site.Replacement ?? site.Town;
            if (town.Type is not (TownType.Town or TownType.Village) || town.Faction is not { } owner || owner == Halls.HallsPhase.FactionId) continue;
            if (Vector2.Distance(new Vector2(site.Position.X, site.Position.Z), at) > _set.TargetRange) continue;
            int f = _data.FactionIndex(owner);
            if (f < 0 || f == _data.PlayerFaction || list.Contains(f) || Access.Hostile(f, _data.PlayerFaction)) continue;
            if (!CanBeWorkOf(o, f)) continue;
            list.Add(f);
        }
        return list;
    }

    /// <summary>Whether faction <paramref name="f"/> could give this job as its own.</summary>
    bool CanBeWorkOf(Offer o, int f)
    {
        if (o.Kind == LairQuest.KindId)
            return Cat.Lairs.TryGetValue(o.TargetId, out var lair) && (LairQuest.Allowed(this, lair, Tab.Faction, f) || LairQuest.Allowed(this, lair, Tab.General, f));
        if (o.Kind is Catalog.Cull or GroupQuest.KindId or CaptureQuest.KindId && Cat.FindTarget(Catalog.Cull, o.TargetId) is { } t)
            return FactionEnemy(t, f) || GeneralCull(t, f);
        return true;   // animals, item work, couriers: anyone's
    }

    /// <summary>
    /// The roll (once per job and period, the same on every board): whether this shared job goes to the factions. False when no faction
    /// around could post it (then it stays the hall's).
    /// </summary>
    bool ToFactions(World world, Offer o, long period, Vector2 boardAt)
    {
        var at = o.HasAt ? new Vector2(o.AtX, o.AtZ) : boardAt;
        // (A job with no place of its own is judged where the board is; such jobs are about a kind of enemy, not one group.)
        var factions = FactionsFor(o, at);
        if (factions.Count == 0) return false;
        double share = factions.Max(f => FactionShare(Care(world, o, f)));
        var dice = new Dice(world.Seed ^ Rng.Mix(Rng.StableHash(KeyOf(o)) * 0x9E3779B97F4A7C15UL + (ulong)period + 0x7368617265UL));
        return dice.Double() < share;
    }

    /// <summary>Whether a job could stand on a guild hall's board (the commonly hated, animals, item work, outlaws' camps).</summary>
    bool HallWork(Offer o)
    {
        int guild = _data.FactionIndex(Halls.HallsPhase.FactionId);
        if (o.Kind == LairQuest.KindId) return Cat.Lairs.TryGetValue(o.TargetId, out var lair) && LairQuest.Allowed(this, lair, Tab.General, guild);
        if (o.Kind is Catalog.Cull or GroupQuest.KindId or CaptureQuest.KindId && Cat.FindTarget(Catalog.Cull, o.TargetId) is { } t)
            return GeneralCull(t, guild);
        return o.Kind != RaidQuest.KindId;
    }

    /// <summary>Who gave a quest, as the player knows them: the guild, or the faction.</summary>
    string GiverName(Quest q) => q.General ? "the guild" : Cat.FactionNames.GetValueOrDefault(q.GiverFaction, q.GiverFaction).Trim();

    /// <summary>The active quest a job was taken as (any board), or null: the same job elsewhere is greyed (his rule, 2026-12-08).</summary>
    Quest? TakenAs(Offer o)
    {
        string key = KeyOf(o);
        return _s.Quests.FirstOrDefault(q => q.JobKey.Length > 0 && q.JobKey == key);
    }
}
