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

/// <summary>The plan: the setups, and the regions in the order they get halls (busiest first).</summary>
public sealed record HallPlan(List<HallLayout> Layouts, List<HallRegion> Regions)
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
