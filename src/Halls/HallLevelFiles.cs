// Radiant Quests for Meitou. GPLv3 or later.
// The guild halls as Kenshi level files (docs: Meitou docs/formats/zones.md): leveldata.level puts each hall's town on the map (a town list
// entry and its GAMESTATE_TOWN state, naming the zones its buildings touch), each zone file stands that zone's buildings (a building list
// entry and a plain GAMESTATE_BUILDING state each: complete, outside, no saved interior, so the residents' housing lays out the rooms).
// Our own ids throughout ("<n>-RadiantQuests-INGAME"); the same halls give the same bytes on every machine.
using System.Numerics;
using Meitou.Data.Fcs;

namespace RadiantQuests.Halls;

/// <summary>A hall (or outpost) to write: its centre, the ground there, its placed pieces, and its TOWN record.</summary>
public sealed record HallToWrite(Vector2 Centre, float Ground, List<PlacedPiece> Pieces, string TownId = HallRules.HallTownId)
{
    /// <summary>Its number: the town is "n-RadiantQuests-INGAME", its buildings n*1000+i (kept from the last time when it stays).</summary>
    public int Number { get; init; }
    public string Region { get; init; } = "";
    public int Yaw { get; init; }
    public string Layout { get; init; } = "";
    public string Style { get; init; } = "";
    public bool Outpost { get; init; }

    /// <summary>The pick to remember.</summary>
    public HallPick ToPick() => new(Number, Outpost, Region, Centre.X, Centre.Y, Yaw, Layout, TownId, Style);
}

public static class HallLevelFiles
{
    /// <summary>The zone of a world point (4608 a zone, 32 the centre's index).</summary>
    public static (int X, int Z) ZoneOf(Vector2 p) => ((int)Math.Floor(p.X / 4608) + 32, (int)Math.Floor(p.Y / 4608) + 32);

    /// <summary>
    /// The level files for <paramref name="halls"/>, each a town of its own record whose buildings belong to <paramref name="factionId"/>:
    /// by file name (<c>leveldata.level</c>, <c>zone.X.Y.zone</c>).
    /// </summary>
    public static SortedDictionary<string, FcsFile> Build(IReadOnlyList<HallToWrite> halls, string factionId)
    {
        var files = new SortedDictionary<string, FcsFile>(StringComparer.Ordinal);
        var list = new FcsRecord { RecordType = FcsRecordType.GamestateTownInstanceList, Name = "0", StringId = "0-townlist" };
        var level = File([list]);
        files["leveldata.level"] = level;
        var zones = new SortedDictionary<(int, int), (FcsRecord List, FcsFile File)>();
        for (int h = 0; h < halls.Count; h++)
        {
            int number = halls[h].Number > 0 ? halls[h].Number : h + 1;
            string town = $"{number}-RadiantQuests-INGAME";
            list.Instances.Add(TownEntry(town, halls[h].TownId, halls[h]));
            level.Records.Add(TownState(town, halls[h]));
            for (int i = 0; i < halls[h].Pieces.Count; i++)
            {
                var piece = halls[h].Pieces[i];
                var zone = ZoneOf(piece.At);
                if (!zones.TryGetValue(zone, out var z))
                {
                    var buildings = new FcsRecord { RecordType = FcsRecordType.InstanceCollection, Name = "0", StringId = "0-buildinglist" };
                    zones[zone] = z = (buildings, File([buildings]));
                    files[$"zone.{zone.Item1}.{zone.Item2}.zone"] = z.File;
                }
                int n = number * 1000 + i + 1;
                z.List.Instances.Add(BuildingEntry(n, piece));
                z.File.Records.Add(BuildingState(n, piece, zone, factionId));
            }
        }
        return files;
    }

    /// <summary>A level file holding <paramref name="records"/>.</summary>
    static FcsFile File(List<FcsRecord> records)
    {
        var file = new FcsFile { FileType = FcsFileType.V15, Version = 1, NextId = 1 };
        file.Records.AddRange(records);
        return file;
    }

    /// <summary>A hall's entry in the town list.</summary>
    static FcsInstance TownEntry(string id, string townId, HallToWrite hall)
    {
        var entry = new FcsInstance { Id = id, Target = townId, Rotation = new Quaternion(0, 0, 0, 0),
            Position = new Vector3(hall.Centre.X, hall.Ground, hall.Centre.Y) };
        entry.States.Add(id + "-S5e");
        return entry;
    }

    /// <summary>A hall's town state: its handle and the zones its buildings touch.</summary>
    static FcsRecord TownState(string id, HallToWrite hall)
    {
        var state = new FcsRecord { RecordType = FcsRecordType.GamestateTown, Name = "0", StringId = id + "-S5e" };
        state.Ints["handC"] = 300;
        state.Ints["handCS"] = StableInt("radiantquests hall " + id);
        state.Ints["handI"] = 0;
        state.Ints["handS"] = 0;
        state.Ints["handTYPE"] = 13;
        var zones = hall.Pieces.Select(p => ZoneOf(p.At)).Distinct().OrderBy(z => z).ToList();
        state.Ints["zones_count"] = zones.Count;
        for (int i = 0; i < zones.Count; i++)
        {
            state.Ints[$"zone_x_{i}"] = zones[i].X;
            state.Ints[$"zone_y_{i}"] = zones[i].Z;
        }
        state.Strings["instance"] = id;
        return state;
    }

    /// <summary>A building's entry in its zone's building list.</summary>
    static FcsInstance BuildingEntry(int n, PlacedPiece piece)
    {
        string id = $"{n}-RadiantQuests-INGAME";
        var entry = new FcsInstance { Id = id, Target = piece.Target, Position = new Vector3(piece.At.X, piece.Y, piece.At.Y), Rotation = piece.Rotation };
        entry.States.Add(id + "-S23");
        return entry;
    }

    /// <summary>A building's plain level state (no saved interior: the housing lays it out from the crew's layout).</summary>
    static FcsRecord BuildingState(int n, PlacedPiece piece, (int X, int Z) zone, string factionId)
    {
        string id = $"{n}-RadiantQuests-INGAME";
        var st = new FcsRecord { RecordType = FcsRecordType.GamestateBuilding, Name = "0", StringId = id + "-S23" };
        st.Bools["is complete"] = true;
        st.Bools["destroyed"] = false;
        st.Bools["is public day"] = true;
        st.Bools["is inside building"] = false;
        st.Bools["foliage"] = false;
        st.Ints["flags"] = 1;
        st.Ints["floornum"] = 0;
        st.Ints["version"] = 270;
        st.Ints["handleC"] = zone.Z * 64 + zone.X + 1;
        st.Ints["handleCS"] = 11111;
        st.Ints["handleI"] = 900000 + n;
        st.Ints["handleS"] = StableInt("radiantquests building " + id);
        st.Ints["handleTYPE"] = 0;
        st.Floats["player furniture Y offset"] = 0;
        st.Strings["name"] = piece.Name;
        st.Strings["owner faction ID"] = factionId;
        st.Strings["residents template"] = "";
        st.Strings["squad template"] = "";
        return st;
    }

    /// <summary>A fixed int from a text (FNV-1a): the same on every machine.</summary>
    static int StableInt(string s)
    {
        uint h = 2166136261;
        foreach (char c in s)
        {
            h ^= c;
            h *= 16777619;
        }
        return (int)h;
    }
}
