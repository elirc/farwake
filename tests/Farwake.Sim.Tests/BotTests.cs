using System.Text.Json;
using Farwake.Sim;

namespace Farwake.Sim.Tests;

public class BotTests
{
    private const long Minute = 60_000, Hour = 60 * Minute;
    private const string Me = Fixtures.SeatA;

    internal static Play Ground()
    {
        var p = new Play(Fixtures.Create("proving-ground").State);
        p.Sim.TakeSeat(Me, "Tester");
        return p;
    }
    internal static string Found(Play p) { p.Must(Me, "alliance.create", new { name = "Test Pact", tag = "TST" }); return Me; }
    private static string Refusal(Action act) => Assert.Throws<RuleException>(act).Code;

    [Fact]
    public void Ordinary_worlds_have_no_bots_and_no_test_controls()
    {
        var sim = new Simulation(Generation.Create(new WorldOptions("T", 5, 5, 1)));
        sim.AddPlayer("p", "Person");
        Assert.Equal("not_a_sandbox", Refusal(() => sim.SpawnBot(new BotSpec())));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.Grant("p", sim.S.Players["p"].HomeId, null, 1, 0)));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.Equip("p", BotStrength.Veteran)));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.DirectBot("p", "raid", "O01", null)));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.DirectAllBots("raid", "O01", null)));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.SetBot("p", null, null, null, null)));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.AllyBot("p", "p")));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.BringBack(sim.S)));
    }

    [Fact]
    public void Controls_reach_bots_and_nobody_else()
    {
        var p = new Play(Fixtures.Create("first-wake").State); // has a server-run rival
        p.Sim.TakeSeat(Me, "Tester");
        foreach (var other in new[] { Me, Fixtures.SeatC, "nobody" })
        {
            Assert.Equal("not_a_bot", Refusal(() => p.Sim.DirectBot(other, "recall", null, null)));
            Assert.Equal("not_a_bot", Refusal(() => p.Sim.SetBot(other, BotStyle.Idle, null, null, null)));
        }
        Assert.Equal("not_yours", Refusal(() => p.Sim.Grant(Me, p.S.Players[Fixtures.SeatC].HomeId, null, 5, 5)));
        Assert.Equal("bad_bot", Refusal(() => p.Sim.SpawnBot(new BotSpec(EveryMinutes: 1))));
        Assert.Equal("bad_bot", Refusal(() => p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)9))));
    }

    [Fact]
    public void Bots_fill_berths_then_outposts_up_to_twenty_captains()
    {
        var p = Ground();
        for (var i = 0; i < 19; i++) { p.Sim.SpawnBot(new BotSpec(Strength: (BotStrength)(i % 3))); p.Check(); }
        Assert.Equal(20, p.S.Players.Values.Select(x => x.Name).Distinct().Count());
        Assert.Equal(20, p.S.Players.Values.Select(x => x.HomeId).Distinct().Count());
        Assert.Equal("world_full", Refusal(() => p.Sim.SpawnBot(new BotSpec())));
        // A seat given up is used again, by a bot or a person.
        var gone = p.Sim.Bots()[3].Id;
        p.Sim.VacateSeat(gone);
        Assert.DoesNotContain(p.Sim.Bots(), b => b.Id == gone);
        Assert.Equal(gone, p.Sim.SpawnBot(new BotSpec("Stand-in", SeatId: gone)).Id);
        p.Sim.VacateSeat(gone);
        p.Sim.TakeSeat(gone, "Person");
        Assert.False(p.Sim.IsBot(gone));
        p.To(p.S.NowMs + Hour);
        Assert.DoesNotContain(p.S.Events, e => e.Kind == EventKind.RivalThink && e.Ref == gone);
    }

    [Fact]
    public void Autopilot_off_and_idle_bots_give_no_orders_until_told()
    {
        var p = Ground();
        var still = p.Sim.SpawnBot(new BotSpec("Still", Strength: BotStrength.Settled)).Id;
        var idle = p.Sim.SpawnBot(new BotSpec("Idle", BotStyle.Idle, Strength: BotStrength.Settled)).Id;
        p.Sim.SetBot(still, null, null, false, null);
        p.To(12, 0);
        Assert.Empty(p.S.Players[still].Bot!.Recent);
        Assert.Empty(p.S.Players[idle].Bot!.Recent);
        Assert.Contains("order", p.Sim.DirectBot(still, "look", null, null)); // one turn by hand
        Assert.NotEmpty(p.S.Players[still].Bot!.Recent);
        var count = p.S.Players[still].Bot!.Recent.Count;
        p.To(18, 0);
        Assert.Equal(count, p.S.Players[still].Bot!.Recent.Count);
        p.Sim.SetBot(idle, BotStyle.Builder, 5, null, null);
        p.To(18, 10);
        Assert.NotEmpty(p.S.Players[idle].Bot!.Recent);
        Assert.Single(p.S.Events, e => e.Kind == EventKind.RivalThink && e.Ref == idle);
    }

    [Fact]
    public void Quick_orders_obey_the_rules_and_say_why_not()
    {
        var p = Ground();
        var a = p.Sim.SpawnBot(new BotSpec("Aye", Strength: BotStrength.Settled)).Id;
        var b = p.Sim.SpawnBot(new BotSpec("Bee", Strength: BotStrength.Newcomer)).Id;
        var home = p.S.Players[Me].HomeId;
        Assert.Equal("nothing_out", Refusal(() => p.Sim.DirectAllBots("recall", null, null)));
        Assert.Equal("last_colony", Refusal(() => p.Sim.DirectBot(a, "conquest", home, null)));
        Assert.Equal("not_friendly", Refusal(() => p.Sim.DirectBot(a, "defend", home, null)));
        Assert.Equal("no_alliance", Refusal(() => p.Sim.DirectBot(a, "say", null, "hello")));
        Assert.Equal("bad_action", Refusal(() => p.Sim.DirectBot(a, "cheat", home, null)));
        p.Sim.DirectBot(a, "raid", home, null);
        Assert.Equal(p.S.Players[a].HomeId, p.S.Fleets.Values.Single().OriginId);
        Assert.Equal(0, p.Ships(p.S.Players[a].HomeId, Ship.Raider));
        Assert.Equal("no_ships", Refusal(() => p.Sim.DirectBot(a, "raid", home, null)));
        p.Sim.Grant(Me, p.S.Players[b].HomeId, new Dictionary<string, int> { ["raider"] = 3 }, 0, 0);
        Assert.StartsWith("1 of 2 bots did it. Refused:", p.Sim.DirectAllBots("raid", home, null));
        Assert.Equal("All 2 bots did it.", p.Sim.DirectAllBots("recall", null, null));
        Assert.All(p.S.Fleets.Values, f => Assert.Equal(FleetState.Returning, f.State));
    }

    [Fact]
    public void A_bot_joins_answers_a_call_and_says_so()
    {
        var p = Ground();
        var friend = p.Sim.SpawnBot(new BotSpec("Friend", BotStyle.Builder, 5, BotStrength.Veteran)).Id;
        var foe = p.Sim.SpawnBot(new BotSpec("Foe", Strength: BotStrength.Veteran)).Id;
        p.Sim.SetBot(foe, null, null, false, null);
        Found(p);
        // An ordinary invitation, answered at its next look like a person would.
        p.Must(Me, "alliance.invite", new { playerId = friend });
        p.To(p.S.NowMs + 10 * Minute);
        Assert.Equal(p.S.Players[Me].AllianceId, p.S.Players[friend].AllianceId);
        Assert.Contains(p.S.Alliances.Values.Single().Channel, l => l.ById == friend);

        // A second colony of mine, taken from a neutral place beside home by hand, comes under occupation.
        var home = p.S.Players[Me].HomeId;
        var second = p.S.Sites.Values.Where(s => s is { Kind: SiteKind.Outpost, OwnerId: null }).OrderBy(s => Orbits.Distances(p.S, home, p.S.NowMs)[s.Id]).First().Id;
        p.Launch(Me, home, second, "conquest", new { anchor = 1 });
        while (p.S.Sites[second].OwnerId != Me) p.To(p.S.NowMs + 10 * Minute);
        while (p.S.Sites[second].Colony!.GraceUntilMs > p.S.NowMs) p.To(p.S.NowMs + 10 * Minute);
        p.Sim.DirectBot(foe, "conquest", second, null);
        while (p.S.Sites[second].Occupation is null) p.To(p.S.NowMs + Minute);
        p.Must(Me, "sos.raise", new { siteId = second });
        p.To(p.S.NowMs + 6 * Minute);
        Assert.Contains(p.S.Fleets.Values, f => f.OwnerId == friend && f.TargetId == second && f.Mission == Mission.Reinforce);
        Assert.Contains(p.S.Alliances.Values.Single().Channel, l => l.ById == friend && l.Text.StartsWith("On my way"));
    }

    [Fact]
    public void Gifts_are_capped_counted_and_refused_for_strangers()
    {
        var p = Ground();
        var bot = p.Sim.SpawnBot(new BotSpec()).HomeId;
        var had = p.Ships(bot, Ship.Raider);
        p.Sim.Grant(Me, bot, new Dictionary<string, int> { ["raider"] = 7 }, 999_999, 0);
        p.Check(); // ships created still equal ships that exist
        Assert.Equal(had + 7, p.Ships(bot, Ship.Raider));
        Assert.Equal(Fx.Of(p.Sim.Cap(p.S.Sites[bot])), p.S.Sites[bot].Colony!.AlloyFx);
        foreach (var bad in new[] { new Dictionary<string, int> { ["raider"] = -1 }, new() { ["raider"] = 501 }, new() { ["dreadnought"] = 1 } })
            Assert.Equal("bad_grant", Refusal(() => p.Sim.Grant(Me, bot, bad, 0, 0)));
        Assert.Equal("bad_grant", Refusal(() => p.Sim.Grant(Me, bot, null, -5, 0)));
        Assert.Equal("bad_grant", Refusal(() => p.Sim.Grant(Me, bot, null, 0, 0)));
        Assert.Equal("not_yours", Refusal(() => p.Sim.Grant(Me, p.S.Sites.Values.First(s => s is { Kind: SiteKind.Settlement, OwnerId: null }).Id, null, 5, 5)));
    }

    [Fact]
    public void Restoring_copes_with_names_that_changed_seats()
    {
        var p = new Play(Fixtures.Create("cinder-crossing").State);
        p.Sim.TakeSeat(Fixtures.SeatC, "Tester");
        p.Sim.SpawnBot(new BotSpec("Corvane", SeatId: Fixtures.SeatA)); // the name seat C began with
        p.Sim.SpawnBot(new BotSpec("Ansa"));
        var fresh = new Play(Fixtures.Create("cinder-crossing").State);
        fresh.Sim.BringBack(p.S);
        fresh.Check();
        Assert.Equal(p.S.Players.Values.Select(x => (x.Id, x.Name, x.Vacant)), fresh.S.Players.Values.Select(x => (x.Id, x.Name, x.Vacant)));
    }

    [Fact]
    public void Restoring_brings_people_and_bots_back()
    {
        var p = Ground();
        var seat = p.Sim.SpawnBot(new BotSpec("Left")).Id;
        var kept = p.Sim.SpawnBot(new BotSpec("Kept", BotStyle.Raider, 45, BotStrength.Veteran, false)).Id;
        p.Sim.SetBot(kept, null, null, false, null);
        p.Sim.VacateSeat(seat);
        p.Sim.TakeSeat(seat, "Guest"); // a person in a seat the opening position never had
        var fresh = new Play(Fixtures.Create("proving-ground").State);
        fresh.Sim.BringBack(p.S);
        fresh.Check();
        Assert.Equal("Guest", fresh.S.Players[seat].Name);
        Assert.False(fresh.Sim.IsBot(seat));
        var b = fresh.Sim.Bots().Single();
        Assert.Equal((kept, "Kept", BotStyle.Raider, 45, false, false), (b.Id, b.Name, b.Style, b.EveryMinutes, b.Social, b.Autopilot));
        Assert.Equal("Tester", fresh.S.Players[Me].Name);
    }
}

/// <summary>The slow ones, in classes of their own so that they run side by side.</summary>
public class BotRunTests
{
    private const long Minute = 60_000, Hour = 60 * Minute;
    private const string Me = Fixtures.SeatA;

    [Theory]
    [InlineData("proving-ground")]
    [InlineData("first-wake")]
    [InlineData("long-frontier")]
    [InlineData("cinder-crossing")]
    public void Bots_play_two_days_by_the_rules_and_survive_a_restart(string fixture)
    {
        var p = new Play(Fixtures.Create(fixture).State);
        p.Sim.TakeSeat(Me, "Tester");
        for (var i = 0; i < 4; i++) p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)(i % 3), Strength: BotStrength.Settled));
        p.To(p.S.NowMs + 24 * Hour).Restart().To(p.S.NowMs + 24 * Hour);
        Assert.DoesNotContain(p.S.Players.Values.Where(x => x.Bot is not null), x => x.Bot!.Recent.Count == 0);
        Assert.Contains(p.Sim.Bots(), b => b.Colonies > 1);
    }
}

public class BotCrowdTests
{
    private const long Minute = 60_000, Hour = 60 * Minute;
    private const string Me = Fixtures.SeatA;

    [Fact]
    public void No_bot_turn_ends_in_a_fault()
    {
        var p = BotTests.Ground();
        for (var i = 0; i < 6; i++) p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)(i % 3), Strength: BotStrength.Veteran));
        var faults = new List<string>();
        p.Sim.AllyBot(BotTests.Found(p), p.Sim.Bots()[0].Id);
        p.Sim.AllyBot(Me, p.Sim.Bots()[1].Id);
        while (p.S.NowMs < 72 * Hour) { p.Sim.AdvanceTo(p.S.NowMs + 10 * Minute); faults.AddRange(p.Sim.TakeOutbox().Ledger.Where(l => l.Kind is "rival-error" or "event-failed").Select(l => l.Text)); }
        Assert.Empty(faults);
    }

    [Fact]
    public void Bots_never_raid_or_scout_their_allies()
    {
        var p = BotTests.Ground();
        BotTests.Found(p);
        var ids = Enumerable.Range(0, 3).Select(_ => p.Sim.SpawnBot(new BotSpec(Style: BotStyle.Raider, EveryMinutes: 5, Strength: BotStrength.Veteran)).Id).ToList();
        foreach (var id in ids) p.Sim.AllyBot(Me, id);
        while (p.S.NowMs < 36 * Hour)
        {
            p.To(p.Sim.NextDueMs!.Value); // every launch is looked at in the moment it is made: a neutral target may be an ally's by the time the fleet is there
            Assert.DoesNotContain(p.S.Fleets.Values, f => f.State == FleetState.Outbound && f.DepartMs == p.S.NowMs && f.Mission is Mission.Raid or Mission.Conquest or Mission.Scout && p.S.Sites[f.TargetId].OwnerId is { } o && o != f.OwnerId && p.S.Players[o].AllianceId == p.S.Players[f.OwnerId].AllianceId);
        }
    }
}

public class BotFullWorldTests
{
    [Fact]
    public void Twenty_captains_at_five_minute_looks_run_without_a_fault()
    {
        var p = BotTests.Ground();
        for (var i = 0; i < 19; i++) p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)(i % 3), EveryMinutes: 5, Strength: BotStrength.Veteran));
        p.Sim.AdvanceTo(12 * 3_600_000L);
        Assert.DoesNotContain(p.Sim.Out.Ledger, l => l.Kind is "rival-error" or "event-failed");
        p.Check();
        p.Restart().To(p.S.NowMs + 600_000);
    }
}
