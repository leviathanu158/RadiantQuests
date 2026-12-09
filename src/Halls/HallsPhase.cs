// Radiant Quests for Meitou. GPLv3 or later.
// The guild halls in the data phase (his choice, 2026-12-02, after Meitou declined a level-file API): when the game data is read, HallPlacer
// chooses the halls from the player's own mod list and they are WRITTEN as this mod's level files, <mod folder>\leveldata\, the folder Kenshi
// and Meitou read beside every mod's .mod file (WorldLevelData.Load reads it from disk on every world load, after the data phase).
// Fast path: the choice is kept with a stamp of what it was made from (the mod list's files, the plan, this mod's version); while the stamp
// matches and the files are there, nothing is read or written. Files are written only when their bytes change: Meitou's navmesh cache key
// takes every level file's size and write time, so an unchanged hall must keep its file untouched.
using System.Security.Cryptography;
using System.Text;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using Meitou.Modding;

namespace RadiantQuests.Halls;

public static class HallsPhase
{
    /// <summary>The hall's TOWN and the guild's FACTION in the mod's data file (test\MakeData\GuildHall.cs).</summary>
    public const string TownId = HallRules.HallTownId, FactionId = "2-RadiantQuests.mod";

    /// <summary>The guild outpost's TOWN, its clerk's and guards' SQUAD_TEMPLATEs (his design, 2026-12-02: a clerk and a couple of guards in
    /// the gaps between halls; general work and hand-ins, no store or cages).</summary>
    public const string OutpostTownId = HallRules.OutpostTownId, OutpostClerkId = HallRules.OutpostClerkId, OutpostGuardsId = HallRules.OutpostGuardsId;

    /// <summary>The stamp file in the level folder: what the halls there were chosen from.</summary>
    const string StampName = "radiantquests-halls.stamp";

    /// <summary>Bump when the placing rules change, so every player's halls are chosen again.</summary>
    const int RulesVersion = 4;   // 2: outposts; 3: styles and size tiers; 4: sticky picks

    /// <summary>How many halls and outposts stand this session (-1 not known): the hall map is made only when there are some (audit M35).</summary>
    public static int Placed { get; private set; } = -1;

    /// <summary>Chooses and writes the halls; never throws (a failure keeps what was there and logs why).</summary>
    public static void Run(ModDataContext context)
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string folder = Path.Combine(context.Folder, Meitou.Data.World.WorldLevelData.ModDirectory);
            var install = GameInstall.Locate();
            if (install is null)
            {
                context.Log("guild halls: the game folder wasn't found; halls left as they were");
                return;
            }
            string planPath = Path.Combine(context.Folder, HallPlan.FileName);
            if (HallPlan.Load(planPath) is not { } plan)
            {
                context.Log($"guild halls: {HallPlan.FileName} is missing or unreadable; halls left as they were");
                return;
            }

            string stamp = Stamp(install, planPath, folder);
            string stampPath = Path.Combine(folder, StampName);
            if (File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp && File.Exists(Path.Combine(folder, "leveldata.level")))
            {
                Placed = HallPick.Load(Path.Combine(folder, HallPick.FileName)).Picks.Count;
                context.Log($"guild halls: mod list unchanged, kept the halls placed before ({watch.ElapsedMilliseconds} ms)");
                return;
            }

            string picksPath = Path.Combine(folder, HallPick.FileName);
            var (previous, next) = HallPick.Load(picksPath);
            var (halls, report) = HallPlacer.Choose(plan, context.Data, install, folder, previous, next);
            var files = HallLevelFiles.Build(halls, FactionId);
            Directory.CreateDirectory(folder);
            int written = 0;
            foreach (var (name, file) in files)
            {
                using var bytes = new MemoryStream();
                FcsWriter.Write(file, bytes);
                string path = Path.Combine(folder, name);
                if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes.ToArray())) continue;
                File.WriteAllBytes(path, bytes.ToArray());
                written++;
            }
            // Zone files of halls no longer placed go (only our own kind: level files, never anything else in the folder).
            int removed = 0;
            foreach (var old in Directory.EnumerateFiles(folder))
            {
                string name = Path.GetFileName(old);
                bool level = name.EndsWith(".zone", StringComparison.OrdinalIgnoreCase) || name.Equals("leveldata.level", StringComparison.OrdinalIgnoreCase);
                if (level && !files.ContainsKey(name)) { File.Delete(old); removed++; }
            }
            HallPick.Save(picksPath, halls.Select(h => h.ToPick()), Math.Max(next, halls.Count == 0 ? 1 : halls.Max(h => h.Number) + 1));
            Placed = halls.Count;
            File.WriteAllText(stampPath, stamp);
            foreach (var line in report) context.Log("guild halls: " + line);
            context.Log($"guild halls: {halls.Count(h => !h.Outpost)} halls and {halls.Count(h => h.Outpost)} outposts ({report.Count(r => r.Contains(" kept at ", StringComparison.Ordinal))} kept from last time) for this mod list in {watch.ElapsedMilliseconds} ms ({written} files written, {removed} removed)");
        }
        catch (Exception e)
        {
            context.Log($"guild halls: not updated this session ({e.GetType().Name}: {e.Message}); halls left as they were");
        }
    }

    /// <summary>
    /// What the halls depend on: every file in the load order (name, size, write time) and every OTHER layer's level folder (file names,
    /// sizes, write times), the plan, and the rules' version. The same mod list on the same files gives the same stamp.
    /// </summary>
    static string Stamp(GameInstall install, string planPath, string ownFolder)
    {
        var text = new StringBuilder();
        text.Append("rules ").Append(RulesVersion).Append('\n');
        // The mod's own version (a code change can change the halls without a rules bump) and the heightmap the game reads (a map mod's
        // changed ground can spoil a spot) - audit H5f.
        text.Append("mod ").Append(typeof(HallsPhase).Assembly.GetName().Version).Append('\n');
        try
        {
            string map = TerrainHeightmap.PathOf(install);
            if (File.Exists(map)) { var mi = new FileInfo(map); text.Append("ground ").Append(map).Append(' ').Append(mi.Length).Append(' ').Append(mi.LastWriteTimeUtc.Ticks).Append('\n'); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        text.Append("plan ").Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(planPath)))).Append('\n');
        string own = Path.GetFullPath(ownFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string levels = Path.Combine(install.DataDirectory, Meitou.Data.World.WorldLevelData.RelativeDirectory);
        foreach (var entry in LoadOrder.FromInstall(install).Entries)
        {
            text.Append(entry.Name);
            if (entry.Path.Length > 0 && File.Exists(entry.Path))
            {
                var info = new FileInfo(entry.Path);
                text.Append(' ').Append(info.Length).Append(' ').Append(info.LastWriteTimeUtc.Ticks);
                string sub = Path.Combine(Path.GetDirectoryName(entry.Path)!, Meitou.Data.World.WorldLevelData.ModDirectory);
                if (Directory.Exists(sub) && !string.Equals(Path.GetFullPath(sub).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), own,
                        StringComparison.OrdinalIgnoreCase))
                    AppendFolder(text, sub);
            }
            text.Append('\n');
        }
        if (Directory.Exists(levels)) AppendFolder(text, levels);   // the base game's own level files (and core layers under them)
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    static void AppendFolder(StringBuilder text, string folder)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(f);
            text.Append(" |").Append(Path.GetRelativePath(folder, f)).Append(' ').Append(info.Length).Append(' ').Append(info.LastWriteTimeUtc.Ticks);
        }
    }
}
