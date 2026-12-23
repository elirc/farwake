using Farwake.Sim;
using static Farwake.Sim.Fixtures;
namespace Farwake.Sim.Tests;

/// <summary>CONTRACTS.md section 16, line by line. The two runs differ only by B's launch.</summary>
public class WorkedMatchTests
{
    private static Play Opening()
    {
        var p = new Play(CinderCrossing());
        var id = p.Launch(SeatA, "O06", "M05", "conquest", new { raider = 10, interceptor = 6, anchor = 1 });
        Assert.Equal(["O06", "O05", "M05"], p.S.Fleets[id].Path);
        Assert.Equal(Play.At(5, 20), p.S.Fleets[id].ArriveMs);
        p.To(5, 20);
        var b = p.LastBattle();
        Assert.Equal((16000, 6300), (b.Battle.ArrivingPower, b.Battle.HoldingPower));
        Assert.Equal(Play.At(9, 20), p.Sim.ProjectOccupationEnd(p.S.Sites["M05"]));
        Assert.Equal(SeatC, p.S.Sites["M05"].OwnerId);
        p.To(5, 25);
        Assert.Equal(Play.At(6, 5), p.S.Fleets[p.Launch(SeatC, "M09", "M05", "reinforce", new { raider = 14 })].ArriveMs);
        return p;
    }

    [Fact]
    public void Run_1_relief_alone_breaks_the_occupation()
    {
        var p = Opening().To(6, 5);
        Assert.Null(p.S.Sites["M05"].Occupation);
        Assert.Equal((SeatC, 7), (p.S.Sites["M05"].OwnerId, p.Ships("M05", "raider")));
        p.To(12, 0);
        Assert.Equal(SeatC, p.S.Sites["M05"].OwnerId);
    }

    [Fact]
    public void Run_2_ally_support_five_minutes_earlier_reverses_it_even_across_a_restart()
    {
        Assert.Equal(6, Orbits.Route(CinderCrossing(), "I01", "M05", Play.At(4, 50)).Count);
        var p = Opening().To(5, 50);
        var b = p.Launch(SeatB, "I01", "M05", "reinforce", new { interceptor = 12 }, side: "occupier");
        Assert.Equal((2, Play.At(6, 0)), (p.S.Fleets[b].Path.Count, p.S.Fleets[b].ArriveMs));
        p.To(6, 5);
        var fight = p.LastBattle();
        Assert.False(fight.Battle.ArrivingWins);
        Assert.Equal((16800, 26400), (fight.Battle.ArrivingPower, fight.Battle.HoldingPower));
        Assert.Contains("Without Brel", fight.Turning);
        p.To(7, 30).Restart().To(9, 20);
        Assert.Equal(SeatA, p.S.Sites["M05"].OwnerId);
        Assert.Equal((5, 3, 0), (p.Ships("M05", "raider"), p.Ships("M05", "interceptor"), p.Ships("M05", "anchor")));
        Assert.Equal(7, p.S.Fleets[b].Ships["interceptor"]);
        Assert.Single(p.Reports, r => r.Kind == "transfer");

        Assert.Equal("not_yours", p.Do(SeatC, "build.enqueue", new { siteId = "M05", structure = "mine" }).Code);
        p.Must(SeatA, "ship.enqueue", new { siteId = "M05", ship = "scout", count = 1 });
        p.To(10, 0);
        p.Launch(SeatA, "M05", "M04", "scout", new { scout = 1 });
        p.Launch(SeatC, "M09", "M10", "scout", new { scout = 1 });
        p.To(40, 0);
        Assert.Single(p.Reports, r => r.Kind == "transfer");
    }
}
