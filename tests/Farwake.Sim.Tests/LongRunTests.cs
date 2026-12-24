using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Farwake.Sim;
using Xunit.Abstractions;
namespace Farwake.Sim.Tests;

/// <summary>
/// Three weeks of a world with nobody watching, and three weeks with one careful person in it. The invariants of CONTRACTS.md section 17 are checked
/// after every event for the first two days and the last, and after every twelfth event between, because a check costs more than the event it follows.
/// Set FARWAKE_CHECK_ALL=1 to check after every single one.
/// </summary>
public abstract class LongRun(ITestOutputHelper output)
{
    private const long Hour = 3_600_000, DayMs = 24 * Hour;
    private const int Days = 21;
    private static readonly bool CheckAll = Environment.GetEnvironmentVariable("FARWAKE_CHECK_ALL") == "1";

    /// <summary>Processor time of this thread, so that a busy machine does not make a think look slow. Falls back to the clock off Windows.</summary>
    private static double CpuMs()
    {
        if (!OperatingSystem.IsWindows()) return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user);
        return (kernel + user) / 10_000.0;
    }
    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern nint GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);

    private sealed class Tally
    {
        public int Orders, Late, Battles, Taken, Raids, Scouts, Reliefs;
        public long Fuel;
    }

    protected void ThreeWeeks(ulong seed, bool withHuman = false)
    {
        var rivals = withHuman ? 4 : 5;
        var s = Generation.Create(new WorldOptions("Long Watch", seed, 6, rivals));
        var p = new Play(s);
        HumanScript? human = null;
        if (withHuman) { p.Sim.AddPlayer("human", "Ines", restStartHour: 23); human = new HumanScript(p); }

        var tally = s.Players.Keys.ToDictionary(k => k, _ => new Tally());
        var table = new StringBuilder($"seed {seed}{(withHuman ? ", one scripted person and four rivals" : ", five rivals")}\n");
        table.AppendLine($"{"day",4} {"captain",-18} {"col",3} {"cmd",7} {"fuel%",5} {"ships",6} {"strike",7} {"alloy/h",7} {"stock%",6}");
        int transfers = 0, betweenPlayers = 0, events = 0, full = 0, thinks = 0, maxEvents = 0;
        double thinkMs = 0, cpu0 = CpuMs();
        double topShareWeekOne = 0;
        var atCapSince = new Dictionary<string, long>();
        var longestIdle = 0L;
        long looks = 0, finished = 0; // colonies with nothing left to build and no mooring free
        var watch = Stopwatch.StartNew();

        void Read(IEnumerable<LedgerEntry> ledger)
        {
            foreach (var l in ledger)
            {
                Assert.True(l.Kind != "rival-error", l.Text);
                if (l.Kind is "transfer") { transfers++; if (!l.Text.Contains("from Independent")) betweenPlayers++; if (l.PlayerId is { } w) tally[w].Taken++; }
                if (l.PlayerId is not { } id) continue;
                var t = tally[id];
                if (l.Kind is "build" or "yard" or "launch" or "recall") { t.Orders++; if (l.AtMs > (Days - 3) * DayMs) t.Late++; }
                if (l.Kind == "battle") t.Battles++;
                if (l.Kind == "launch")
                {
                    t.Fuel += int.Parse(l.Text.Split(", ")[^1].Split(' ')[0]);
                    if (l.Text.Contains("(Raid)")) t.Raids++;
                    if (l.Text.Contains("(Scout)")) t.Scouts++;
                    if (l.Text.Contains("(Reinforce)")) t.Reliefs++;
                }
            }
        }

        for (var day = 1; day <= Days; day++)
        {
            while (p.Sim.NextDueMs is { } due && due <= day * DayMs)
            {
                if (human is not null && human.NextMs < due) { p.Sim.AdvanceTo(human.NextMs); human.Act(); Read(p.Sim.Out.Ledger); p.Check(); continue; }
                var thinking = s.Events.Count(e => e.DueMs == due && e.Kind == EventKind.RivalThink);
                var t0 = thinking > 0 ? CpuMs() : 0;
                p.Sim.AdvanceTo(due);
                if (thinking > 0) { thinks += thinking; thinkMs += CpuMs() - t0; }
                Read(p.Sim.Out.Ledger);
                if (CheckAll || day <= 2 || day == Days || events % 12 == 0) p.Check(); else p.Sim.TakeOutbox();
                maxEvents = Math.Max(maxEvents, s.Events.Count);
                events++;
                if (thinking == 0) continue;
                foreach (var r in s.Players.Values.Where(x => x.Rival)) if (p.Sim.CommandUsed(r.Id) >= p.Sim.CommandCapacity(r.Id)) full++;
                foreach (var site in s.Sites.Values.Where(x => x.OwnerId is not null))
                {
                    var (a, _) = p.Sim.StockAt(site, s.NowMs);
                    var idle = a >= Fx.Of(p.Sim.Cap(site)) && site.Colony!.Builds.Count == 0 && site.Colony.Yard.Count == 0;
                    looks++;
                    if (idle && Structure.All.All(k => site.Colony!.Level(k) >= s.Balance.MaxLevel) && p.Sim.MooringRoom(site.OwnerId!, Ship.Raider) == 0) { finished++; idle = false; }
                    if (!idle) atCapSince.Remove(site.Id);
                    else longestIdle = Math.Max(longestIdle, s.NowMs - (atCapSince.TryGetValue(site.Id, out var at) ? at : atCapSince[site.Id] = s.NowMs));
                }
            }
            p.Sim.AdvanceTo(day * DayMs);
            if (day == 7) topShareWeekOne = s.Players.Keys.Max(k => p.Sim.ColoniesOf(k).Count()) / 60.0;
            if (day is 2 or 7 or 14 or 21)
                foreach (var pl in s.Players.Values)
                {
                    var own = p.Sim.ColoniesOf(pl.Id).ToList();
                    var ships = own.SelectMany(x => x.Colony!.Garrison).Concat(s.Fleets.Values.Where(f => f.OwnerId == pl.Id).SelectMany(f => f.Ships)).ToList();
                    table.AppendLine($"{day,4} {pl.Name,-18} {own.Count,3} {p.Sim.CommandUsed(pl.Id) + "/" + p.Sim.CommandCapacity(pl.Id),7} {100 + 8 * Math.Max(0, own.Count - 3),5} {ships.Sum(x => x.Value),6} {p.Sim.StrikeOf(ships),7} {own.Sum(x => p.Sim.AlloyRate(x)),7} {own.Average(x => 100.0 * p.Sim.StockAt(x, s.NowMs).Alloy / Fx.Of(p.Sim.Cap(x))),6:0}");
                }
        }
        p.Check();
        var size = s.Serialize().Length;
        var think = thinkMs / thinks;
        table.AppendLine($"     {"captain",-18} orders last3d taken battles raids scouts moves   fuel");
        foreach (var (id, t) in tally) table.AppendLine($"     {s.Players[id].Name,-18} {t.Orders,6} {t.Late,6} {t.Taken,5} {t.Battles,7} {t.Raids,5} {t.Scouts,6} {t.Reliefs,5} {t.Fuel,6}");
        table.AppendLine($"     {transfers} sites changed hands, {betweenPlayers} between captains; largest holding on day 7 {topShareWeekOne:P0}; command full at {100.0 * full / thinks:0}% of thinks");
        table.AppendLine($"     longest any colony sat full and idle with something left to order {longestIdle / Hour} h; {100 * finished / Math.Max(1, looks)}% of looks found one with nothing left to order; state {size / 1024} KB; at most {maxEvents} scheduled events; victory: {s.Victory.WinnerName ?? "none"} {s.Victory.WonMs / DayMs}");
        table.AppendLine($"     {events} steps, {thinks} thinks averaging {think:0.00} ms of processor time; whole run {(CpuMs() - cpu0) / 1000:0.0} s of processor, {watch.Elapsed.TotalSeconds:0.0} s of clock");
        output.WriteLine(table.ToString());
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"long-run-{seed}.txt"), table.ToString());

        Assert.True(topShareWeekOne < 0.35, $"One captain held {topShareWeekOne:P0} of the world by day 7.\n{table}");
        Assert.True(betweenPlayers > 0, $"No colony ever changed hands between captains.\n{table}");
        Assert.All(tally, t => Assert.True(t.Value.Late > 0, $"{s.Players[t.Key].Name} gave no orders in the last three days.\n{table}"));
        Assert.True(longestIdle < 24 * Hour, $"A colony sat full and idle for {longestIdle / Hour} h.\n{table}");
        Assert.True(size < 1_000_000, $"State is {size} bytes.");
        Assert.True(maxEvents < 1000, $"{maxEvents} events were scheduled at once.");
        Assert.True(full > 0, "Command capacity never held anybody back.");
        // About 2 ms is the aim for an optimised build. This is an unoptimised one on a machine that may be busy, so it only catches a blunder.
        Assert.True(think < 12, $"A think takes {think:0.00} ms on average.");
    }

    /// <summary>
    /// A careful person who looks in every two hours of a sixteen-hour day. Decides only from ViewFor, the same page a browser gets, and orders
    /// only through Execute.
    /// </summary>
    private sealed class HumanScript(Play p)
    {
        private const string Me = "human";
        public long NextMs { get; private set; } = 10 * 60_000;

        public void Act()
        {
            var v = p.Sim.ViewFor(Me);
            var mine = v.Sites.Where(x => x.Access == "own").ToList();
            foreach (var x in mine.Where(x => x.Occupation is not null)) Relieve(v, mine, x);
            foreach (var x in mine.Where(x => x.Occupation is null)) { Build(x); Yard(v, x, mine.Count); }
            foreach (var x in mine.Where(x => x.Occupation is null)) Sally(v, x);
            var hour = p.S.NowMs / Hour % 24;
            NextMs = p.S.NowMs + (hour >= 21 ? 10 : 2) * Hour;
        }

        private bool Do(string type, object payload) => p.Sim.Execute(Me, type, JsonSerializer.SerializeToElement(payload, SimJson.Options)).Ok;
        private bool Launch(string from, string to, string mission, Dictionary<string, int> ships) =>
            Do("fleet.launch", new { originId = from, targetId = to, mission, ships = ships.Where(x => x.Value > 0).ToDictionary(), laneKey = Orbits.LaneKey(p.S, p.S.NowMs) });

        private void Build(SiteView x)
        {
            foreach (var u in x.Colony!.Upgrades!.Where(u => u.Blocked is null).OrderBy(u => u.NextLevel * (u.Structure switch { "mine" => 10, "refinery" => 11, "depot" => 12, "shipyard" => 13, "spire" => 12, _ => 22 })))
                if (!Do("build.enqueue", new { siteId = x.Id, structure = u.Structure })) return;
        }

        private void Yard(WorldView v, SiteView x, int colonies)
        {
            int Have(string s) => x.Colony!.Garrison.GetValueOrDefault(s) + x.Colony.Yard.Where(y => y.Ship == s).Sum(y => y.Count);
            var home = x.Id == v.Me.HomeId;
            if (home && Have("scout") < 2) Do("ship.enqueue", new { siteId = x.Id, ship = "scout", count = 1 });
            if (home && Have("anchor") == 0 && v.Me.CommandUsed < v.Me.CommandCapacity) Do("ship.enqueue", new { siteId = x.Id, ship = "anchor", count = 1 });
            var goal = 80 + (int)(v.NowMs / DayMs) * 40;
            foreach (var n in new[] { 20, 8, 3, 1 }) if (Do("ship.enqueue", new { siteId = x.Id, ship = x.Colony!.Guard < goal || Have("raider") > Have("interceptor") ? "interceptor" : "raider", count = n })) break;
        }

        private void Sally(WorldView v, SiteView from)
        {
            var g = from.Colony!.Garrison;
            var hops = Orbits.Distances(p.S, from.Id, p.S.NowMs);
            var busy = v.Fleets.Select(f => f.TargetId).ToHashSet();
            var near = v.Sites.Where(x => x.Access == "none" && x.Kind != SiteKind.Berth && x.Occupation is null && !busy.Contains(x.Id) && hops[x.Id] <= 6).OrderBy(x => hops[x.Id]).ToList();
            var scouts = g.GetValueOrDefault("scout");
            foreach (var x in near.Where(x => x.Kind != SiteKind.Outpost && (x.Intel is null || v.NowMs - x.Intel.AtMs > (x.OwnerId is null ? 72 : 8) * Hour)).Take(scouts)) Launch(from.Id, x.Id, "scout", new() { ["scout"] = 1 });
            int raiders = g.GetValueOrDefault("raider"), interceptors = g.GetValueOrDefault("interceptor");
            if (g.GetValueOrDefault("anchor") > 0)
                foreach (var x in near)
                {
                    if (x.LastColony || v.Players.Any(q => q.Id == x.OwnerId && q.Protected)) continue;
                    var guard = x.Kind == SiteKind.Outpost ? 0 : x.Intel is { } i && v.NowMs - i.AtMs < (x.OwnerId is null ? 96 : 6) * Hour ? i.Guard + (x.OwnerId is null ? 0 : 40) : -1;
                    if (guard < 0 || raiders * 12 + 24 < guard * 17 / 10) continue;
                    if (Launch(from.Id, x.Id, "conquest", new() { ["anchor"] = 1, ["raider"] = guard == 0 ? 0 : raiders, ["interceptor"] = Math.Min(interceptors / 2, 4) })) return;
                }
            var home = v.Me.HomeId;
            if (from.Id != home && raiders >= 8) Launch(from.Id, home, "reinforce", new() { ["raider"] = raiders });
        }

        private void Relieve(WorldView v, List<SiteView> mine, SiteView x)
        {
            if (v.Fleets.Any(f => f.TargetId == x.Id && f.State == FleetState.Outbound)) return;
            foreach (var from in mine.Where(m => m.Occupation is null))
            {
                var g = from.Colony!.Garrison;
                if (g.GetValueOrDefault("raider") * 12 + g.GetValueOrDefault("interceptor") * 6 > x.Occupation!.Guard * 5 / 4
                    && Launch(from.Id, x.Id, "reinforce", new() { ["raider"] = g.GetValueOrDefault("raider"), ["interceptor"] = g.GetValueOrDefault("interceptor") })) return;
            }
        }
    }
}

// One class each, so that they run side by side.
public class LongRunTests_seed_1(ITestOutputHelper o) : LongRun(o) { [Fact] public void Five_rivals_for_three_weeks() => ThreeWeeks(1); }
public class LongRunTests_seed_77(ITestOutputHelper o) : LongRun(o) { [Fact] public void Five_rivals_for_three_weeks() => ThreeWeeks(77); }
public class LongRunTests_seed_4242(ITestOutputHelper o) : LongRun(o) { [Fact] public void Five_rivals_for_three_weeks() => ThreeWeeks(4242); }
public class LongRunTests_with_a_person(ITestOutputHelper o) : LongRun(o) { [Fact] public void One_careful_person_and_four_rivals() => ThreeWeeks(9, withHuman: true); }
