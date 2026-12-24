using Farwake.Sim;

namespace Farwake.Sim.Tests;

public class TuningTests
{
    private const long Minute = 60_000, Hour = 60 * Minute;
    private const string Me = Fixtures.SeatA;
    private static string Refusal(Action act) => Assert.Throws<RuleException>(act).Code;

    [Fact]
    public void Ordinary_worlds_and_strangers_colonies_are_left_alone()
    {
        var sim = new Simulation(Generation.Create(new WorldOptions("T", 5, 5, 1)));
        sim.AddPlayer("p", "Person");
        Assert.Equal("not_a_sandbox", Refusal(() => sim.Tune(new Tuning())));
        Assert.Equal("not_a_sandbox", Refusal(() => sim.SetLevels("p", sim.S.Players["p"].HomeId, new Dictionary<string, int> { ["mine"] = 5 })));
        var p = new Play(Fixtures.Create("first-wake").State);
        p.Sim.TakeSeat(Me, "Tester");
        Assert.Equal("not_yours", Refusal(() => p.Sim.SetLevels(Me, p.S.Players[Fixtures.SeatC].HomeId, new Dictionary<string, int> { ["mine"] = 5 })));
    }

    [Fact]
    public void Settings_out_of_range_change_nothing()
    {
        var p = BotTests.Ground();
        var before = p.S.Serialize();
        Tuning[] bad =
        [
            new() { Production = 9 }, new() { Production = 10_001 }, new() { TravelSpeed = 0 }, new() { BuildSpeed = -5 }, new() { VictoryHours = 0 }, new() { CommandCapacity = 61 },
            new() { Ships = new() { ["dreadnought"] = new(Strike: 5) } }, new() { Ships = new() { ["raider"] = new(Strike: 0) } }, new() { Ships = new() { ["raider"] = new(Hold: 0) } },
            new() { Ships = new() { ["interceptor"] = new(Guard: 0) } }, new() { Ships = new() { ["scout"] = new(MinutesPerHop: 0) } }, new() { Ships = null! }, new() { Ships = new() { ["raider"] = null! } },
        ];
        foreach (var t in bad) Assert.Contains(Refusal(() => p.Sim.Tune(t)), new[] { "bad_setting", "bad_ship" });
        Assert.Equal(before, p.S.Serialize());
    }

    [Fact]
    public void Every_setting_does_what_it_says_and_goes_back_to_normal()
    {
        var p = BotTests.Ground();
        var home = p.S.Sites[p.S.Players[Me].HomeId];
        var normal = p.S.Balance;
        long build = p.Sim.BuildMsAt(home, "mine", 4), yard = p.Sim.ShipMsAt(home, "raider");
        int rate = p.Sim.AlloyRate(home), cap = p.Sim.Cap(home), moorings = p.Sim.Moorings(Me);
        p.Sim.Tune(new Tuning
        {
            Production = 300, Storage = 200, Costs = 50, BuildSpeed = 400, YardSpeed = 200, TravelSpeed = 200, OccupationTime = 50, VictoryHours = 2, CommandCapacity = 9, MooringsPerColony = 60,
            Ships = new() { ["raider"] = new(Strike: 40, Alloy: 200) },
        });
        p.Check();
        Assert.Equal((build / 4, yard / 2), (p.Sim.BuildMsAt(home, "mine", 4), p.Sim.ShipMsAt(home, "raider")));
        Assert.Equal((rate * 3, cap * 2, moorings + 50), (p.Sim.AlloyRate(home), p.Sim.Cap(home), p.Sim.Moorings(Me)));
        Assert.Equal((40, 100, 30, 5), (p.S.Balance.Ships["raider"].Strike, p.S.Balance.Ships["raider"].Alloy, p.S.Balance.Ships["raider"].Propellant, p.S.Balance.Ships["raider"].MinutesPerHop));
        Assert.Equal((120, 2), (p.S.Balance.OccupationMinutes.Player, p.S.Balance.VictoryHours));
        p.Restart(); // kept in the save
        Assert.Equal(40, p.S.Balance.Ships["raider"].Strike);
        // Percentages are of the first numbers, not of the last ones.
        p.Sim.Tune(new Tuning { Production = 200 });
        Assert.Equal(rate * 2, p.Sim.AlloyRate(p.S.Sites[home.Id]));
        p.Sim.Tune(new Tuning());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(normal, SimJson.Options), System.Text.Json.JsonSerializer.Serialize(p.S.Balance, SimJson.Options));
    }

    [Fact]
    public void Work_under_way_keeps_its_share_and_stock_its_amount()
    {
        var p = BotTests.Ground();
        var home = p.S.Players[Me].HomeId;
        p.Must(Me, "build.enqueue", new { siteId = home, structure = "mine" });
        p.Must(Me, "ship.enqueue", new { siteId = home, ship = "raider", count = 3 });
        var item = p.S.Sites[home].Colony!.Builds[0];
        var full = item.DueMs!.Value - p.S.NowMs;
        p.To(p.S.NowMs + full / 2);
        var stock = p.Sim.StockAt(p.S.Sites[home], p.S.NowMs);
        p.Sim.Tune(new Tuning { BuildSpeed = 1000, YardSpeed = 1000, Production = 1000 });
        Assert.Equal(stock, p.Sim.StockAt(p.S.Sites[home], p.S.NowMs));
        Assert.InRange(item.DueMs!.Value - p.S.NowMs, full / 20 - 1, full / 20 + 1);
        Assert.Single(p.S.Events, e => e.Kind == EventKind.StructureDone && e.Ref == home);
        Assert.Single(p.S.Events, e => e.Kind == EventKind.ShipDone && e.Ref == home);
        p.To(p.S.NowMs + full / 20 + 1);
        Assert.Equal(5, p.S.Sites[home].Colony!.Level("mine"));
        // Less storage: what no longer fits is gone, and nothing is ever above the cap.
        p.Sim.Tune(new Tuning { Storage = 10 });
        p.Check();
    }

    [Fact]
    public void A_shorter_count_ends_the_victory_that_is_running()
    {
        var p = BotTests.Ground();
        foreach (var r in p.S.Sites.Values.Where(s => s.Relay)) { r.OwnerId = Me; r.Kind = SiteKind.Player; r.Colony ??= Generation.NewColony(p.S.NowMs); }
        p.Sim.TouchVictory();
        p.To(p.S.NowMs + 5 * Hour);
        Assert.Null(p.S.Victory.Winner);
        p.Sim.Tune(new Tuning { VictoryHours = 48 });
        p.To(p.S.NowMs + 25 * Hour);
        Assert.Null(p.S.Victory.Winner);
        p.Sim.Tune(new Tuning { VictoryHours = 3 });
        p.To(p.S.NowMs + Minute);
        Assert.Equal("p:" + Me, p.S.Victory.Winner);
    }

    [Fact]
    public void Levels_are_set_checked_and_never_undone_by_the_queue()
    {
        var p = BotTests.Ground();
        var bot = p.Sim.SpawnBot(new BotSpec("Rook")).HomeId;
        p.Sim.SetLevels(Me, bot, new Dictionary<string, int> { ["shipyard"] = 9, ["mine"] = 1 });
        Assert.Equal((9, 1), (p.S.Sites[bot].Colony!.Level("shipyard"), p.S.Sites[bot].Colony!.Level("mine")));
        var home = p.S.Players[Me].HomeId;
        p.Must(Me, "build.enqueue", new { siteId = home, structure = "mine" });
        Assert.Equal("being_built", Refusal(() => p.Sim.SetLevels(Me, home, new Dictionary<string, int> { ["mine"] = 9 })));
        p.Sim.SetLevels(Me, home, new Dictionary<string, int> { ["depot"] = 1 }); // stock is cut to the smaller depot
        p.Check();
        foreach (var bad in new[] { new Dictionary<string, int> { ["mine"] = 0 }, new() { ["depot"] = 11 }, new() { ["casino"] = 2 }, new() }) Assert.Throws<RuleException>(() => p.Sim.SetLevels(Me, home, bad));
    }

    [Fact]
    public void A_bot_builds_at_its_own_speed_and_nobody_else_does()
    {
        var p = BotTests.Ground();
        var bot = p.Sim.SpawnBot(new BotSpec("Rook", Strength: BotStrength.Settled)).Id;
        var (theirs, mine) = (p.S.Sites[p.S.Players[bot].HomeId], p.S.Sites[p.S.Players[Me].HomeId]);
        p.Sim.SetBot(bot, null, null, false, null);
        long build = p.Sim.BuildMsAt(theirs, "depot", 4), own = p.Sim.BuildMsAt(mine, "depot", 4);
        p.Sim.DirectBot(bot, "build", theirs.Id, "depot");
        var left = theirs.Colony!.Builds[0].DueMs!.Value - p.S.NowMs;
        p.Sim.SetBot(bot, null, null, null, null, buildSpeed: 500);
        Assert.Equal((build / 5, own), (p.Sim.BuildMsAt(theirs, "depot", 4), p.Sim.BuildMsAt(mine, "depot", 4)));
        Assert.Equal(left / 5, theirs.Colony.Builds[0].DueMs!.Value - p.S.NowMs);
        p.Sim.DirectBot(bot, "ships", theirs.Id, "hauler", 3);
        Assert.Equal(3, theirs.Colony.Yard[0].Count);
        Assert.Equal("not_yours", Refusal(() => p.Sim.DirectBot(bot, "build", mine.Id, "depot")));
        Assert.Equal("bad_bot", Refusal(() => p.Sim.SetBot(bot, null, null, null, null, buildSpeed: 5)));
        Assert.Equal("bad_bot", Refusal(() => p.Sim.SetBot(bot, null, null, null, null, wishes: new Dictionary<string, Wish> { ["casino"] = Wish.High })));
        var quick = theirs.Colony.Builds[0].DueMs!.Value - p.S.NowMs;
        p.Sim.VacateSeat(bot); // whoever follows builds like everybody else
        Assert.InRange(theirs.Colony.Builds[0].DueMs!.Value - p.S.NowMs, quick * 5 - 10, quick * 5 + 10);
        Assert.Equal(build, p.Sim.BuildMsAt(theirs, "depot", 4));
        p.To(p.S.NowMs + Hour);
    }

    /// <summary>Whatever a host rules out, the bot goes on with the rest.</summary>
    [Theory]
    [InlineData("hauler", Wish.Normal)] // nothing ruled out: the measure for the others
    [InlineData("anchor", Wish.Off)]
    [InlineData("anchor", Wish.Low)]
    [InlineData("depot", Wish.Off)]
    [InlineData("interceptor", Wish.Off)]
    [InlineData("interceptor", Wish.Low)]
    [InlineData("raider", Wish.Off)]
    [InlineData("shipyard", Wish.Off)]
    public void A_bot_told_not_to_build_one_thing_builds_the_others(string what, Wish wish)
    {
        var p = BotTests.Ground();
        var id = p.Sim.SpawnBot(new BotSpec("Rook", EveryMinutes: 5, Strength: BotStrength.Settled)).Id;
        p.Sim.SetBot(id, null, null, null, null, 300, new Dictionary<string, Wish> { [what] = wish });
        var home = p.S.Sites[p.S.Players[id].HomeId].Colony!;
        var before = new Dictionary<string, int>(home.Levels);
        var orders = new Dictionary<string, string>();
        var (start, last) = (p.S.NowMs, 0L);
        while (p.S.NowMs < start + 48 * Hour)
        {
            p.Sim.AdvanceTo(p.Sim.NextDueMs!.Value); // at every event: a quick yard finishes an order between two looks
            foreach (var q in p.S.Sites.Values.Where(s => s.OwnerId == id).SelectMany(s => s.Colony!.Yard)) if (orders.TryAdd(q.Id, q.Ship)) last = (p.S.NowMs - start) / Hour;
        }
        Assert.True(orders.Count >= 5 && last >= 30, $"{orders.Count} orders for ships, the last after {last} hours: {string.Join(' ', orders.Values)}; levels {string.Join(' ', home.Levels)}; stock {p.Sim.StockAt(p.S.Sites[p.S.Players[id].HomeId], p.S.NowMs)}");
        Assert.True(home.Levels.Sum(x => x.Value) >= before.Sum(x => x.Value) + 6, "hardly built anything");
        if (wish == Wish.Off) Assert.DoesNotContain(what, orders.Values);
        if (wish == Wish.Off && Structure.All.Contains(what)) Assert.Equal(before[what], home.Level(what));
    }

    /// <summary>A bot at one colony with a chosen build-up, half-full stock and a chosen garrison, left alone for half a day.</summary>
    private static (Colony Home, List<string> Ships) HalfADay(string what, Wish wish, Dictionary<string, int> levels, Dictionary<string, int> garrison)
    {
        var p = BotTests.Ground();
        var id = p.Sim.SpawnBot(new BotSpec("Rook", EveryMinutes: 5, Strength: BotStrength.Settled)).Id;
        var site = p.S.Players[id].HomeId;
        p.Sim.SetLevels(Me, site, levels);
        p.Sim.SetBot(id, null, null, null, null, null, new Dictionary<string, Wish> { [what] = wish });
        var home = p.S.Sites[site].Colony!;
        home.Garrison = new(garrison, StringComparer.Ordinal);
        home.AlloyFx = home.PropellantFx = Fx.Of(p.Sim.Cap(p.S.Sites[site]) / 2);
        var orders = new Dictionary<string, string>();
        for (var end = p.S.NowMs + 12 * Hour; p.S.NowMs < end;)
        {
            p.Sim.AdvanceTo(p.Sim.NextDueMs!.Value);
            foreach (var q in home.Yard) orders.TryAdd(q.Id, q.Ship);
        }
        return (home, [.. orders.Values]);
    }

    [Fact]
    public void A_bot_that_may_not_build_anchors_does_not_save_up_for_one()
    {
        var levels = Structure.All.ToDictionary(k => k, _ => 6);
        var (_, ships) = HalfADay("anchor", Wish.Off, levels, new() { ["interceptor"] = 80 });
        Assert.True(ships.Count >= 4, $"{ships.Count} orders");
        Assert.DoesNotContain("anchor", ships);
    }

    [Fact]
    public void A_bot_that_may_not_raise_its_depot_builds_what_the_depot_can_pay_for()
    {
        // The shipyard comes first by its own judgement and costs more than a level 4 depot holds.
        var levels = new Dictionary<string, int> { ["mine"] = 10, ["refinery"] = 10, ["depot"] = 4, ["shipyard"] = 9, ["sensor"] = 5, ["spire"] = 10 };
        var (home, ships) = HalfADay("depot", Wish.Off, levels, new() { ["interceptor"] = 80 });
        Assert.True(home.Level("sensor") > 5, "the sensor was never raised");
        Assert.Equal((4, 9), (home.Level("depot"), home.Level("shipyard")));
        Assert.NotEmpty(ships);
    }

    [Theory]
    [InlineData(Wish.Off)]
    [InlineData(Wish.Low)]
    public void A_bot_without_interceptors_still_builds_the_anchor_it_grows_by(Wish wish)
    {
        var levels = Structure.All.ToDictionary(k => k, _ => 6);
        Assert.Contains("anchor", HalfADay("interceptor", wish, levels, []).Ships);
    }

    [Fact]
    public void Fuel_for_an_enormous_fleet_is_enormous()
    {
        var p = BotTests.Ground();
        p.Sim.Tune(new Tuning { Ships = new() { ["raider"] = new(FuelPerHop: 100) } });
        Assert.True(p.Sim.FuelFor(p.S.Sites[p.S.Players[Me].HomeId], [new("raider", 30_000)], 20) > 50_000_000);
    }

    /// <summary>Two bots alike but for what they were told to build, left alone for a day.</summary>
    [Fact]
    public void Bots_build_what_they_are_told_to_prefer()
    {
        var p = BotTests.Ground();
        string Make(string name, Dictionary<string, Wish> wishes)
        {
            var id = p.Sim.SpawnBot(new BotSpec(name, EveryMinutes: 5, Strength: BotStrength.Settled)).Id;
            p.Sim.SetBot(id, null, null, null, null, 300, wishes);
            return id;
        }
        var hauling = Make("Hauling", new() { ["hauler"] = Wish.High, ["raider"] = Wish.Off, ["spire"] = Wish.Off, ["sensor"] = Wish.High });
        var plain = Make("Plain", []);
        int Total(string id, string ship) => p.S.Sites.Values.Where(s => s.OwnerId == id).Sum(s => s.Colony!.Garrison.GetValueOrDefault(ship)) + p.S.Fleets.Values.Where(f => f.OwnerId == id).Sum(f => f.Ships.GetValueOrDefault(ship));
        var (spire, sensor) = (p.S.Sites[p.S.Players[hauling].HomeId].Colony!.Level("spire"), p.S.Sites[p.S.Players[hauling].HomeId].Colony!.Level("sensor"));
        p.To(p.S.NowMs + 24 * Hour);
        Assert.True(Total(hauling, "hauler") > Total(plain, "hauler") + 5, $"{Total(hauling, "hauler")} haulers against {Total(plain, "hauler")}");
        Assert.True(Total(hauling, "raider") <= 14);
        var home = p.S.Sites[p.S.Players[hauling].HomeId].Colony!;
        Assert.Equal(spire, home.Level("spire"));
        Assert.True(home.Level("sensor") > sensor);
    }

    [Theory]
    [InlineData(1000, 1000, 1000, 400)]
    [InlineData(25, 10, 10, 25)]
    public void Bots_and_rivals_cope_with_strange_worlds(int production, int build, int yard, int travel)
    {
        var p = new Play(Fixtures.Create("long-frontier").State);
        p.Sim.TakeSeat(Me, "Tester");
        for (var i = 0; i < 4; i++) p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)(i % 3), EveryMinutes: 10, Strength: BotStrength.Settled));
        p.Sim.Tune(new Tuning { Production = production, BuildSpeed = build, YardSpeed = yard, TravelSpeed = travel, Costs = 40, OccupationTime = 20, Ships = new() { ["raider"] = new(Strike: 1, Hold: 1), ["interceptor"] = new(Guard: 1, Strike: 1) } });
        var faults = new List<string>();
        for (var end = p.S.NowMs + 18 * Hour; p.S.NowMs < end;)
        {
            p.Sim.AdvanceTo(p.S.NowMs + 30 * Minute);
            faults.AddRange(p.Sim.Out.Ledger.Where(l => l.Kind is "rival-error" or "event-failed").Select(l => l.Text));
            p.Check();
        }
        Assert.Empty(faults);
    }

    [Fact]
    public void Restoring_keeps_the_numbers_and_the_bots_orders()
    {
        var p = BotTests.Ground();
        var bot = p.Sim.SpawnBot(new BotSpec("Rook")).Id;
        p.Sim.SetBot(bot, null, null, null, null, 250, new Dictionary<string, Wish> { ["raider"] = Wish.High });
        p.Sim.Tune(new Tuning { Production = 500 });
        var fresh = new Play(Fixtures.Create("proving-ground").State);
        fresh.Sim.BringBack(p.S);
        fresh.Check();
        Assert.Equal((250, Wish.High), (fresh.S.Players[bot].Bot!.BuildSpeed, fresh.S.Players[bot].Bot!.Wishes["raider"]));
        Assert.Equal(500, fresh.S.Tuning!.Production);
        Assert.True(fresh.S.RulesRevision > p.S.RulesRevision); // browsers fetch them again
    }

    [Fact]
    public void Worlds_saved_before_any_of_this_open_as_they_were()
    {
        var p = BotTests.Ground();
        p.Sim.SpawnBot(new BotSpec("Rook"));
        var world = System.Text.Json.Nodes.JsonNode.Parse(p.S.Serialize())!.AsObject();
        void Drop(System.Text.Json.Nodes.JsonNode? node, params string[] names)
        {
            if (node is System.Text.Json.Nodes.JsonObject o) { foreach (var n in names) o.Remove(n); foreach (var x in o) Drop(x.Value, names); }
            else if (node is System.Text.Json.Nodes.JsonArray a) foreach (var x in a) Drop(x, names);
        }
        Drop(world, "buildSpeed", "wishes", "buildSpeedPercent", "yardSpeedPercent", "baseBalance", "tuning", "rulesRevision");
        var text = world.ToJsonString();
        foreach (var gone in new[] { "buildSpeed", "yardSpeedPercent", "rulesRevision" }) Assert.DoesNotContain($"\"{gone}\"", text);
        var old = new Simulation(WorldState.Deserialize(text));
        Assert.Equal((100, 100, 0), (old.S.Balance.BuildSpeedPercent, old.S.Balance.YardSpeedPercent, old.S.RulesRevision));
        Assert.Equal(p.S.Serialize(), old.S.Serialize());
    }
}

public class TuningCrowdTests(Xunit.Abstractions.ITestOutputHelper log)
{
    /// <summary>The most work a host can ask of the machine: a full world of bots with everything turned up.</summary>
    [Fact]
    public void A_full_world_with_everything_turned_up_runs_without_a_fault()
    {
        var p = BotTests.Ground();
        for (var i = 0; i < 19; i++) p.Sim.SpawnBot(new BotSpec(Style: (BotStyle)(i % 3), EveryMinutes: 5, Strength: BotStrength.Veteran));
        p.Sim.Tune(new Tuning { Production = 10_000, Storage = 10_000, Costs = 1, BuildSpeed = 10_000, YardSpeed = 10_000, TravelSpeed = 1_000, OccupationTime = 1, CommandCapacity = 60, MooringsPerColony = 1_000 });
        foreach (var b in p.Sim.Bots()) p.Sim.SetBot(b.Id, null, null, null, null, 10_000);
        var time = System.Diagnostics.Stopwatch.StartNew();
        p.Sim.AdvanceTo(p.S.NowMs + 6 * 3_600_000L);
        log.WriteLine($"six hours of play took {time.Elapsed.TotalSeconds:0.0} s");
        Assert.DoesNotContain(p.Sim.Out.Ledger, l => l.Kind is "rival-error" or "event-failed");
        p.Check();
        p.Restart().To(p.S.NowMs + 600_000);
    }
}
