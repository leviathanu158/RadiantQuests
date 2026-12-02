// Radiant Quests for Meitou. GPLv3 or later.
// The guild halls in the data phase: when the game data is read, HallPlacer chooses the halls from the player's own world and mod list and
// they are handed to Meitou as this mod's level files (ModDataContext.AddLevelFile, an engine extension). Meitou's API is reached by name, so
// the mod still loads on a Meitou without it: there are no halls then, and the log says why.
using System.Reflection;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;

namespace RadiantQuests.Halls;

public static class HallsPhase
{
    /// <summary>The hall's TOWN and the guild's FACTION in the mod's data file (test\MakeData\GuildHall.cs).</summary>
    const string TownId = "5-RadiantQuests.mod", FactionId = "2-RadiantQuests.mod";

    /// <summary>Chooses and hands over the halls; never throws (a failure leaves the world without halls and logs why).</summary>
    public static void Run(ModDataContext context)
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var addLevelFile = context.GetType().GetMethod("AddLevelFile", [typeof(string), typeof(FcsFile)]);
            if (addLevelFile is null)
            {
                context.Log("guild halls: this Meitou can't place them yet (no ModDataContext.AddLevelFile); no halls this session");
                return;
            }
            var install = context.GetType().GetProperty("Install")?.GetValue(context) as GameInstall ?? GameInstall.Locate();
            if (install is null)
            {
                context.Log("guild halls: the game folder wasn't found; no halls this session");
                return;
            }
            if (HallPlan.Load(Path.Combine(context.Folder, HallPlan.FileName)) is not { } plan)
            {
                context.Log($"guild halls: {HallPlan.FileName} is missing or unreadable; no halls this session");
                return;
            }

            var (halls, report) = HallPlacer.Choose(plan, context.Data, install, EarlierCodeLevels(context.Data));
            foreach (var (name, file) in HallLevelFiles.Build(halls, TownId, FactionId))
                addLevelFile.Invoke(context, [name, file]);
            foreach (var line in report) context.Log("guild halls: " + line);
            context.Log($"guild halls: {halls.Count} placed in {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception e)
        {
            context.Log($"guild halls: off this session ({(e as TargetInvocationException)?.InnerException?.Message ?? e.Message})");
        }
    }

    /// <summary>The level files code mods before this one made (GameDatabase.CodeLevels, by reflection); none on an older Meitou.</summary>
    static List<CodeLevel> EarlierCodeLevels(GameDatabase db)
    {
        var made = new List<CodeLevel>();
        if (db.GetType().GetProperty("CodeLevels")?.GetValue(db) is not System.Collections.IEnumerable files) return made;
        foreach (var f in files)
        {
            var t = f.GetType();
            if (t.GetProperty("Layer")?.GetValue(f) is string layer && t.GetProperty("FileName")?.GetValue(f) is string name
                && t.GetProperty("Bytes")?.GetValue(f) is byte[] bytes)
                made.Add(new CodeLevel(layer, name, bytes));
        }
        return made;
    }
}
