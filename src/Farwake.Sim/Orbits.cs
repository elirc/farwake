namespace Farwake.Sim;

public sealed record Departure(long DepartMs, long ArriveMs, int Hops, string LaneKey);
public sealed record ForecastResult(Departure? Now, Departure? Best, IReadOnlyList<Departure> Windows);

/// <summary>Where the rings are and which moons are joined. Pure functions of the state's offsets and a time.</summary>
public static class Orbits
{
    public const int Slots = 20;
    public static readonly string[] RingLetters = ["I", "M", "O"];

    public static string SiteId(int ring, int index) => $"{RingLetters[ring]}{index:00}";
    public static int RingOf(string id) => Array.IndexOf(RingLetters, id[..1]);
    public static int IndexOf(string id) => int.Parse(id.AsSpan(1));
    public static long PeriodMs(WorldState s, int ring) => s.Balance.RingPeriodsHours[ring] * 3_600_000L;
    public static long Step(WorldState s, int ring, long t) => t / PeriodMs(s, ring);
    public static string LaneKey(WorldState s, long t) => $"{Step(s, 0, t)}.{Step(s, 1, t)}.{Step(s, 2, t)}";

    private static readonly string[] Ids = [.. Enumerable.Range(0, 60).Select(n => $"{RingLetters[n / Slots]}{n % Slots:00}")];
    private static int Node(string id) => RingOf(id) * Slots + IndexOf(id);

    /// <summary>How far each ring has turned at t, in slots. A turn is <see cref="Balance.RingStride"/> slots.</summary>
    private static int Turned(WorldState s, int ring, long t) => (int)((s.RingOffsets[ring] + Step(s, ring, t) % Slots * s.Balance.RingStride) % Slots);

    public static int SlotOf(WorldState s, int ring, int index, long t) => (index + Turned(s, ring, t)) % Slots;

    /// <summary>Neighbours as node numbers, written into <paramref name="into"/> in site-id order. Returns how many.</summary>
    private static int Neighbours(ReadOnlySpan<int> turned, int node, Span<int> into)
    {
        int ring = node / Slots, index = node % Slots, slot = (index + turned[ring]) % Slots, n = 0;
        into[n++] = ring * Slots + (index + 1) % Slots;
        into[n++] = ring * Slots + (index + Slots - 1) % Slots;
        if (slot % 5 == 0)
        {
            if (ring > 0) into[n++] = (ring - 1) * Slots + (slot - turned[ring - 1] + Slots) % Slots;
            if (ring < 2) into[n++] = (ring + 1) * Slots + (slot - turned[ring + 1] + Slots) % Slots;
        }
        into[..n].Sort();
        return n;
    }

    public static List<string> Neighbours(WorldState s, string id, long t)
    {
        Span<int> near = stackalloc int[4];
        var n = Neighbours([Turned(s, 0, t), Turned(s, 1, t), Turned(s, 2, t)], Node(id), near);
        var list = new List<string>(n);
        foreach (var x in near[..n]) list.Add(Ids[x]);
        return list;
    }

    private static int[] Hops(WorldState s, int to, long t)
    {
        ReadOnlySpan<int> turned = [Turned(s, 0, t), Turned(s, 1, t), Turned(s, 2, t)];
        var dist = new int[60];
        Array.Fill(dist, -1);
        Span<int> queue = stackalloc int[60], near = stackalloc int[4];
        int head = 0, tail = 0;
        dist[to] = 0;
        queue[tail++] = to;
        while (head < tail)
        {
            var at = queue[head++];
            var n = Neighbours(turned, at, near);
            foreach (var x in near[..n]) if (dist[x] < 0) { dist[x] = dist[at] + 1; queue[tail++] = x; }
        }
        return dist;
    }

    /// <summary>Hops from every site to <paramref name="to"/> at time t.</summary>
    public static Dictionary<string, int> Distances(WorldState s, string to, long t)
    {
        var hops = Hops(s, Node(to), t);
        var d = new Dictionary<string, int>(60);
        for (var i = 0; i < 60; i++) d[Ids[i]] = hops[i];
        return d;
    }

    /// <summary>Fewest hops; among equals, the lexicographically smallest sequence of ids.</summary>
    public static List<string> Route(WorldState s, string from, string to, long t)
    {
        int at = Node(from), end = Node(to);
        var dist = Hops(s, end, t);
        ReadOnlySpan<int> turned = [Turned(s, 0, t), Turned(s, 1, t), Turned(s, 2, t)];
        Span<int> near = stackalloc int[4];
        var path = new List<string> { from };
        while (at != end)
        {
            var n = Neighbours(turned, at, near);
            foreach (var x in near[..n]) if (dist[x] == dist[at] - 1) { at = x; break; }
            path.Add(Ids[at]);
        }
        return path;
    }

    public static long NextTurnMs(WorldState s, long t) =>
        Enumerable.Range(0, 3).Min(r => (Step(s, r, t) + 1) * PeriodMs(s, r));

    /// <summary>Leaving now, and leaving at each turn of the rings over the horizon. Hops only change at turns, so nothing else needs checking.</summary>
    public static ForecastResult Forecast(WorldState s, string from, string to, int minutesPerHop, long now, long horizonMs = 24 * 3_600_000L)
    {
        var windows = new List<Departure>();
        for (var t = now; t <= now + horizonMs; t = NextTurnMs(s, t))
        {
            var hops = Hops(s, Node(to), t)[Node(from)];
            windows.Add(new Departure(t, t + hops * minutesPerHop * 60_000L, hops, LaneKey(s, t)));
        }
        var best = windows.Skip(1).Where(w => w.ArriveMs < windows[0].ArriveMs).MinBy(w => w.ArriveMs)
            ?? windows.Skip(1).Where(w => w.Hops < windows[0].Hops).MinBy(w => w.DepartMs);
        return new ForecastResult(windows[0], best, windows);
    }
}
