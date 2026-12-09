// Radiant Quests for Meitou. GPLv3 or later.
// Town ids in the save (audit H5d, his OK 2026-12-08): the guild's data names towns by their position in the town list, and a mod list change
// (halls added or dropped, a mod's towns) shifts those positions, so a quest, board or store could end up pointing at another town. The save
// now carries what each position was (the placement's own TOWN record and where it stands: both fixed), and a load maps every saved position
// to where that town is now. A town no longer there maps to -1 (its quest is called off by the usual "the place is gone" checks).
using Meitou.Simulation.Population;

namespace RadiantQuests;

public sealed partial class GuildSystem
{
    /// <summary>The lasting key of town list position <paramref name="site"/>: its placement's own TOWN record and its place.</summary>
    string SiteKey(int site)
    {
        if (site < 0 || site >= _data.Sites.Count) return "";
        var s = _data.Sites[site];
        return $"{s.Record.Id}@{(int)MathF.Round(s.Position.X)},{(int)MathF.Round(s.Position.Z)}";
    }

    /// <summary>Applies <paramref name="f"/> to every town list position the guild's data holds (never to -1, "none").</summary>
    void VisitSites(Func<int, int> f)
    {
        int F(int i) => i < 0 ? i : f(i);
        List<int> All(List<int> list) => [.. list.Select(F).Where(i => i >= 0)];
        foreach (var q in _s.Quests)
        {
            q.Site = F(q.Site);
            q.DestSite = F(q.DestSite);
            q.StockNewsSite = F(q.StockNewsSite);
            q.ShoplessSite = F(q.ShoplessSite);
            q.Lair = F(q.Lair);
            q.StockSites = All(q.StockSites);
            q.StockedSites = All(q.StockedSites);
        }
        foreach (var b in _s.Boards)
        {
            b.Site = F(b.Site);
            foreach (var o in b.Offers.Concat(b.FactionOffers))
            {
                o.DestSite = F(o.DestSite);
                // (A camp's or a big mission's offer keeps its place's position as its "group".)
                if (o.Kind is LairQuest.KindId or RaidQuest.KindId) o.PlatoonKey = (ulong)Math.Max(0, F((int)o.PlatoonKey));
            }
        }
        foreach (var o in _s.Occupations) o.Site = F(o.Site);
        _s.NoShopSites = All(_s.NoShopSites);
        _s.SeenDefenders = _s.SeenDefenders.Select(kv => (Site: F(kv.Key), kv.Value)).Where(x => x.Site >= 0)
            .GroupBy(x => x.Site).ToDictionary(g => g.Key, g => g.First().Value);
        var stores = new Dictionary<string, Store>(StringComparer.Ordinal);
        foreach (var (key, store) in _s.Stores)
        {
            int at = key.LastIndexOf('@');
            if (at > 0 && int.TryParse(key[(at + 1)..], out int site))
            {
                int now = F(site);
                if (now >= 0) stores[$"{key[..at]}@{now}"] = store;
            }
            else stores[key] = store;
        }
        _s.Stores = stores;
    }

    /// <summary>Every town list position the guild's data holds, read only (the same fields as <see cref="VisitSites"/>).</summary>
    IEnumerable<int> SiteRefs()
    {
        foreach (var q in _s.Quests)
        {
            yield return q.Site; yield return q.DestSite; yield return q.StockNewsSite; yield return q.ShoplessSite; yield return q.Lair;
            foreach (int i in q.StockSites) yield return i;
            foreach (int i in q.StockedSites) yield return i;
        }
        foreach (var b in _s.Boards)
        {
            yield return b.Site;
            foreach (var o in b.Offers.Concat(b.FactionOffers))
            {
                yield return o.DestSite;
                if (o.Kind is LairQuest.KindId or RaidQuest.KindId) yield return (int)o.PlatoonKey;
            }
        }
        foreach (var o in _s.Occupations) yield return o.Site;
        foreach (int i in _s.NoShopSites) yield return i;
        foreach (int i in _s.SeenDefenders.Keys) yield return i;
        foreach (var key in _s.Stores.Keys)
            if (key.LastIndexOf('@') is var at && at > 0 && int.TryParse(key[(at + 1)..], out int site)) yield return site;
    }

    /// <summary>Before saving: what each position in use is (written with the data; reads the data, changes nothing else).</summary>
    void KeepSiteKeys()
    {
        var keys = new Dictionary<int, string>();
        foreach (int i in SiteRefs()) if (i >= 0 && !keys.ContainsKey(i) && SiteKey(i) is { Length: > 0 } k) keys[i] = k;
        _s.SiteKeys = keys;
    }

    /// <summary>After loading: every saved position mapped to where its town is now (saves from before 0.25.1 carry none: as they were).</summary>
    void MapSavedSites()
    {
        if (_s.SiteKeys.Count == 0) return;
        var now = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < _data.Sites.Count; i++) now.TryAdd(SiteKey(i), i);
        int moved = 0, lost = 0;
        var saved = _s.SiteKeys;
        VisitSites(i =>
        {
            if (!saved.TryGetValue(i, out var key)) return i;
            if (!now.TryGetValue(key, out int j)) { lost++; return -1; }
            if (j != i) moved++;
            return j;
        });
        _s.SiteKeys = [];
        if (moved > 0 || lost > 0)
            RadiantQuestsMod.Log($"towns in the save: {moved} moved in the town list since it was saved (mapped), {lost} no longer there");
    }
}
