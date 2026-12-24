using Farwake.Sim;
using static Farwake.Sim.Fixtures;
namespace Farwake.Sim.Tests;

public class CoreTests
{
    private static WorldState World(int seats = 3, ulong seed = 1) => Generation.Create(new WorldOptions("T", seed, seats, 0));

    [Theory]
    [InlineData(1), InlineData(3), InlineData(7), InlineData(20)]
    public void Every_berth_has_a_fair_start(int seats)
    {
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var s = World(seats, seed);
            Assert.Equal(60, s.Sites.Count);
            Assert.Equal(60, s.Sites.Values.Select(x => x.Name).Distinct().Count());
            Assert.Equal(3, s.Sites.Values.Count(x => x.Relay));
            Assert.Equal([0, 1, 2], s.Sites.Values.Where(x => x.Relay).Select(x => x.Ring).Order());
            foreach (var b in s.Sites.Values.Where(x => x.Kind == SiteKind.Berth))
            {
                var near = new[] { 1, 19 }.Select(d => s.Sites[Orbits.SiteId(b.Ring, (b.Index + d) % 20)]).ToList();
                Assert.Contains(near, n => n.Kind == SiteKind.Outpost && n.Trait is "vein" or "seep");
            }
        }
    }

    [Fact]
    public void Routes_are_symmetric_connected_and_change_only_at_turns()
    {
        var s = World();
        for (long t = 0; t < 40 * 3_600_000L; t = Orbits.NextTurnMs(s, t))
        {
            foreach (var a in s.Sites.Keys) foreach (var n in Orbits.Neighbours(s, a, t)) Assert.Contains(a, Orbits.Neighbours(s, n, t));
            var far = Orbits.Distances(s, "M00", t);
            Assert.Equal(60, far.Count);
            Assert.All(far.Values, d => Assert.InRange(d, 0, 12)); // -1 would mean cut off
            Assert.Equal(Orbits.LaneKey(s, t), Orbits.LaneKey(s, Orbits.NextTurnMs(s, t) - 1));
        }
    }

    [Fact]
    public void Waiting_for_a_conjunction_can_arrive_earlier_and_the_forecast_is_what_really_happens()
    {
        // The brief's example: six hops is 60 minutes; wait 15, take two hops, arrive 25 minutes sooner. Searched for on real worlds.
        var found = false;
        for (ulong seed = 1; seed <= 30 && !found; seed++)
        {
            var s = World(3, seed);
            var t = 5 * 3_600_000L - 15 * 60_000;
            foreach (var to in s.Sites.Keys)
            {
                if (found) break;
                Dictionary<string, int> before = Orbits.Distances(s, to, t), after = Orbits.Distances(s, to, t + 15 * 60_000);
                if (s.Sites.Keys.FirstOrDefault(x => before[x] == 6 && after[x] == 2) is not { } from) continue;
                var f = Orbits.Forecast(s, from, to, 10, t);
                if (f.Now!.Hops != 6 || f.Best is not { Hops: 2 } best || best.DepartMs != t + 15 * 60_000) continue;
                Assert.Equal(25 * 60_000, f.Now.ArriveMs - best.ArriveMs);
                Assert.Equal(3, Orbits.Route(s, from, to, best.DepartMs).Count);
                found = true;
            }
        }
        Assert.True(found);
    }

    [Fact]
    public void Production_is_exact_and_stops_at_the_cap()
    {
        var p = new Play(World());
        p.Sim.AddPlayer("a", "Ada");
        var home = p.S.Players["a"].HomeId;
        for (var i = 1; i <= 7; i++) p.To(i * 1234);
        Assert.Equal(Fx.Of(900) + 130L * 7 * 1234, p.Sim.StockAt(p.S.Sites[home], p.S.NowMs).Alloy);
        p.To(Play.At(200, 0));
        Assert.Equal(Fx.Of(1800), p.Sim.StockAt(p.S.Sites[home], p.S.NowMs).Alloy);
        p.Must("a", "build.enqueue", new { siteId = home, structure = "mine" });
        p.To(Play.At(200, 1));
        Assert.True(p.Sim.StockAt(p.S.Sites[home], p.S.NowMs).Alloy < Fx.Of(1800));
    }

    [Fact]
    public void An_outpost_can_be_claimed_with_the_opening_stock_and_used_at_once()
    {
        var p = new Play(World());
        p.Sim.AddPlayer("a", "Ada");
        var home = p.S.Players["a"].HomeId;
        var claim = Orbits.SiteId(Orbits.RingOf(home), (Orbits.IndexOf(home) + 1) % 20);
        p.Must("a", "ship.enqueue", new { siteId = home, ship = "anchor", count = 1 });
        Assert.Equal("too_costly", p.Do("a", "ship.enqueue", new { siteId = home, ship = "anchor", count = 1 }).Code);
        p.To(0, 48);
        p.Launch("a", home, claim, "conquest", new { anchor = 1 });
        p.To(1, 33);
        Assert.Equal("a", p.S.Sites[claim].OwnerId);
        p.Must("a", "build.enqueue", new { siteId = home, structure = "mine" });
        Assert.Equal("bad_cargo", p.TryLaunch("a", home, claim, "supply", new { interceptor = 1 }).Code);
        p.Launch("a", home, claim, "reinforce", new { interceptor = 2 });
        p.To(1, 43);
        Assert.Equal(2, p.Ships(claim, "interceptor"));
        Assert.True(p.TryLaunch("a", claim, home, "reinforce", new { interceptor = 1 }).Code is "ok" or "too_costly");
    }

    [Fact]
    public void The_same_state_and_orders_give_the_same_bytes()
    {
        static string Run()
        {
            var p = new Play(CinderCrossing());
            p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
            p.To(5, 25).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
            return p.To(30, 0).S.Serialize();
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Moorings_limit_the_fleet_but_never_the_first_anchor()
    {
        var p = new Play(CinderCrossing());
        var home = p.Sim.S.Sites["O06"].Colony!;
        (home.AlloyFx, home.PropellantFx) = (Fx.Of(4000), Fx.Of(4000));
        // One colony with a level-4 yard: 50 moorings. 14 raiders, 14 interceptors, 2 scouts, 2 haulers and an anchor use 37.
        Assert.Equal((50, 37), (p.Sim.Moorings(SeatA), p.Sim.MooringsUsed(SeatA)));
        Assert.Equal("moorings", p.Do(SeatA, "ship.enqueue", new { siteId = "O06", ship = "scout", count = 14 }).Code);
        Assert.True(p.Do(SeatA, "ship.enqueue", new { siteId = "O06", ship = "scout", count = 13 }).Ok);
        Assert.Equal((0, 0), (p.Sim.MooringRoom(SeatA, "scout"), p.Sim.MooringRoom(SeatA, "anchor")));
        home.Garrison.Remove("anchor");
        home.Garrison["raider"] = 900;
        p.Sim.S.ShipsCreated["anchor"]--;
        p.Sim.S.ShipsCreated["raider"] += 886;
        Assert.Equal((0, 1), (p.Sim.MooringRoom(SeatA, "raider"), p.Sim.MooringRoom(SeatA, "anchor")));
        Assert.True(p.Do(SeatA, "ship.enqueue", new { siteId = "O06", ship = "anchor", count = 1 }).Ok);
        Assert.Equal(0, p.Sim.MooringRoom(SeatA, "anchor"));
    }
}
