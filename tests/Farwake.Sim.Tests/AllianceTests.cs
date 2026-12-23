using System.Text.Json;
using Farwake.Sim;
using static Farwake.Sim.Fixtures;
namespace Farwake.Sim.Tests;

/// <summary>Cooperation, and what is left of it when friends part. Cinder Crossing again: A and B allied, C alone, 04:50.</summary>
public class AllianceTests
{
    private const string SeatD = "seat-d", SeatE = "seat-e";
    private const long Min = 60_000, Hour = 60 * Min;

    private static SortedDictionary<string, int> Of(int raider = 0, int interceptor = 0, int anchor = 0, int hauler = 0)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, n) in new[] { ("raider", raider), ("interceptor", interceptor), ("anchor", anchor), ("hauler", hauler) }) if (n > 0) d[k] = n;
        return d;
    }

    /// <summary>Somebody is home in every seat, with two more captains: Dace at M01 and Eyre at O12.</summary>
    private static WorldState Five()
    {
        var s = CinderCrossing();
        Seat(s, SeatD, "Dace", "M01", Of(raider: 20, interceptor: 20, hauler: 4));
        Seat(s, SeatE, "Eyre", "O12", Of(interceptor: 6));
        foreach (var p in s.Players.Values) p.Vacant = false;
        return s;
    }

    private static Alliance Lantern(Play p) => p.S.Alliances.Values.Single(a => a.Tag == "LMP");
    private static string LeaderOf(Alliance a) => a.Members.Single(m => m.Role == Role.Leader).PlayerId;
    private static Site Frontier(Play p) => p.S.Sites["M05"];
    private static Alliance? Seen(Play p, string who) => p.Sim.ViewFor(who).Alliance;
    private static void Recruit(Play p, string by, string who)
    {
        p.Must(by, "alliance.invite", new { playerId = who });
        p.Must(who, "alliance.accept", new { allianceId = p.S.Players[by].AllianceId });
    }
    private static string IdFrom(CommandResult r, string name) => JsonSerializer.SerializeToElement(r.Data, SimJson.Options).GetProperty(name).GetString()!;

    /// <summary>A holds M05's orbit from 05:20 with 8 raiders, 5 interceptors and the anchor: 120 guard, due 09:20.</summary>
    private static Play Occupied(WorldState s)
    {
        var p = new Play(s);
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        return p.To(5, 20);
    }

    // ---- Membership ----

    [Fact]
    public void Founding_checks_name_tag_and_uniqueness_before_anything_changes()
    {
        var p = new Play(Five());
        string Code(string name, string tag) => p.Do(SeatC, "alliance.create", new { name, tag }).Code;
        Assert.Equal("bad_name", Code("  x\u0007y ", "NW"));
        Assert.Equal("bad_name", Code(new string('n', 25), "NW"));
        Assert.Equal("bad_tag", Code("Night Watch", "N"));
        Assert.Equal("bad_tag", Code("Night Watch", "N-W"));
        Assert.Equal("name_taken", Code("lantern COMPACT", "NW"));
        Assert.Equal("tag_taken", Code("Night Watch", "lmp"));
        Assert.Equal("in_alliance", p.Do(SeatA, "alliance.create", new { name = "Second", tag = "TWO" }).Code);
        Assert.Single(p.S.Alliances);
        p.Must(SeatC, "alliance.create", new { name = " Night \n Watch ", tag = "nw" });
        var made = p.S.Alliances[p.S.Players[SeatC].AllianceId!];
        Assert.Equal(("Night Watch", "NW", SeatC), (made.Name, made.Tag, LeaderOf(made)));
    }

    [Fact]
    public void Roles_decide_who_may_invite_remove_promote_and_rally()
    {
        var p = new Play(Five());
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.invite", new { playerId = SeatD }).Code);
        Recruit(p, SeatA, SeatD);
        Recruit(p, SeatA, SeatE);
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.kick", new { playerId = SeatD }).Code);
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.role", new { playerId = SeatD, role = "officer" }).Code);
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.rally", new { siteId = "M05", arriveByMs = p.S.NowMs + Hour }).Code);
        p.Must(SeatA, "alliance.role", new { playerId = SeatB, role = "officer" });
        p.Must(SeatA, "alliance.role", new { playerId = SeatD, role = "officer" });
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.kick", new { playerId = SeatD }).Code);
        Assert.Equal("not_allowed", p.Do(SeatB, "alliance.kick", new { playerId = SeatA }).Code);
        Assert.Equal("yourself", p.Do(SeatA, "alliance.kick", new { playerId = SeatA }).Code);
        Assert.Equal("bad_role", p.Do(SeatA, "alliance.role", new { playerId = SeatB, role = 7 }).Code);
        Assert.Equal("bad_payload", p.Do(SeatA, "alliance.role", new { playerId = SeatB, role = "emperor" }).Code);
        p.Must(SeatB, "alliance.rally", new { siteId = "M05", arriveByMs = p.S.NowMs + Hour });
        p.Must(SeatB, "alliance.kick", new { playerId = SeatE });
        Assert.Null(p.S.Players[SeatE].AllianceId);
        p.Must(SeatA, "alliance.role", new { playerId = SeatB, role = "leader" });
        Assert.Equal((SeatB, Role.Officer), (LeaderOf(Lantern(p)), Lantern(p).Members.Single(m => m.PlayerId == SeatA).Role));
    }

    [Fact]
    public void A_leaving_leader_is_followed_by_the_longest_serving_officer_then_member_and_the_last_one_out_ends_it()
    {
        var p = new Play(Five());
        p.To(5, 0);
        Recruit(p, SeatA, SeatD);
        p.To(5, 10);
        Recruit(p, SeatA, SeatE);
        p.Must(SeatA, "alliance.invite", new { playerId = SeatC });
        p.Must(SeatA, "alliance.role", new { playerId = SeatE, role = "officer" });
        p.Must(SeatA, "alliance.leave", new { });
        Assert.Equal(SeatE, LeaderOf(Lantern(p)));          // the only officer, though the newest
        Assert.Empty(Lantern(p).Invites);                   // A's invitation left with A
        p.Must(SeatE, "alliance.leave", new { });
        Assert.Equal(SeatB, LeaderOf(Lantern(p)));          // no officers: longest-serving member
        p.Must(SeatB, "alliance.invite", new { playerId = SeatC });
        p.Must(SeatB, "alliance.leave", new { });
        p.Must(SeatD, "alliance.leave", new { });
        Assert.Empty(p.S.Alliances);
        Assert.Empty(p.Sim.ViewFor(SeatC).AllianceInvites);
        Assert.Equal("no_such_invite", p.Do(SeatC, "alliance.accept", new { allianceId = "A1" }).Code);
    }

    [Fact]
    public void Joining_waits_out_the_bar_the_limit_and_an_occupation_between_the_two_sides()
    {
        var p = Occupied(Five());
        p.Must(SeatA, "alliance.invite", new { playerId = SeatC });
        Assert.Equal("at_war", p.Do(SeatC, "alliance.accept", new { allianceId = Lantern(p).Id }).Code);
        Assert.Null(p.S.Players[SeatC].AllianceId);
        p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
        p.To(p.S.Fleets.Values.Single(f => f.OwnerId == SeatC).ArriveMs);
        Assert.Null(Frontier(p).Occupation);
        p.Must(SeatC, "alliance.accept", new { allianceId = Lantern(p).Id });
        Recruit(p, SeatA, SeatD);
        Recruit(p, SeatA, SeatE);
        Seat(p.S, "seat-f", "Farrow", "O16", Of(interceptor: 1)).Vacant = false;
        Assert.Equal("full", p.Do(SeatA, "alliance.invite", new { playerId = "seat-f" }).Code);

        p.Must(SeatD, "alliance.leave", new { });
        var left = p.S.NowMs;
        p.Must(SeatA, "alliance.invite", new { playerId = SeatD });
        p.To(left + 12 * Hour - 1);
        Assert.Equal("barred", p.Do(SeatD, "alliance.accept", new { allianceId = Lantern(p).Id }).Code);
        Assert.Equal("barred", p.Do(SeatD, "alliance.create", new { name = "Own Way", tag = "OWN" }).Code);
        p.To(left + 12 * Hour);
        p.Must(SeatD, "alliance.accept", new { allianceId = Lantern(p).Id });
    }

    [Fact]
    public void A_hostile_fleet_already_in_flight_turns_home_once_its_target_is_an_ally()
    {
        var p = new Play(Five());
        var raid = p.Launch(SeatC, "M09", "M01", "raid", new { raider = 5 });
        p.To(p.S.Fleets[raid].ArriveMs - 20 * Min);
        Assert.Single(p.Sim.ViewFor(SeatD).Threats);
        p.Must(SeatC, "alliance.create", new { name = "Night Watch", tag = "NW" });
        Recruit(p, SeatC, SeatD);
        Assert.Empty(p.Sim.ViewFor(SeatD).Threats);
        p.To(p.S.Fleets[raid].ArriveMs);
        Assert.Equal((FleetState.Returning, 5), (p.S.Fleets[raid].State, p.S.Fleets[raid].Ships["raider"]));
        Assert.DoesNotContain(p.Reports, r => r.Kind == "battle");
    }

    // ---- Parting ----

    [Fact]
    public void Ships_lent_or_on_their_way_go_home_when_allies_part()
    {
        var p = new Play(Five());
        var stationed = p.Launch(SeatB, "I01", "O06", "reinforce", new { interceptor = 4 });
        p.To(p.S.Fleets[stationed].ArriveMs);
        Assert.Equal(FleetState.Support, p.S.Fleets[stationed].State);
        var flying = p.Launch(SeatB, "I01", "O06", "reinforce", new { interceptor = 3 });
        var convoy = p.Launch(SeatA, "O06", "I01", "supply", new { hauler = 2 }, cargo: new { alloy = 200, propellant = 0 });
        var elsewhere = p.Launch(SeatB, "I01", "M09", "scout", new { scout = 1 });
        var t = p.S.NowMs + 7 * Min;
        p.To(t).Must(SeatB, "alliance.leave", new { });

        Assert.Equal((FleetState.Returning, p.S.Fleets[stationed].WakeMs), (p.S.Fleets[stationed].State, p.S.Fleets[stationed].ArriveMs - t));
        Assert.All(new[] { flying, convoy }, id => Assert.Equal((FleetState.Returning, 7 * Min), (p.S.Fleets[id].State, p.S.Fleets[id].ArriveMs - t)));
        Assert.Equal(200, p.S.Fleets[convoy].Alloy);
        Assert.Equal(FleetState.Outbound, p.S.Fleets[elsewhere].State);
        Assert.Equal("none", p.Sim.ViewFor(SeatA).Sites.Single(s => s.Id == "I01").Access);
        Assert.DoesNotContain(p.Sim.ViewFor(SeatA).Fleets, f => f.OwnerId == SeatB);
        p.Restart().To(t + 12 * Hour);
        Assert.Equal((16, 2), (p.Ships("I01", "interceptor"), p.Ships("I01", "raider")));
    }

    [Theory, InlineData(SeatB), InlineData(SeatA)]
    public void Leaving_a_joint_occupation_sends_the_supporters_home_and_the_occupier_carries_on_alone(string leaver)
    {
        var p = Occupied(Five());
        var help = p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 12 }, side: "occupier");
        p.To(5, 40);
        Assert.Equal(FleetState.Occupying, p.S.Fleets[help].State);
        p.Must(leaver, "alliance.leave", new { });
        Assert.Equal((FleetState.Returning, 12), (p.S.Fleets[help].State, p.S.Fleets[help].Ships["interceptor"]));
        p.To(9, 20);
        Assert.Equal(SeatA, Frontier(p).OwnerId);
        Assert.DoesNotContain(p.S.Fleets.Values, f => f.OwnerId == SeatB && f.TargetId == "M05");
        Assert.Equal(16, p.Ships("I01", "interceptor"));
    }

    /// <summary>B's twelve interceptors are holding A's contested orbit when B walks out. They must neither vanish, nor fight for A, nor stop the clock for ever.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void An_ally_who_leaves_a_contested_orbit_takes_the_ships_along_and_the_battle_is_still_decided_on_time(bool kicked)
    {
        var s = Five();
        Give(s, "M09", SeatC, Of(raider: 17), 4, 2500, 2000);
        var p = Occupied(s);
        var help = p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 12 }, side: "occupier");
        p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 17 });
        p.To(6, 0);                                         // 204 strike against 264 guard: contested until 06:30
        var o = Frontier(p).Occupation!;
        Assert.Equal((Play.At(6, 30), 40 * Min), (o.ContestedUntilMs, o.ElapsedMs));
        Assert.Equal("contested", p.Do(SeatB, "fleet.recall", new { fleetId = help }).Code);

        p.To(6, 10);
        if (kicked) p.Must(SeatA, "alliance.kick", new { playerId = SeatB }); else p.Must(SeatB, "alliance.leave", new { });
        Assert.Equal((FleetState.Returning, 12), (p.S.Fleets[help].State, p.S.Fleets[help].Ships["interceptor"]));
        Assert.Equal((Play.At(6, 30), (long?)null), (o.ContestedUntilMs, o.RunningSinceMs));
        p.Restart().To(6, 30);
        var fight = p.LastBattle();
        Assert.True(fight.Battle.ArrivingWins);             // 204 v 120, without B
        Assert.Equal(12000, fight.Battle.HoldingPower);
        Assert.DoesNotContain(fight.Battle.Holding, f => f.OwnerId == SeatB);
        Assert.Null(Frontier(p).Occupation);
        p.To(8, 0);
        Assert.Equal(16, p.Ships("I01", "interceptor"));
    }

    [Fact]
    public void When_the_last_relief_leaves_a_contested_orbit_the_clock_resumes_where_it_stopped()
    {
        var s = Five();
        Ally(s, "Night Watch", "NW", SeatC, SeatD);
        var p = Occupied(s).To(6, 0);
        var relief = p.Launch(SeatD, "M01", "M05", "reinforce", new { raider = 8 });
        var haulers = p.Launch(SeatD, "M01", "M05", "reinforce", new { hauler = 2 });
        p.To(p.S.Fleets[relief].ArriveMs);                  // 96 strike against 120 guard
        var o = Frontier(p).Occupation!;
        var (began, elapsed) = (p.S.NowMs, o.ElapsedMs);
        Assert.Equal((began + 30 * Min, FleetState.Relief), (o.ContestedUntilMs, p.S.Fleets[haulers].State));
        p.To(began + 10 * Min).Must(SeatC, "alliance.kick", new { playerId = SeatD });
        Assert.All(new[] { relief, haulers }, id => Assert.Equal(FleetState.Returning, p.S.Fleets[id].State));
        Assert.Equal(((long?)null, (long?)p.S.NowMs, elapsed), (o.ContestedUntilMs, o.RunningSinceMs, o.ElapsedMs));
        p.Restart().To(began + 31 * Min);
        Assert.DoesNotContain(p.Reports, r => r.Title.StartsWith("Relief"));
        p.To(9, 29);
        Assert.Equal(SeatC, Frontier(p).OwnerId);
        p.To(9, 30);                                        // 09:20 plus the ten contested minutes
        Assert.Equal(SeatA, Frontier(p).OwnerId);
        Assert.Equal((20, 4), (p.Ships("M01", "raider"), p.Ships("M01", "hauler")));
    }

    [Fact]
    public void Relief_that_cannot_fight_alone_goes_home_too_and_a_clock_already_full_completes_in_the_same_instant()
    {
        var s = Five();
        Ally(s, "Night Watch", "NW", SeatC, SeatD);
        Give(s, "M09", SeatC, Of(hauler: 1), 4, 2500, 2000);
        var p = Occupied(s);
        var hops = Orbits.Route(p.S, "M01", "M05", Play.At(8, 40)).Count - 1;
        p.To(Play.At(9, 20) - hops * 10 * Min);
        var relief = p.Launch(SeatD, "M01", "M05", "reinforce", new { raider = 8 });
        p.To(9, 20);
        Assert.Equal((Play.At(9, 50), 4 * Hour), (Frontier(p).Occupation!.ContestedUntilMs, Frontier(p).Occupation!.ElapsedMs));
        var own = p.Launch(SeatC, "M09", "M05", "reinforce", new { hauler = 1 });
        p.To(Math.Min(p.S.Fleets[own].ArriveMs, Play.At(9, 49)));
        Assert.Equal(p.S.Fleets[own].ArriveMs <= p.S.NowMs ? FleetState.Relief : FleetState.Outbound, p.S.Fleets[own].State);
        var t = p.S.NowMs;
        p.Must(SeatD, "alliance.leave", new { });
        Assert.Equal(FleetState.Returning, p.S.Fleets[relief].State);
        p.To(t);
        Assert.Equal((SeatA, t), (Frontier(p).OwnerId, Frontier(p).Colony!.AcquiredMs));
    }

    [Fact]
    public void A_truce_blocks_the_pounce_both_ways_and_ends_at_exactly_twelve_hours()
    {
        var p = Occupied(Five());
        p.Must(SeatB, "alliance.leave", new { });
        Assert.Equal("truce", p.TryLaunch(SeatB, "I01", "O06", "raid", new { raider = 1 }).Code);
        Assert.Equal("truce", p.TryLaunch(SeatA, "O06", "I01", "raid", new { raider = 1 }).Code);
        Assert.Equal("truce", p.TryLaunch(SeatB, "I01", "M05", "raid", new { raider = 1 }).Code);   // C's colony, but A's orbit
        Assert.True(p.TryLaunch(SeatB, "I01", "O06", "scout", new { scout = 1 }).Ok);
        p.To(Play.At(17, 20) - 1);
        Assert.Equal("truce", p.TryLaunch(SeatB, "I01", "O06", "raid", new { raider = 1 }).Code);
        Assert.Equal("truce", p.TryLaunch(SeatA, "O06", "I01", "raid", new { raider = 1 }).Code);
        p.To(17, 20);
        Assert.True(p.TryLaunch(SeatB, "I01", "O06", "raid", new { raider = 1 }).Ok);
        Assert.True(p.TryLaunch(SeatA, "O06", "I01", "raid", new { raider = 1 }).Ok);
    }

    [Fact]
    public void A_raid_sent_before_leaving_cannot_be_turned_into_a_pounce_on_the_former_allys_orbit()
    {
        var p = new Play(Five());
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        var raid = p.Launch(SeatB, "I01", "M05", "raid", new { raider = 2 });
        p.To(5, 0).Must(SeatB, "alliance.leave", new { });
        Assert.Equal(FleetState.Outbound, p.S.Fleets[raid].State);
        p.To(p.S.Fleets[raid].ArriveMs);
        Assert.Equal((FleetState.Returning, 2), (p.S.Fleets[raid].State, p.S.Fleets[raid].Ships["raider"]));
        Assert.NotNull(Frontier(p).Occupation);
    }

    [Fact]
    public void Relays_held_together_stop_counting_when_the_holders_part()
    {
        var s = Five();
        var relays = s.Sites.Values.Where(x => x.Relay).Select(x => x.Id).ToList();
        for (var i = 0; i < 3; i++) { Give(s, relays[i], i == 0 ? SeatA : SeatB, Of(interceptor: 1), 1, 100, 100); s.Sites[relays[i]].Relay = true; }
        var p = new Play(s);
        p.Sim.TouchVictory();
        Assert.Equal("a:" + Lantern(p).Id, p.S.Victory.Holder);
        p.To(10, 0).Must(SeatB, "alliance.leave", new { });
        Assert.Null(p.S.Victory.Holder);
        p.To(40, 0);
        Assert.Null(p.S.Victory.Winner);
    }

    // ---- SOS and relief ----

    [Fact]
    public void An_occupiers_deadline_is_the_first_visible_arrival_and_help_must_land_before_it()
    {
        var p = Occupied(Five());
        Assert.Equal("no_threat", p.Do(SeatA, "sos.raise", new { siteId = "O06" }).Code);
        Assert.Equal("not_yours", p.Do(SeatA, "sos.raise", new { siteId = "M09" }).Code);
        p.To(5, 25).Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 });
        p.To(Play.At(5, 35) - 1);
        var sos = IdFrom(p.Must(SeatA, "sos.raise", new { siteId = "M05", note = "Hold with me" }), "sosId");
        Assert.Equal(Play.At(9, 20), Seen(p, SeatB)!.Sos.Single().DeadlineMs);
        p.To(5, 35);                                        // thirty minutes out, the relief is in sight
        Assert.Equal(Play.At(6, 5), Seen(p, SeatB)!.Sos.Single().DeadlineMs);
        Assert.Equal(sos, IdFrom(p.Must(SeatA, "sos.raise", new { siteId = "M05" }), "sosId"));
        Assert.Equal((Play.At(6, 5), "Hold with me"), (Lantern(p).Sos.Single().DeadlineMs, Lantern(p).Sos.Single().Note));
        Assert.Single(p.Notices, n => n.PlayerId == SeatB && n.Kind == "sos");

        p.To(5, 50);
        var trip = p.Sim.PlanRelief(SeatB, sos).Options.Single();
        Assert.Equal((1, Play.At(6, 0), 5 * Min, true, true), (trip.Now!.Hops, trip.Now.ArriveMs, trip.Now.MarginMs, trip.Now.InTime, trip.Affordable));
        Assert.Equal((12 + 4, 2), (trip.Ships["interceptor"], trip.Ships["raider"]));
        p.To(5, 55);
        trip = p.Sim.PlanRelief(SeatB, sos).Options.Single();
        Assert.Equal((0L, false), (trip.Now!.MarginMs, trip.Now.InTime));
        // And that is the truth: a tie at 06:05 comes too late, because relief lands first.
        var late = p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 12 }, side: "occupier");
        p.To(6, 5);
        Assert.Null(Frontier(p).Occupation);
        Assert.Equal((FleetState.Returning, 12), (p.S.Fleets[late].State, p.S.Fleets[late].Ships["interceptor"]));
        Assert.Empty(Seen(p, SeatB)!.Sos);                  // its cause is over, so it is not shown
        Assert.Equal("no_such_sos", p.Do(SeatB, "sos.pledge", new { sosId = sos, siteId = "I01", etaMs = p.S.NowMs + Hour }).Code);
    }

    /// <summary>M05 is A's this time and C's raiders are due at 05:30. From I01 the way is five hops until the inner ring turns at 05:00, then one.</summary>
    [Fact]
    public void The_planner_says_wait_for_the_turn_then_finds_the_one_hop_bridge_and_an_exact_tie_still_counts()
    {
        var s = Five();
        Give(s, "M05", SeatA, Of(interceptor: 2), 2, 1200, 900);
        Give(s, "I02", SeatB, Of(hauler: 3), 1, 500, 500);
        Give(s, "I12", SeatB, Of(raider: 1), 1, 500, 500);
        var p = new Play(s);
        p.Launch(SeatC, "M09", "M05", "raid", new { raider = 14 });
        p.To(4, 50);
        var sos = IdFrom(p.Must(SeatA, "sos.raise", new { siteId = "M05" }), "sosId");
        var plan = p.Sim.PlanRelief(SeatB, sos);
        Assert.Equal(("incoming", Play.At(5, 30), Play.At(5, 0)), (plan.Cause, plan.DeadlineMs, plan.NextTurnMs));
        Assert.Equal(["I01", "I12", "I02"], plan.Options.Select(o => o.SiteId));
        var best = plan.Options[0];
        Assert.Equal((5, Play.At(5, 40), -10 * Min, false), (best.Now!.Hops, best.Now.ArriveMs, best.Now.MarginMs, best.Now.InTime));
        Assert.Equal((Play.At(5, 0), Play.At(5, 10), 1, 20 * Min), (best.Later!.DepartMs, best.Later.ArriveMs, best.Later.Hops, best.Later.MarginMs));
        Assert.True(best.WaitIsBetter);
        Assert.Contains("No interceptors or raiders", plan.Options[2].Blocked);
        var quote = p.Sim.QuoteLaunch(p.S.Players[SeatB], new LaunchPayload("I01", "M05", Mission.Reinforce, Side.Owner, new(best.Ships), null, null, null));
        Assert.Equal((quote.Fuel, quote.ArriveMs), (best.Now.Fuel, best.Now.ArriveMs));

        p.To(5, 0);
        best = p.Sim.PlanRelief(SeatB, sos).Options[0];
        Assert.Equal((1, Play.At(5, 10), false), (best.Now!.Hops, best.Now.ArriveMs, best.WaitIsBetter));
        p.To(5, 20);
        best = p.Sim.PlanRelief(SeatB, sos).Options[0];
        Assert.Equal((0L, true), (best.Now!.MarginMs, best.Now.InTime));
        p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 16 });
        p.To(5, 30);
        Assert.False(p.LastBattle().Battle.ArrivingWins);
        Assert.Empty(Seen(p, SeatA)!.Sos);
    }

    [Fact]
    public void An_owners_deadline_follows_the_siege_from_warning_to_occupation_to_contest()
    {
        var s = Five();
        Ally(s, "Night Watch", "NW", SeatC, SeatD);
        s.Sites["M05"].Colony!.Levels[Structure.Sensor] = 1;
        var p = new Play(s);
        p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        p.Must(SeatC, "sos.raise", new { siteId = "M05" });
        long Deadline() => Seen(p, SeatD)!.Sos.Single().DeadlineMs;
        Assert.Equal(Play.At(5, 20), Deadline());
        p.To(5, 20);
        Assert.Equal(Play.At(9, 20), Deadline());
        p.To(6, 0);
        var relief = p.Launch(SeatD, "M01", "M05", "reinforce", new { raider = 8 });
        Assert.Equal(p.S.Alliances[p.S.Players[SeatC].AllianceId!].Sos.Single().Id, p.S.Fleets[relief].SosId);
        p.To(p.S.Fleets[relief].ArriveMs);
        Assert.Equal(p.S.NowMs + 30 * Min, Deadline());
        Assert.Null(p.Sim.ViewFor(SeatB).Alliance!.Sos.FirstOrDefault());
    }

    [Fact]
    public void A_pledge_is_only_an_intention_until_the_fleet_leaves()
    {
        var p = Occupied(Five());
        var sos = IdFrom(p.Must(SeatA, "sos.raise", new { siteId = "M05" }), "sosId");
        Assert.Equal("own_sos", p.Do(SeatA, "sos.pledge", new { sosId = sos, siteId = "O06", etaMs = Play.At(6, 0) }).Code);
        Assert.Equal("not_yours", p.Do(SeatB, "sos.pledge", new { sosId = sos, siteId = "O06", etaMs = Play.At(6, 0) }).Code);
        Assert.Equal("bad_time", p.Do(SeatB, "sos.pledge", new { sosId = sos, siteId = "I01", etaMs = p.S.NowMs }).Code);
        p.Must(SeatB, "sos.pledge", new { sosId = sos, siteId = "I01", etaMs = Play.At(6, 0) });
        p.Must(SeatB, "sos.pledge", new { sosId = sos, siteId = "I01", etaMs = Play.At(5, 50) });
        Assert.Equal(Play.At(5, 50), Seen(p, SeatA)!.Sos.Single().Pledges.Single().EtaMs);
        Assert.Empty(p.S.Fleets.Values.Where(f => f.OwnerId == SeatB));
        var f = p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 12 }, side: "occupier");
        Assert.Equal(sos, p.S.Fleets[f].SosId);
        Assert.Empty(Seen(p, SeatA)!.Sos.Single().Pledges);
        p.Must(SeatB, "sos.pledge", new { sosId = sos, siteId = "I01", etaMs = Play.At(6, 0) });
        p.Must(SeatB, "sos.pledge", new { sosId = sos });
        Assert.Empty(Lantern(p).Sos.Single().Pledges);
        Assert.Equal("not_allowed", p.Do(SeatB, "sos.close", new { sosId = sos }).Code);
        p.Must(SeatA, "sos.close", new { sosId = sos });
        Assert.Empty(Lantern(p).Sos);
    }

    // ---- Channel, marks and privacy ----

    [Fact]
    public void Text_is_plain_short_and_kept_to_the_last_two_hundred_lines()
    {
        var p = new Play(Five());
        CommandResult Raw(string json) => p.Sim.Execute(SeatA, "alliance.say", JsonDocument.Parse(json).RootElement);
        p.Must(SeatA, "alliance.say", new { text = "  <b>hold</b>\r\n\u0000the\u202E line\t " });
        Assert.Equal("<b>hold</b> the line", Lantern(p).Channel[^1].Text);
        Assert.Equal("empty", p.Do(SeatA, "alliance.say", new { text = " \u0007\n " }).Code);
        Assert.Equal("empty", p.Do(SeatA, "alliance.say", new { }).Code);
        Assert.Equal("bad_payload", Raw("""{"text":"\ud800"}""").Code);
        Assert.Equal("bad_payload", Raw("""{"text":7}""").Code);
        Assert.Equal("too_long", p.Do(SeatA, "alliance.say", new { text = new string('x', 401) }).Code);
        p.Must(SeatA, "alliance.say", new { text = new string('x', 400) });
        for (var i = 0; i < 205; i++) p.Must(SeatB, "alliance.say", new { text = $"line {i}" });
        Assert.Equal((200, "line 5", "line 204"), (Lantern(p).Channel.Count, Lantern(p).Channel[0].Text, Lantern(p).Channel[^1].Text));

        foreach (var site in p.S.Sites.Keys.Take(35)) p.Must(SeatB, "alliance.ping", new { siteId = site, kind = "watch" });
        p.Must(SeatB, "alliance.ping", new { siteId = "I20".Replace("20", "10"), kind = "strike", note = "here" });
        Assert.Equal(30, Lantern(p).Pings.Count);
        Assert.Equal("bad_ping", p.Do(SeatB, "alliance.ping", new { siteId = "I10", kind = "<img>" }).Code);
        Assert.Equal("bad_time", p.Do(SeatA, "alliance.rally", new { siteId = "I10", arriveByMs = p.S.NowMs }).Code);
        p.Must(SeatA, "alliance.rally", new { siteId = "I10", arriveByMs = p.S.NowMs + Hour });
        Assert.NotNull(Seen(p, SeatB)!.Rally);
        p.To(p.S.NowMs + Hour);
        Assert.Null(Seen(p, SeatB)!.Rally);
    }

    [Fact]
    public void Another_alliances_ids_answer_exactly_like_ids_that_do_not_exist()
    {
        var p = Occupied(Five());
        p.Must(SeatC, "alliance.create", new { name = "Night Watch", tag = "NW" });
        var sos = IdFrom(p.Must(SeatA, "sos.raise", new { siteId = "M05" }), "sosId");
        p.Must(SeatB, "alliance.ping", new { siteId = "M05", kind = "watch" });
        var ping = Lantern(p).Pings.Single().Id;
        void Same(string type, Func<string, object> payload, string real)
        {
            CommandResult a = p.Do(SeatC, type, payload(real)), b = p.Do(SeatC, type, payload("Z999"));
            Assert.False(a.Ok);
            Assert.Equal((b.Code, b.Message), (a.Code, a.Message));
        }
        Same("sos.close", id => new { sosId = id }, sos);
        Same("sos.pledge", id => new { sosId = id, siteId = "M09", etaMs = Play.At(9, 0) }, sos);
        Same("alliance.unping", id => new { pingId = id }, ping);
        Same("alliance.accept", id => new { allianceId = id }, Lantern(p).Id);
        Same("alliance.decline", id => new { allianceId = id }, Lantern(p).Id);
        Same("alliance.kick", id => new { playerId = id }, SeatA);
        Assert.Equal("no_such_sos", Assert.Throws<RuleException>(() => p.Sim.PlanRelief(SeatC, sos)).Code);
        Assert.Equal("no_such_sos", Assert.Throws<RuleException>(() => p.Sim.PlanRelief(SeatE, sos)).Code);
        Assert.Equal("no_alliance", p.Do(SeatE, "sos.raise", new { siteId = "O12" }).Code);
        Assert.DoesNotContain("Lantern Compact", JsonSerializer.Serialize(p.Sim.ViewFor(SeatC), SimJson.Options));
    }
}
