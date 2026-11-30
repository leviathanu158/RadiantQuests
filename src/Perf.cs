// Radiant Quests for Meitou. GPLv3 or later.
// Perf: where the mod's time goes (2026-11-29, his request to measure before optimizing). Each named part adds its calls, total and worst
// time; the test channel's "perf" prints them (costliest first) and starts over. Cheap enough to stay on: a timestamp pair a call.
using System.Collections.Concurrent;
using System.Diagnostics;

namespace RadiantQuests;

public static class Perf
{
    sealed class Entry
    {
        public long Calls, Ticks, Worst;
    }

    static readonly ConcurrentDictionary<string, Entry> s_parts = new(StringComparer.Ordinal);

    /// <summary>Times the rest of a using block as <paramref name="part"/>.</summary>
    public static Scope Time(string part) => new(part, Stopwatch.GetTimestamp());

    public readonly struct Scope(string part, long start) : IDisposable
    {
        public void Dispose() => Add(part, Stopwatch.GetTimestamp() - start);
    }

    /// <summary>Runs <paramref name="f"/> timed as <paramref name="part"/>.</summary>
    public static T Time<T>(string part, Func<T> f)
    {
        long start = Stopwatch.GetTimestamp();
        try { return f(); }
        finally { Add(part, Stopwatch.GetTimestamp() - start); }
    }

    static void Add(string part, long ticks)
    {
        var e = s_parts.GetOrAdd(part, _ => new Entry());
        lock (e)
        {
            e.Calls++;
            e.Ticks += ticks;
            if (ticks > e.Worst) e.Worst = ticks;
        }
    }

    /// <summary>The parts so far, costliest first ("part: calls, total ms, mean ms, worst ms"); <paramref name="reset"/> starts over.</summary>
    public static string Report(bool reset = true)
    {
        double ms = 1000.0 / Stopwatch.Frequency;
        var lines = new List<(double Total, string Line)>();
        foreach (var (name, e) in s_parts)
            lock (e)
            {
                if (e.Calls == 0) continue;
                double total = e.Ticks * ms;
                lines.Add((total, $"{name}: {e.Calls} calls, {total:0.0} ms, mean {total / e.Calls:0.000} ms, worst {e.Worst * ms:0.00} ms"));
                if (reset) e.Calls = e.Ticks = e.Worst = 0;
            }
        return lines.Count == 0 ? "nothing timed yet" : string.Join(" | ", lines.OrderByDescending(l => l.Total).Select(l => l.Line));
    }
}
