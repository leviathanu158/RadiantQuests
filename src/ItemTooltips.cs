// Radiant Quests for Meitou. GPLv3 or later.
// The game's own item tooltip for the store (his request, 2026-11-29: "when you hover over the item, the stats and grade just like in the store
// menu"). Meitou builds an item's tooltip rows (grade, damage or protection, coverage, skill effects, weight) in TooltipRuntime.ItemLines from
// an ItemTip; mods have no call for it, so it is reached by name, as the pictures are (ItemPictures). The rows are kept per item and grade.
// A Meitou without these parts: the store shows its own short tooltip. Display only, on the host's thread.
using System.Reflection;
using HarmonyLib;

namespace RadiantQuests;

public static class ItemTooltips
{
    static PropertyInfo? s_runtime;
    static MethodInfo? s_lines;
    static ConstructorInfo? s_tip;
    static readonly Dictionary<(string, int, int), List<(string Key, string Value)>> s_cache = [];

    public static string Find()
    {
        var player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        var runtime = AccessTools.TypeByName("Meitou.Game.Ui.TooltipRuntime");
        var tip = runtime?.GetNestedType("ItemTip", BindingFlags.Public | BindingFlags.NonPublic);
        s_runtime = player is null ? null : AccessTools.Property(player, "TooltipRuntime");
        s_lines = runtime is null || tip is null ? null : AccessTools.Method(runtime, "ItemLines", [tip]);
        s_tip = tip?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).FirstOrDefault(c => c.GetParameters().Length == 13);
        return s_runtime is null || s_lines is null || s_tip is null
            ? "store tooltips: Meitou's item tooltip not found; the store shows its own short one" : "store tooltips: on";
    }

    /// <summary>
    /// The game's tooltip rows of <paramref name="record"/> at <paramref name="level"/> (gear's grade, 0 to 100; -1 none) as label and value, or
    /// null when they can't be had.
    /// </summary>
    public static List<(string Key, string Value)>? Lines(object? player, string record, string name, int qty, int level, float weight)
    {
        if (player is null || s_runtime?.GetValue(player) is not { } runtime || s_lines is null || s_tip is null) return null;
        var key = (record, level, qty);
        if (s_cache.TryGetValue(key, out var have)) return have;
        try
        {
            // (Record, Material, Name, Quantity, Weight, Quality, Company, Level, Charges, MaxCharges, StolenFrom, Trade, MapNote)
            var tip = s_tip.Invoke([record, "", name, Math.Max(1, qty), weight, 100f, "", Math.Max(0, level), 0f, 0f, -1, null, null]);
            if (s_lines.Invoke(runtime, [tip]) is not System.Collections.IEnumerable rows) return null;
            var list = new List<(string, string)>();
            foreach (var r in rows)
                if (r is Meitou.Game.Ui.TooltipLine line && (line.Key.Length > 0 || line.Value.Length > 0))
                    list.Add((line.Key.TrimStart('-', ' '), line.Value + line.Suffix));
            if (s_cache.Count > 200) s_cache.Clear();
            return s_cache[key] = list;
        }
        catch { return null; }
    }
}
