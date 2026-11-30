// Radiant Quests for Meitou. GPLv3 or later.
// Item pictures for the store window (his request, 2026-11-29: "so the player can actually see what the item is"). The same files the game's
// inventory shows: an item drawn from its mesh (weapons, most items) has a saved picture named "<item>.<material>[.<colour>].png" (the game's
// data/icons, Meitou's own icons folders); any other names its PNG in its record's "icon" field (an install path, else found by its file name
// in the game's and the mods' folders). Indexed once, on a worker thread, the first time the store opens; until then, or for an item that
// has no picture yet (never drawn), the window shows its name. Display only: nothing here touches the world.
using System.Collections.Concurrent;

namespace RadiantQuests;

public static class StoreIcons
{
    static readonly ConcurrentDictionary<string, string> s_saved = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, string> s_byFile = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, string?> s_found = new(StringComparer.Ordinal);
    static int s_started;
    static volatile bool s_ready;
    static string s_root = "";

    /// <summary>Starts indexing the picture folders (once).</summary>
    public static void Start()
    {
        if (Interlocked.Exchange(ref s_started, 1) == 1 || RadiantQuestsMod.Context?.Folder is not { } folder) return;
        Task.Run(() =>
        {
            try
            {
                // The mod sits in <Kenshi>\mods\RadiantQuests.
                s_root = Path.GetFullPath(Path.Combine(folder, "..", ".."));
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (var dir in new[] { Path.Combine(s_root, "data", "icons"), Path.Combine(local, "Meitou", "icons"), Path.Combine(local, "Meitou", "icons", "supersampled") })
                    if (Directory.Exists(dir))
                        foreach (var file in Directory.EnumerateFiles(dir, "*.png"))
                            if (ItemOfSaved(Path.GetFileNameWithoutExtension(file)) is { } item) s_saved.TryAdd(item, file);
                // Records' own icon files, found by their file name (the game finds them by name in its Icons group): the game's data and the mods.
                var places = new List<string> { Path.Combine(s_root, "data"), Path.Combine(s_root, "mods") };
                string workshop = Path.GetFullPath(Path.Combine(s_root, "..", "..", "workshop", "content", "233860"));
                if (Directory.Exists(workshop)) places.Add(workshop);
                foreach (var place in places.Where(Directory.Exists))
                    foreach (var file in Directory.EnumerateFiles(place, "*.png", SearchOption.AllDirectories))
                        if (file.Contains("icon", StringComparison.OrdinalIgnoreCase)) s_byFile.TryAdd(Path.GetFileName(file), file);
            }
            catch (Exception e) { RadiantQuestsMod.Log($"store pictures: indexing stopped ({e.GetType().Name}: {e.Message}); names are shown instead"); }
            s_ready = true;
        });
    }

    /// <summary>The item id of a saved picture's name ("1012-gamedata.base.686-gamedata.base" -> "1012-gamedata.base"), or null.</summary>
    static string? ItemOfSaved(string name)
    {
        foreach (var end in new[] { ".base.", ".mod." })
            if (name.IndexOf(end, StringComparison.OrdinalIgnoreCase) is var i and > 0) return name[..(i + end.Length - 1)];
        return null;
    }

    /// <summary>The picture file of <paramref name="record"/>, or null (not indexed yet, or none).</summary>
    public static string? Of(string record)
    {
        if (!s_ready) return null;
        return s_found.GetOrAdd(record, r =>
        {
            if (s_saved.TryGetValue(r, out var saved)) return saved;
            if (RadiantQuestsMod.Context?.Data.Find(r) is not { } rec) return null;
            string icon = rec.GetPath("icon");
            if (icon.Length == 0) return null;
            string rel = icon.Replace('\\', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar);
            string full = Path.Combine(s_root, rel);
            if (File.Exists(full)) return full;
            return s_byFile.TryGetValue(Path.GetFileName(rel), out var byName) ? byName : null;
        });
    }
}
