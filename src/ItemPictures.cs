// Radiant Quests for Meitou. GPLv3 or later.
// Item pictures as the game's own inventory cells get them (his rule, 2026-11-29: "force them to be rendered if they are in the shop, I imagine
// that's how trader shops work for unrendered items"). Meitou's item cells ask its picture painter for an item's icon: a PNG file (an item's
// own icon, or a picture saved earlier), or a picture the renderer draws from the item's model, made on request. Mod windows can only show
// image files, so this reaches the same painter by name (as Notices reaches the message log): the store's picture nodes carry "rqitem:<record>"
// and a postfix on Meitou's node-to-control step gives them the painter's texture. A Meitou without these parts: the store shows the picture
// files it finds itself (StoreIcons), else names. Display only, on the host's thread: nothing here touches the world.
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Game.Rendering.Ui;

namespace RadiantQuests;

public static class ItemPictures
{
    /// <summary>The image name a store picture node carries: the prefix and the item's record.</summary>
    public const string Prefix = "rqitem:";

    static FieldInfo? s_painter;
    static PropertyInfo? s_cells;
    static FieldInfo? s_icons;
    static object? s_player;

    /// <summary>Whether pictures are drawn on request (the painter was reached at least once).</summary>
    public static bool On { get; private set; }

    public static string Patch(Harmony harmony)
    {
        var player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        var host = AccessTools.TypeByName("Meitou.Game.Ui.UiHost");
        s_painter = player is null ? null : AccessTools.Field(player, "UiPainter");
        s_cells = player is null ? null : AccessTools.Property(player, "ItemCells");
        s_icons = s_cells is null ? null : AccessTools.Field(s_cells.PropertyType, "ItemIcons");
        var control = host is null ? null : AccessTools.Method(host, "Control");
        if (s_painter is null || s_icons is null || control is null)
            return "store pictures: Meitou's item picture painter not found; the store shows picture files and names";
        harmony.Patch(control, postfix: new HarmonyMethod(typeof(ItemPictures), nameof(ControlPostfix)));
        return "store pictures: on";
    }

    /// <summary>The player interface as last seen (the store's tooltips ask it too).</summary>
    public static object? Player => s_player;

    /// <summary>The player interface (from Notices' per-frame hook): where the painter and the item icons live.</summary>
    public static void SetPlayer(object player) => s_player = player;

    /// <summary>The painter's texture name for <paramref name="record"/> when its picture can be drawn now (asking for it to be made if not), else null.</summary>
    static (string Texture, bool Flip)? Texture(string record)
    {
        if (s_player is null || s_painter?.GetValue(s_player) is not UiPainter painter
            || s_cells?.GetValue(s_player) is not { } cells || s_icons?.GetValue(cells) is not ItemIcons icons) return null;
        On = true;
        var choice = icons.Choose(record, "");
        if (choice is { Source: ItemIconSource.File, File: { } file })
            return painter.IconReady(file) ? (UiPainter.IconTexture(file), false) : null;
        if (choice.Source == ItemIconSource.Render)
        {
            string name = UiPainter.RenderedIconTexture(record, "", choice.Colour);
            return painter.RenderedIconReady(name) ? (name, true) : null;
        }
        return null;
    }

    /// <summary>Whether <paramref name="record"/>'s picture can be shown now; asking makes the renderer draw it if it hasn't (shown a frame or two later).</summary>
    public static bool Ready(string record)
    {
        try { return Texture(record) is not null; }
        catch { return false; }
    }

    static void ControlPostfix(Meitou.Game.Ui.UiNode node, Meitou.Data.Ui.UiControl __result)
    {
        try
        {
            if (!node.Image.StartsWith(Prefix, StringComparison.Ordinal) || __result.Properties is not IDictionary<string, string> props) return;
            if (Texture(node.Image[Prefix.Length..]) is { } t)
            {
                props["ImageTexture"] = t.Texture;
                if (t.Flip) props["ImageFlipV"] = "true";
            }
            else props.Remove("ImageTexture");
        }
        catch { }
    }
}
