using Farwake.Sim;
using static Farwake.Sim.Fixtures;
namespace Farwake.Sim.Tests;

/// <summary>Server-run captains: what they may know, what they may not do, and whether the guided sandbox can be won the way it is taught.</summary>
public class RivalTests
{
    private const long Minute = 60_000, Hour = 60 * Minute;
    private static SortedDictionary<string, int> Ships(int raider = 0, int interceptor = 0, int anchor = 0, int scout = 0)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, n) in new[] { ("raider", raider), ("interceptor", interceptor), ("anchor", anchor), ("scout", scout) }) if (n > 0) d[k] = n;
        return d;
    }

    // ---- The guided sandbox ----

    /// <summary>What the coach suggests: twice the photographed guard, four interceptors of it, one anchor. Mirrors enough() in client/src/guide/state.ts.</summary>
    private static object Suggested(int guard) => new { raider = (int)Math.Ceiling(((guard + 12) * 2 - 24) / 12.0), interceptor = 4, anchor = 1 };

    /// <summary>Follows the coach: scout, read, conquer. The delay is how long the newcomer spends reading, in world minutes, which are real seconds.</summary>
    private static Play Claim(int readingMinutes)
    {
        var p = new Play(FirstWake());
        p.Sim.TakeSeat(SeatA, "Newcomer");
        var start = p.S.NowMs;
        p.Must(SeatA, "build.enqueue", new { siteId = "M05", structure = "mine" });
        p.Launch(SeatA, "M05", "M07", "scout", new { scout = 1 });
        p.To(start + 20 * Minute);
        p.To(p.S.NowMs + readingMinutes * Minute);
        var f = p.Launch(SeatA, "M05", "M07", "conquest", Suggested(p.S.Players[SeatA].Intel["M07"].Guard));
        p.To(p.S.Fleets[f].ArriveMs);
        Assert.Equal(SeatA, p.S.Sites["M07"].Occupation?.OccupierId);
        return p;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(120)]
    [InlineData(300)]
    [InlineData(480)]
    public void The_tutorial_path_takes_a_defended_colony_and_launches_from_it_in_time(int readingMinutes)
    {
        var p = Claim(readingMinutes);
        var guarded = p.LastBattle().Battle.HoldingPower;
        Assert.True(guarded >= 6000, "The target must be defended.");
        // The coach says: send interceptors now. Give the reader a minute and a half.
        p.To(p.S.NowMs + 45 * Minute);
        p.Launch(SeatA, "M05", "M07", "reinforce", new { interceptor = 10 }, side: "occupier");
        p.To(p.S.NowMs + 6 * Hour);
        Assert.Equal(SeatA, p.S.Sites["M07"].OwnerId);
        Assert.Contains(p.Reports, r => r is { Kind: "battle", SiteId: "M07" } && ((BattleReport)r.Body).Kind == "Relief");
        p.Must(SeatA, "ship.enqueue", new { siteId = "M07", ship = "scout", count = 1 });
        p.To(p.S.NowMs + 30 * Minute);
        p.Launch(SeatA, "M07", "M08", "scout", new { scout = 1 });
        Assert.Contains(p.S.Sites.Values, x => x.OwnerId == SeatC);
        Assert.DoesNotContain(p.Sim.Out.Ledger, l => l.Kind == "rival-error");
    }

    [Fact]
    public void Ignoring_the_relief_costs_the_claim_but_not_the_game()
    {
        var p = Claim(120);
        p.To(p.S.NowMs + 4 * Hour + 30 * Minute);
        Assert.Equal(SeatC, p.S.Sites["M07"].OwnerId);
        Assert.Null(p.S.Sites["M07"].Occupation);

        // Everything needed for a second try is still at home.
        p.Launch(SeatA, "M05", "M07", "scout", new { scout = 1 });
        p.To(p.S.NowMs + 20 * Minute);
        Assert.True(p.Ships("M05", "anchor") >= 1);
        var guard = p.S.Players[SeatA].Intel["M07"].Guard;
        var (r, i) = (p.Ships("M05", "raider"), p.Ships("M05", "interceptor") - 6);
        Assert.True(r * 12 + i * 6 > guard * 3 / 2, $"{r} raiders and {i} interceptors against {guard}");
        p.Launch(SeatA, "M05", "M07", "conquest", new { raider = r, interceptor = i, anchor = 1 });
        p.To(p.S.NowMs + 7 * Hour);
        Assert.Equal(SeatA, p.S.Sites["M07"].OwnerId);
    }

    [Fact]
    public void The_forecast_lesson_is_true()
    {
        var s = FirstWake();
        Assert.Equal((5, 1), (Orbits.Route(s, "M05", "O05", s.NowMs).Count - 1, Orbits.Route(s, "M05", "O05", 7 * Hour).Count - 1));
        // And no turn ever parts the home from the target.
        for (var t = s.NowMs; t < 200 * Hour; t += Hour) Assert.Equal(3, Orbits.Route(s, "M05", "M07", t).Count);
        Assert.Equal(3, s.Sites.Values.Count(x => x.Relay));
        Assert.Equal(3, LongFrontier().Sites.Values.Count(x => x.Relay));
    }

    [Theory]
    [InlineData("first-wake")]
    [InlineData("long-frontier")]
    public void Sandboxes_start_unguided_seats_at_step_zero_and_run_for_days(string name)
    {
        var (s, seat) = Fixtures.Create(name);
        var p = new Play(s);
        Assert.Equal(0, p.Sim.TakeSeat(seat, "Newcomer").GuideStep);
        Assert.False(s.RestWindows);
        p.To(s.NowMs + 48 * Hour);
        Assert.Contains(s.Sites.Values, x => x.OwnerId == seat);
        p.Restart().To(s.NowMs + Hour);
    }

    // ---- What a rival may know and do ----

    /// <summary>Two worlds that look the same from the rival's chair must get the same orders, whatever is hidden in them.</summary>
    [Fact]
    public void A_rival_cannot_act_on_what_it_cannot_see()
    {
        static List<string> Orders(bool changed)
        {
            var s = LongFrontier();
            var p = new Play(s);
            p.To(s.NowMs + 12 * Hour);
            var orders = new List<string>();
            var view = System.Text.Json.JsonSerializer.Serialize(p.Sim.ViewFor("rival-2"), SimJson.Options);
            if (changed)
                foreach (var x in s.Sites.Values.Where(x => x.Colony is not null && x.OwnerId != "rival-2" && x.Occupation?.OccupierId != "rival-2"))
                {
                    x.Colony!.Garrison["interceptor"] = x.Colony.Garrison.GetValueOrDefault("interceptor") + 40;
                    x.Colony.AlloyFx = 0;
                    x.Colony.Levels["spire"] = 9;
                }
            Assert.Equal(view, System.Text.Json.JsonSerializer.Serialize(p.Sim.ViewFor("rival-2"), SimJson.Options));
            p.Sim.TakeOutbox();
            s.Events.RemoveAll(e => e.Kind != EventKind.RivalThink || e.Ref != "rival-2");
            p.Sim.AdvanceTo(s.NowMs + 20 * Minute);
            return [.. p.Sim.Out.Ledger.Where(l => l.PlayerId == "rival-2").Select(l => l.Text)];
        }
        var plain = Orders(false);
        Assert.NotEmpty(plain);
        Assert.Equal(plain, Orders(true));
    }

    [Fact]
    public void Rivals_never_gang_up_on_a_person_and_never_take_from_the_smallest()
    {
        var s = LongFrontier();
        var p = new Play(s);
        p.Sim.TakeSeat(SeatA, "Newcomer");
        var most = 0;
        while (s.NowMs < 9 * 24 * Hour)
        {
            p.Sim.AdvanceTo(p.Sim.NextDueMs!.Value);
            p.Sim.TakeOutbox();
            foreach (var person in new[] { SeatA, SeatB })
            {
                var at = s.Fleets.Values.Where(f => s.Players[f.OwnerId].Rival && s.Sites[f.TargetId].OwnerId == person && f.State is FleetState.Outbound or FleetState.Occupying && f.Mission is Mission.Raid or Mission.Conquest).ToList();
                most = Math.Max(most, at.Count);
                Assert.True(at.Count <= 2 && at.Select(f => f.OwnerId).Distinct().Count() <= 1, string.Join(", ", at.Select(f => $"{f.OwnerId} {f.Mission}")));
            }
        }
        Assert.True(most > 0, "Nobody ever attacked the idle captain.");
        Assert.True(p.Sim.ColoniesOf(SeatA).Count() >= 2 && p.Sim.ColoniesOf(SeatB).Count() >= 2);
    }

    [Fact]
    public void Empty_seats_and_people_never_think_and_a_failing_think_does_not_stop_the_world()
    {
        var s = LongFrontier();
        s.Players["rival-1"].Vacant = true;
        var p = new Play(s);
        // Break one rival's own memory so that its think throws.
        s.Players["rival-3"].Intel = null!;
        p.Sim.AdvanceTo(s.NowMs + 3 * Hour);
        var ledger = p.Sim.Out.Ledger.ToList();
        Assert.DoesNotContain(ledger, l => l.PlayerId is "rival-1" or SeatA or SeatB && l.Kind is "build" or "yard" or "launch");
        Assert.Contains(ledger, l => l is { Kind: "rival-error", PlayerId: "rival-3" });
        Assert.Contains(ledger, l => l is { PlayerId: "rival-2", Kind: "build" or "yard" });
        Assert.Equal(3, s.Events.Count(e => e.Kind == EventKind.RivalThink));
    }

    [Fact]
    public void The_same_world_thinks_the_same_thoughts()
    {
        static string Run(bool restart)
        {
            var p = new Play(Generation.Create(new WorldOptions("T", 5, 5, 4)));
            p.To(30 * Hour);
            if (restart) p.Restart();
            return p.To(60 * Hour).S.Serialize();
        }
        Assert.Equal(Run(false), Run(true));
    }
}
