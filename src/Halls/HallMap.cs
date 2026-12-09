// Radiant Quests for Meitou. GPLv3 or later.
// The guild hall map (his request, 2026-12-02): a map item that puts every Adventurers' Guild hall on your map, sold wherever the game's own maps
// are sold. Made in the late data pass from the player's own data (no record named): it looks and costs like one of the maps already there, and
// joins every vendor list that sells maps, at the weight those lists give their maps.
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;

namespace RadiantQuests.Halls;

public static class HallMap
{
    /// <summary>The map's record id (not a number, so it never meets an id the data maker hands out).</summary>
    public const string MapId = "RadiantQuests-hall-map";

    public static void Run(ModDataContext context)
    {
        // (A throw in the late pass would refuse the whole mod - audit M35: no map this session, and the log says why.)
        try { Make(context); }
        catch (Exception e) { context.Log($"hall map: not made this session ({e.GetType().Name}: {e.Message})"); }
    }

    static void Make(ModDataContext context)
    {
        var data = context.Data;
        if (data.Find(HallsPhase.TownId) is null) { context.Log("hall map: no hall town in the data, no map"); return; }
        if (HallsPhase.Placed == 0) { context.Log("hall map: no hall or outpost stands this session, no map"); return; }
        // The maps already on sale (any vendor list's "maps"), by how many lists sell them.
        var lists = data.OfType(FcsRecordType.VendorList).OrderBy(r => r.StringId, StringComparer.Ordinal).ToList();
        var sold = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var list in lists)
            foreach (var link in list.GetReferences("maps"))
                if (data.Find(link.TargetStringId) is { Type: FcsRecordType.MapItem }) sold[link.TargetStringId] = sold.GetValueOrDefault(link.TargetStringId) + 1;
        var maps = data.OfType(FcsRecordType.MapItem).Where(m => !m.GetBool(FcsRecord.RemovedKey)).ToList();
        if (maps.Count == 0) { context.Log("hall map: the game has no map items to model it on, no map"); return; }
        // The model: the median-priced map on sale (else of all maps); ties by id, so every machine picks the same.
        var pool = maps.Where(m => sold.ContainsKey(m.StringId)).ToList();
        if (pool.Count == 0) pool = maps;
        pool = [.. pool.OrderBy(m => m.GetInt("value")).ThenBy(m => m.StringId, StringComparer.Ordinal)];
        var model = pool[pool.Count / 2];

        var map = context.Add(MapId, FcsRecordType.MapItem, "Map of the Adventurers' Guild");
        foreach (var (k, v) in model.Ints) map.Ints[k] = v;
        foreach (var (k, v) in model.Floats) map.Floats[k] = v;
        foreach (var (k, v) in model.Bools) map.Bools[k] = v;
        foreach (var (k, v) in model.Strings) map.Strings[k] = v;
        foreach (var (k, v) in model.Filenames) map.Filenames[k] = v;
        map.Strings["description"] = "A guild-drawn map marking the Adventurers' Guild halls and outposts across the land. Right-click it to learn where they stand.";
        map.Ints["unlock count"] = 0;   // all of them
        // Every placed hall and outpost (v0 0: all), weight 1.
        // (Every TOWN of the guild's faction: each hall style and size and each outpost look is a town record of its own.)
        map.References["towns"] = [.. data.OfType(FcsRecordType.Town)
            .Where(t => t.GetReferences("faction").Any(f => f.TargetStringId == HallsPhase.FactionId))
            .OrderBy(t => t.StringId, StringComparer.Ordinal)
            .Select(t => new FcsReference(t.StringId, 0, 1, 0))];

        // Sold where maps are sold: each such list gets it at the mean weight of its own maps.
        int added = 0;
        foreach (var list in lists)
        {
            var links = list.GetReferences("maps").Where(l => data.Find(l.TargetStringId) is { Type: FcsRecordType.MapItem }).ToList();
            if (links.Count == 0) continue;
            int weight = Math.Max(1, (int)Math.Round(links.Average(l => l.Values.Value0)));
            context.Edit(list.StringId).References["maps"] = [new FcsReference(MapId, weight, 0, 0)];
            added++;
        }
        context.Log($"hall map: modelled on {model.Name} ({model.GetInt("value")} cats), sold by {added} vendor list(s)");
    }
}
