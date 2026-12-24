using System.Text.Json;
using Farwake.Sim;
using static Farwake.Sim.Fixtures;
namespace Farwake.Sim.Tests;

/// <summary>The rules people will argue about at midnight. Geometry and clock are those of Cinder Crossing (starts 04:50).</summary>
public class OccupationTests
{
    private static SortedDictionary<string, int> Fleet(int raider = 0, int interceptor = 0, int anchor = 0, int scout = 0, int hauler = 0)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Add(string k, int n) { if (n > 0) d[k] = n; }
        Add("raider", raider); Add("interceptor", interceptor); Add("anchor", anchor); Add("scout", scout); Add("hauler", hauler);
        return d;
    }

    /// <summary>A holds the orbit of M05 from 05:20 with 8 raiders, 5 interceptors and the anchor: 120 guard. Due 09:20.</summary>
    private static Play Occupied(Action<WorldState>? change = null)
    {
        var s = CinderCrossing();
        change?.Invoke(s);
        var p = new Play(s);
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        return p.To(5, 20);
    }
    private static Site Frontier(Play p) => p.S.Sites["M05"];
    private static void Arm(WorldState s, string site, SortedDictionary<string, int> ships) => Give(s, site, s.Sites[site].OwnerId, ships, s.Sites[site].Colony!.Level(Structure.Shipyard), 2500, 2000);

    [Fact]
    public void A_close_fight_is_contested_for_thirty_minutes_then_decided_and_progress_is_kept()
    {
        var p = Occupied().To(6, 0);
        // 8 raiders strike 96, exactly 80% of 120.
        var relief = p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 8 });
        p.To(6, 40);
        var o = Frontier(p).Occupation!;
        Assert.Equal((Play.At(7, 10), 80 * 60_000L, (long?)null), (o.ContestedUntilMs, o.ElapsedMs, o.RunningSinceMs));
        Assert.Equal(8, p.S.Fleets[relief].Ships["raider"]);
        Assert.Equal("contested", p.Do(SeatC, "fleet.recall", new { fleetId = relief }).Code);
        Assert.Equal("contested", p.Do(SeatA, "fleet.recall", new { fleetId = p.S.Fleets.Values.Single(f => f.State == FleetState.Occupying).Id }).Code);
        p.Restart().To(7, 10);
        Assert.False(p.S.Fleets.ContainsKey(relief));
        // ratio^2 is .64, so the lone anchor is lost with half the escort: the occupiers win and still lose the claim.
        Assert.Null(Frontier(p).Occupation);
    }

    [Fact]
    public void Relief_joining_a_contest_can_turn_it()
    {
        var p = Occupied(s => Arm(s, "M09", Fleet(raider: 16))).To(6, 0);
        p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 8 });
        p.To(6, 20).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 8 });
        p.To(7, 5);
        Assert.NotNull(Frontier(p).Occupation);
        p.To(7, 10);
        Assert.Null(Frontier(p).Occupation);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
        Assert.True(p.Ships("M05", "raider") > 0);
    }

    [Fact]
    public void Relief_landing_on_the_exact_deadline_fights_before_ownership_moves()
    {
        var p = Occupied().To(8, 40);
        p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
        Assert.Equal(Play.At(9, 20), p.S.Fleets.Values.Single(f => f.OwnerId == SeatC).ArriveMs);
        p.To(12, 0);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
        Assert.DoesNotContain(p.Reports, r => r.Kind == "transfer");
    }

    [Fact]
    public void Relief_one_minute_late_changes_nothing()
    {
        var p = Occupied().To(8, 41);
        var late = p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
        p.To(9, 21);
        Assert.Equal((SeatA, FleetState.Returning), (Frontier(p).OwnerId, p.S.Fleets[late].State));
        Assert.Equal(14, p.To(10, 1).Ships("M09", "raider"));
    }

    [Fact]
    public void A_contest_opened_on_the_deadline_completes_in_the_same_millisecond_it_is_won()
    {
        var p = new Play(CinderCrossingWith(anchors: 3));
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 3 });
        p.To(8, 40).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 11 }); // 132 v 160
        p.To(9, 20);
        Assert.Equal((Play.At(9, 50), 4 * 3_600_000L), (Frontier(p).Occupation!.ContestedUntilMs, Frontier(p).Occupation!.ElapsedMs));
        Assert.Equal(SeatC, Frontier(p).OwnerId);
        p.To(9, 50);
        Assert.Equal(SeatA, Frontier(p).OwnerId);
    }

    private static WorldState CinderCrossingWith(int anchors)
    {
        var s = CinderCrossing();
        Arm(s, "O06", Fleet(raider: 14, interceptor: 14, anchor: anchors));
        return s;
    }

    [Fact]
    public void Unarmed_relief_turns_home_and_the_clock_runs_on()
    {
        var p = Occupied(s => Arm(s, "M09", Fleet(hauler: 5)));
        var f = p.Launch(SeatC, "M09", "M05", "reinforce", new { hauler = 5 });
        p.To(6, 0);
        Assert.Equal(FleetState.Returning, p.S.Fleets[f].State);
        Assert.Equal(Play.At(9, 20), p.Sim.ProjectOccupationEnd(Frontier(p)));
    }

    [Fact]
    public void Occupation_freezes_the_colony_and_transfers_its_paid_queues_without_refunds()
    {
        var s = CinderCrossing();
        var p = new Play(s);
        p.Must(SeatC, "build.enqueue", new { siteId = "M05", structure = "mine" });
        p.Must(SeatC, "ship.enqueue", new { siteId = "M05", ship = "raider", count = 2 });
        var due = Frontier(p).Colony!.Builds[0].DueMs!.Value;
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 14, interceptor = 14, anchor = 1 });
        p.To(5, 20);
        Assert.True(due < Play.At(5, 20) || Frontier(p).Colony!.Builds[0].DueMs is null);
        var yardLeft = Frontier(p).Colony!.Yard.Sum(y => y.Count);
        Assert.Equal("occupied", p.Do(SeatC, "build.enqueue", new { siteId = "M05", structure = "mine" }).Code);
        Assert.Equal("occupied", p.Do(SeatC, "ship.enqueue", new { siteId = "M05", ship = "scout", count = 1 }).Code);
        var (a0, _) = p.Sim.StockAt(Frontier(p), p.S.NowMs);
        p.To(6, 20);
        Assert.Equal(p.Sim.AlloyRate(Frontier(p)) * 3_600_000L, p.Sim.StockAt(Frontier(p), p.S.NowMs).Alloy - a0);
        Assert.Equal(yardLeft, Frontier(p).Colony!.Yard.Sum(y => y.Count));
        var c1 = p.Sim.StockAt(p.S.Sites["M09"], Play.At(9, 20)).Alloy;
        var had = p.Ships("M05", "raider");
        p.To(9, 20);
        Assert.Equal(c1, p.Sim.StockAt(p.S.Sites["M09"], p.S.NowMs).Alloy);
        Assert.Equal(p.S.NowMs + 12 * 3_600_000L, Frontier(p).Colony!.UnrestUntilMs);
        var half = p.Sim.AlloyRate(Frontier(p));
        var now = p.Ships("M05", "raider");
        p.To(12, 0);
        Assert.Equal(now + yardLeft, p.Ships("M05", "raider"));
        p.To(21, 20);
        Assert.InRange(p.Sim.AlloyRate(Frontier(p)), half * 2, half * 2 + 1);
        Assert.Equal(0, had);
    }

    [Fact]
    public void Two_captures_in_the_same_instant_cannot_eliminate_a_player()
    {
        var s = CinderCrossing();
        Give(s, "M12", SeatC, Fleet(), 2, 500, 500);
        Arm(s, "M05", Fleet()); Arm(s, "M09", Fleet());
        Arm(s, "O06", Fleet(raider: 30, anchor: 3));
        s.Sites["O06"].Colony!.Levels[Structure.Spire] = 8;
        var p = new Play(s);
        foreach (var t in new[] { "M05", "M09", "M12" }) p.Launch(SeatA, "O06", t, "conquest", new { raider = 10, anchor = 1 });
        var arrivals = p.S.Fleets.Values.Select(f => f.ArriveMs).ToList();
        // Make all three complete on one instant by aligning their clocks.
        p.To(arrivals.Max());
        foreach (var t in new[] { "M05", "M09", "M12" }) Assert.NotNull(p.S.Sites[t].Occupation);
        p.To(arrivals.Max() + 5 * 3_600_000L);
        Assert.Equal(1, p.S.Sites.Values.Count(x => x.OwnerId == SeatC));
        Assert.Equal(2, p.Reports.Count(r => r.Kind == "transfer"));
        Assert.All(p.S.Sites.Values.Where(x => x.OwnerId == SeatC), x => Assert.Null(x.Occupation));
        AddTo(p.S, "O06", "anchor", 1);
        Assert.Equal("last_colony", p.TryLaunch(SeatA, "O06", p.S.Sites.Values.Single(x => x.OwnerId == SeatC).Id, "conquest", new { anchor = 1 }).Code);
    }

    [Fact]
    public void A_last_colony_can_be_raided_but_a_conquest_is_refused_and_one_in_flight_turns_home()
    {
        var s = CinderCrossing();
        var p = new Play(s);
        var second = p.Launch(SeatA, "O06", "M09", "conquest", new { raider = 4, anchor = 1 });
        Give(p.S, "M05", null, Fleet(), 1, 0, 0);
        p.To(p.S.Fleets[second].ArriveMs);
        Assert.Equal(FleetState.Returning, p.S.Fleets[second].State);
        Assert.Equal(4, p.S.Fleets[second].Ships["raider"]);
        AddTo(p.S, "O06", "anchor", 1);
        Assert.Equal("last_colony", p.TryLaunch(SeatA, "O06", "M09", "conquest", new { anchor = 1 }).Code);
        Assert.True(p.TryLaunch(SeatA, "O06", "M09", "raid", new { raider = 5 }).Ok);
    }

    [Fact]
    public void A_relay_is_never_a_protected_last_colony()
    {
        var s = CinderCrossing();
        s.Sites["M05"].Relay = true;
        Assert.True(new Simulation(s).IsLastColony(s.Sites["M09"]));
        Assert.False(new Simulation(s).IsLastColony(s.Sites["M05"]));
    }

    [Theory]
    [InlineData(5, 25, 5, 35)] // sighted thirty minutes out
    [InlineData(4, 51, 5, 20)] // already closer than that when the occupation begins
    public void Occupiers_and_their_allies_are_told_when_relief_comes_into_view(int leaveH, int leaveM, int seenH, int seenM)
    {
        var p = new Play(CinderCrossing());
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        p.To(leaveH, leaveM).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
        p.To(Play.At(seenH, seenM) - 1);
        Assert.DoesNotContain(p.Notices, n => n.Kind == "threat" && n.PlayerId == SeatA);
        p.To(seenH, seenM);
        Assert.Equal([SeatA, SeatB], p.Notices.Where(n => n.Kind == "threat" && n.PlayerId != SeatC).Select(n => n.PlayerId).Order());
        Assert.Single(p.Sim.ViewFor(SeatB).Threats);
    }

    [Fact]
    public void A_rival_claimant_must_beat_the_occupiers_and_starts_from_zero()
    {
        var p = Occupied(s => { Seat(s, "seat-d", "Dusk", "M02", Fleet(raider: 40, anchor: 2)); });
        p.To(8, 0).Launch("seat-d", "M02", "M05", "conquest", new { raider = 40, anchor = 2 });
        p.To(8, 45);
        var o = Frontier(p).Occupation!;
        Assert.Equal(("seat-d", Play.At(8, 45), Play.At(12, 45)), (o.OccupierId, o.StartedMs, p.Sim.ProjectOccupationEnd(Frontier(p))));
        Assert.DoesNotContain(p.S.Fleets.Values, f => f.OwnerId == SeatA);
        p.To(12, 45);
        Assert.Equal("seat-d", Frontier(p).OwnerId);
        Assert.Single(p.Reports, r => r.Kind == "transfer");
    }

    [Fact]
    public void Rest_hours_do_not_count_and_the_quote_says_so_before_launch()
    {
        // World time zero is 00:00 UTC here, so world hours are UTC hours. C rests 06:00 to 14:00.
        var s = CinderCrossing();
        s.RestWindows = true;
        s.Players[SeatC].RestStartHour = 6;
        var p = new Play(s);
        var q = p.Sim.QuoteLaunch(s.Players[SeatA], new LaunchPayload("O06", "M05", Mission.Conquest, Side.Owner, new() { ["raider"] = 10, ["interceptor"] = 6, ["anchor"] = 1 }, null, null, null));
        Assert.Equal(Play.At(17, 20), q.OccupationEndsMs); // 40 min before rest, then 3 h 20 after 14:00
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        p.To(5, 20);
        p.Must(SeatC, "rest.set", new { startHourUtc = 15 });
        p.To(10, 0);
        Assert.Equal(40 * 60_000L, p.Sim.ElapsedAt(Frontier(p).Occupation!, p.S.NowMs));
        p.To(17, 19);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
        p.To(17, 20);
        Assert.Equal(SeatA, Frontier(p).OwnerId);
        p.To(29, 21);
        Assert.Equal(15, p.Sim.RestHourOf(p.S.Players[SeatC]));
    }

    [Fact]
    public void Withdrawing_the_anchor_ends_the_claim_and_grace_blocks_a_second_one()
    {
        var p = Occupied();
        p.Must(SeatA, "fleet.recall", new { fleetId = p.S.Fleets.Values.Single().Id });
        Assert.Null(Frontier(p).Occupation);
        Assert.Equal(Play.At(5, 50), p.S.Fleets.Values.Single().ArriveMs);
        p.To(5, 50);
        Assert.Equal(12, p.Ships("O06", "raider"));

        var q = Occupied(s => Arm(s, "M09", Fleet(raider: 2, anchor: 1))).To(9, 20);
        Assert.Equal("grace", q.TryLaunch(SeatC, "M09", "M05", "conquest", new { raider = 2, anchor = 1 }).Code);
        q.To(11, 20);
        Assert.True(q.TryLaunch(SeatC, "M09", "M05", "conquest", new { raider = 2, anchor = 1 }).Ok);
    }

    [Fact]
    public void Allies_arriving_together_fight_as_one()
    {
        var s = CinderCrossing();
        Arm(s, "M05", Fleet(interceptor: 8)); // 8 x 12 x 1.x > either ally alone
        s.Sites["M05"].Colony!.Levels[Structure.Spire] = 1;
        Arm(s, "O06", Fleet(raider: 7)); Arm(s, "I01", Fleet(raider: 7));
        var p = new Play(s).To(5, 0);
        p.Launch(SeatA, "O06", "M05", "raid", new { raider = 7 }); // two hops
        p.To(5, 10).Launch(SeatB, "I01", "M05", "raid", new { raider = 7 }); // one hop
        p.To(5, 20);
        var b = p.LastBattle();
        Assert.True(b.Battle.ArrivingWins);
        Assert.Equal((16800, 10080), (b.Battle.ArrivingPower, b.Battle.HoldingPower));
        Assert.Equal(2, b.Battle.Arriving.Count);
    }

    [Fact]
    public void Loot_is_bounded_by_surviving_hold_and_the_protected_reserve()
    {
        var s = CinderCrossing();
        Arm(s, "M05", Fleet());
        s.Sites["M05"].Colony!.AlloyFx = Fx.Of(300);
        s.Sites["M05"].Colony!.PropellantFx = Fx.Of(2000);
        var p = new Play(s);
        var f = p.Launch(SeatA, "O06", "M05", "raid", new { raider = 14 });
        p.To(5, 10);
        var fleet = p.S.Fleets[f];
        var reserve = p.Sim.Reserve(Frontier(p));
        Assert.True(fleet.Alloy + fleet.Propellant <= 14 * 80);
        Assert.True(Fx.Floor(Frontier(p).Colony!.AlloyFx) >= reserve && Fx.Floor(Frontier(p).Colony!.PropellantFx) >= reserve);
        Assert.Equal(14 * 80, fleet.Alloy + fleet.Propellant);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
    }

    [Fact]
    public void Ships_whose_port_fell_find_another_and_nothing_is_ever_lost_to_politics()
    {
        var s2 = CinderCrossing();
        Arm(s2, "M05", Fleet(interceptor: 2, scout: 4));
        var q = new Play(s2);
        q.Launch(SeatC, "M05", "O15", "scout", new { scout = 4 });
        q.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        q.To(12, 0);
        Assert.Equal(SeatA, Frontier(q).OwnerId);
        Assert.Equal(6, q.Ships("M09", "scout")); // four that lost their port, two already there
    }

    [Fact]
    public void Newcomers_are_protected_until_they_attack_or_time_runs_out()
    {
        var s = Generation.Create(new WorldOptions("T", 3, 3, 0));
        var p = new Play(s);
        var a = p.Sim.AddPlayer("a", "Ada"); var b = p.Sim.AddPlayer("b", "Ben");
        AddTo(s, a.HomeId, "raider", 5);
        Give(s, "M10", "b", Fleet(), 1, 100, 100);
        Assert.Equal("protected", p.TryLaunch("a", a.HomeId, "M10", "raid", new { raider = 1 }).Code);
        p.To(48, 0);
        Assert.True(p.TryLaunch("a", a.HomeId, "M10", "raid", new { raider = 1 }).Ok);

        var s2 = Generation.Create(new WorldOptions("T", 3, 3, 0));
        var q = new Play(s2);
        a = q.Sim.AddPlayer("a", "Ada"); b = q.Sim.AddPlayer("b", "Ben");
        AddTo(s2, a.HomeId, "raider", 5);
        s2.Players["b"].ProtectedUntilMs = 0;
        Assert.NotNull(q.Sim.QuoteLaunch(a, new LaunchPayload(a.HomeId, b.HomeId, Mission.Raid, Side.Owner, new() { ["raider"] = 1 }, null, null, null)).Warning);
        q.Launch("a", a.HomeId, b.HomeId, "raid", new { raider = 1 });
        Assert.Equal(q.S.NowMs, a.ProtectedUntilMs);
    }

    private static void AddTo(WorldState s, string site, string ship, int n) { s.Sites[site].Colony!.Garrison[ship] = n; s.ShipsCreated[ship] = s.ShipsCreated.GetValueOrDefault(ship) + n; }

    [Fact]
    public void Convoys_unload_to_the_cap_bring_the_rest_back_and_never_land_under_occupation()
    {
        var s = CinderCrossing();
        Arm(s, "M09", Fleet(hauler: 5));
        s.Sites["M05"].Colony!.AlloyFx = Fx.Of(1700); // the cap at depot 2 is 1800
        var p = new Play(s);
        var f = p.Launch(SeatC, "M09", "M05", "supply", new { hauler = 5 }, cargo: new { alloy = 1000, propellant = 100 });
        p.To(5, 30);
        Assert.InRange(p.S.Fleets[f].Alloy, 900, 1000);
        Assert.Equal(0, p.S.Fleets[f].Propellant);
        p.To(6, 10);
        Assert.Equal(5, p.Ships("M09", "hauler"));

        var q = Occupied(x => Arm(x, "M09", Fleet(hauler: 5)));
        Assert.Equal("occupied", q.TryLaunch(SeatC, "M09", "M05", "supply", new { hauler = 1 }, cargo: new { alloy = 10, propellant = 0 }).Code);
    }

    [Fact]
    public void Holding_three_relays_for_a_day_wins_once_pauses_under_occupation_and_leaves_the_world_running()
    {
        var s = CinderCrossing();
        foreach (var x in s.Sites.Values) x.Relay = false;
        foreach (var id in new[] { "I10", "M15", "O12" }) { Give(s, id, SeatA, Fleet(), 1, 100, 100); s.Sites[id].Relay = true; }
        var p = new Play(s);
        p.Sim.TouchVictory();
        Assert.StartsWith("a:", s.Victory.Holder);
        p.To(28, 49);
        Assert.Null(s.Victory.Winner);
        p.To(28, 50);
        Assert.Equal("Lantern Compact", s.Victory.WinnerName);
        p.Must(SeatC, "build.enqueue", new { siteId = "M09", structure = "mine" });
        p.To(60, 0);
        Assert.Equal(Play.At(28, 50), s.Victory.WonMs);
    }

    [Fact]
    public void Views_never_contain_another_players_secrets()
    {
        var p = Occupied();
        var a = JsonSerializer.SerializeToElement(p.Sim.ViewFor(SeatA), SimJson.Options);
        var site = a.GetProperty("sites").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "M05");
        Assert.False(site.TryGetProperty("colony", out _));
        Assert.True(site.GetProperty("occupation").TryGetProperty("forces", out _));
        var c = p.Sim.ViewFor(SeatC);
        Assert.Empty(c.Fleets);
        Assert.NotNull(c.Sites.Single(x => x.Id == "M05").Occupation!.Forces);
        Assert.All(c.Sites.Where(x => x.Access == "none"), x => Assert.Null(x.Colony));
        Assert.Null(c.Alliance);
        p.To(9, 20);
        Assert.Equal("none", p.Sim.ViewFor(SeatC).Sites.Single(x => x.Id == "M05").Access);
        Assert.Null(p.Sim.ViewFor(SeatC).Sites.Single(x => x.Id == "M05").Colony);
    }

    [Theory]
    [InlineData("raid")]
    [InlineData("conquest")]
    public void A_stranger_who_dies_breaking_a_contested_occupation_leaves_the_orbit_to_the_relief(string mission)
    {
        var p = Occupied(s => Seat(s, "seat-d", "Dace", "O08", Fleet(raider: 9, interceptor: 1, anchor: 2)));
        p.To(5, 55).Launch("seat-d", "O08", "M05", mission, new { raider = 9, interceptor = 1, anchor = 2 }); // four hops at an anchor's pace: 06:55
        p.To(6, 0).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 8 }); // 96 against 120 guard at 06:40: contested until 07:10
        p.To(6, 41);
        Assert.NotNull(Frontier(p).Occupation!.ContestedUntilMs);
        p.To(6, 55); // 122 strike against 120 guard: the stranger wins, and loses everything
        Assert.Null(Frontier(p).Occupation);
        Assert.Empty(p.S.Fleets);
        Assert.Equal(8, p.Ships("M05", "raider")); // the relief is home, not stuck in orbit
        p.Must(SeatC, "build.enqueue", new { siteId = "M05", structure = "mine" });
        p.To(12, 0);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
    }

    [Fact]
    public void Giving_up_a_siege_bars_the_occupier_and_their_allies_for_two_hours_so_nobody_is_frozen_for_ever()
    {
        var p = Occupied().To(9, 19);
        p.Must(SeatA, "fleet.recall", new { fleetId = p.S.Fleets.Values.Single(f => f.State == FleetState.Occupying).Id });
        p.Must(SeatC, "build.enqueue", new { siteId = "M05", structure = "mine" });
        p.To(9, 49);
        Assert.Equal("withdrew", p.TryLaunch(SeatA, "O06", "M05", "conquest", new { raider = 8, anchor = 1 }).Code);
        Arm(p.S, "I01", Fleet(raider: 4, anchor: 1));
        Assert.Equal("withdrew", p.TryLaunch(SeatB, "I01", "M05", "conquest", new { raider = 4, anchor = 1 }).Code);
        p.To(11, 19);
        Assert.True(p.TryLaunch(SeatA, "O06", "M05", "conquest", new { raider = 8, anchor = 1 }).Ok);
    }

    [Theory]
    [InlineData("7", "0")]
    [InlineData("\"reinforce\"", "5")]
    [InlineData("\"sabotage\"", "\"owner\"")]
    public void Missions_that_do_not_exist_are_refused(string mission, string side)
    {
        var p = new Play(CinderCrossing());
        var json = $$"""{"originId":"O06","targetId":"M05","mission":{{mission}},"side":{{side}},"ships":{"raider":1},"laneKey":"{{Orbits.LaneKey(p.S, p.S.NowMs)}}"}""";
        Assert.False(p.Sim.Execute(SeatA, "fleet.launch", System.Text.Json.JsonDocument.Parse(json).RootElement).Ok);
        Assert.Empty(p.S.Fleets);
        var typed = new LaunchPayload("O06", "M05", (Mission)7, Side.Owner, new() { ["raider"] = 1 }, null, null, null);
        Assert.Equal("bad_mission", Assert.Throws<RuleException>(() => p.Sim.QuoteLaunch(p.S.Players[SeatA], typed)).Code);
    }

    [Fact]
    public void The_victory_count_resumes_when_a_strangers_raid_frees_the_relay()
    {
        var s = CinderCrossing();
        foreach (var x in s.Sites.Values) x.Relay = false;
        foreach (var id in new[] { "I10", "M15", "M05" }) { if (id != "M05") Give(s, id, SeatC, Fleet(), 1, 100, 100); s.Sites[id].Relay = true; }
        Seat(s, "seat-d", "Dace", "O12", Fleet(raider: 60));
        var p = new Play(s);
        p.Sim.TouchVictory();
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        p.To(5, 21);
        Assert.Null(p.S.Victory.RunningSinceMs);
        p.Launch("seat-d", "O12", "M05", "raid", new { raider = 60 });
        p.To(p.S.Fleets.Values.Single(f => f.OwnerId == "seat-d").ArriveMs);
        Assert.Null(p.S.Sites["M05"].Occupation);
        Assert.Equal(p.S.NowMs, p.S.Victory.RunningSinceMs);
    }
}
