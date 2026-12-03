// Radiant Quests for Meitou. GPLv3 or later.
// The guild halls' plan (halls.json beside the mod's dll): the hall setups and, per region, the candidate spots the offline tool found on the
// base game's map (test\MakeData: every candidate fits there, best first). In game, HallPlacer checks them against the player's own world and
// mod list and places the halls; nothing is fixed in advance (his rule, 2026-12-01).
using System.Numerics;
using System.Text.Json;

namespace RadiantQuests.Halls;

/// <summary>A candidate spot: the hall's centre, its turn in degrees, the setup's name, and how far it was from a road on the base map.</summary>
public sealed record HallSpot(float X, float Z, int Yaw, string Layout, float Road)
{
    /// <summary>The centre as a vector.</summary>
    public Vector2 Centre => new(X, Z);
}

/// <summary>A region's candidate spots, best first: its BIOME_GROUP id and name.</summary>
public sealed record HallRegion(string Id, string Name, List<HallSpot> Spots);

/// <summary>
/// A hall or outpost placed last time (sticky halls, his OK 2026-12-02): its number (the town's and its buildings' ids follow it, and a save's
/// town state with them), the region, the spot and turn, the setup, the TOWN record and the style. Kept beside the level files.
/// </summary>
public sealed record HallPick(int Number, bool Outpost, string Region, float X, float Z, int Yaw, string Layout, string TownId, string Style)
{
    /// <summary>The picks file's name in the level folder.</summary>
    public const string FileName = "radiantquests-halls.picks.json";

    public static List<HallPick> Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<HallPick>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static void Save(string path, IEnumerable<HallPick> picks) => File.WriteAllText(path, JsonSerializer.Serialize(picks.ToList()));
}

/// <summary>
/// A hall style (his design, 2026-12-02): the TOWN records of its normal and big hall, its setups, and its outpost's TOWN and setup.
/// </summary>
public sealed record HallStyle(string Name, string TownId, string BigTownId, List<string> Layouts, string OutpostTownId, string OutpostLayout);

/// <summary>
/// The plan: the setups, the regions in the order they get halls (busiest first), the styles (the first is the fallback), which style each
/// faction's towns are built in and which style each region's towns are mostly built in (made from the game's own towns by the data maker).
/// </summary>
public sealed record HallPlan(List<HallLayout> Layouts, List<HallRegion> Regions, List<HallStyle>? Styles = null,
    Dictionary<string, string>? FactionStyles = null, Dictionary<string, string>? RegionStyles = null)
{
    /// <summary>The plan's file name beside the mod's dll.</summary>
    public const string FileName = "halls.json";

    /// <summary>Vectors and turns are written by their fields.</summary>
    static readonly JsonSerializerOptions s_json = new() { IncludeFields = true, WriteIndented = false };

    /// <summary>Writes the plan to <paramref name="path"/>.</summary>
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, s_json));

    /// <summary>The plan at <paramref name="path"/>, or null when it is missing or unreadable.</summary>
    public static HallPlan? Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<HallPlan>(File.ReadAllText(path), s_json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
