using System.Text.Json;
using Farwake.Sim;

namespace Farwake.Sim.Tests;

/// <summary>Plays a world through its public surface and checks the invariants of CONTRACTS.md section 17 after every step.</summary>
public sealed class Play(WorldState state)
{
    public Simulation Sim { get; private set; } = new(state);
    public WorldState S => Sim.S;
    public List<Report> Reports { get; } = [];
    public List<Notice> Notices { get; } = [];

    public static long At(int hour, int minute) => (hour * 60L + minute) * 60_000;

    public Play To(long t)
    {
        while (Sim.NextDueMs is { } due && due <= t) { Sim.AdvanceTo(due); Check(); }
        Sim.AdvanceTo(t);
        Check();
        return this;
    }
    public Play To(int hour, int minute) => To(At(hour, minute));

    public CommandResult Do(string player, string type, object payload)
    {
        var r = Sim.Execute(player, type, JsonSerializer.SerializeToElement(payload, SimJson.Options));
        Check();
        return r;
    }

    public CommandResult Must(string player, string type, object payload)
    {
        var r = Do(player, type, payload);
        Assert.True(r.Ok, $"{type}: {r.Code} {r.Message}");
        return r;
    }

    public string Launch(string player, string from, string to, string mission, object ships, string side = "owner", object? cargo = null)
    {
        var r = Must(player, "fleet.launch", new { originId = from, targetId = to, mission, side, ships, cargo, laneKey = Orbits.LaneKey(S, S.NowMs) });
        return JsonSerializer.SerializeToElement(r.Data, SimJson.Options).GetProperty("fleetId").GetString()!;
    }

    public CommandResult TryLaunch(string player, string from, string to, string mission, object ships, string side = "owner", object? cargo = null) =>
        Do(player, "fleet.launch", new { originId = from, targetId = to, mission, side, ships, cargo, laneKey = Orbits.LaneKey(S, S.NowMs) });

    /// <summary>Saves and reloads, as a restart does.</summary>
    public Play Restart() { Drain(); Sim = new Simulation(WorldState.Deserialize(S.Serialize())); return this; }

    public int Ships(string site, string ship) => S.Sites[site].Colony!.Garrison.GetValueOrDefault(ship);
    public BattleReport LastBattle() { Drain(); return (BattleReport)Reports.Last(r => r.Kind == "battle").Body; }

    private void Drain() { var o = Sim.TakeOutbox(); Reports.AddRange(o.Reports); Notices.AddRange(o.Notices); }

    public void Check()
    {
        Drain();
        Assert.All(S.Events, e => Assert.True(e.DueMs >= S.NowMs, $"{e.Kind} overdue"));
        foreach (var ship in Ship.All)
        {
            var alive = S.Sites.Values.Sum(s => (long)(s.Colony?.Garrison.GetValueOrDefault(ship) ?? 0)) + S.Fleets.Values.Sum(f => (long)f.Ships.GetValueOrDefault(ship));
            Assert.Equal(S.ShipsCreated.GetValueOrDefault(ship), alive + S.ShipsLost.GetValueOrDefault(ship));
        }
        foreach (var s in S.Sites.Values)
        {
            if (s.Colony is { } c)
            {
                Assert.InRange(c.AlloyFx, 0, Fx.Of(Sim.Cap(s)));
                Assert.InRange(c.PropellantFx, 0, Fx.Of(Sim.Cap(s)));
            }
            else Assert.Null(s.OwnerId);
            if (s.Occupation is { } o)
                Assert.Contains(S.Fleets.Values, f => f.State == FleetState.Occupying && f.TargetId == s.Id && f.OwnerId == o.OccupierId && f.Ships.ContainsKey(Ship.Anchor));
        }
        Assert.All(S.Fleets.Values, f =>
        {
            Assert.NotEmpty(f.Ships);
            if (f.State is FleetState.Occupying or FleetState.Relief) Assert.NotNull(S.Sites[f.TargetId].Occupation);
            if (f.State == FleetState.Support) Assert.True(Sim.Friendly(S.Sites[f.TargetId].OwnerId, f.OwnerId));
            if (f.State is FleetState.Outbound or FleetState.Returning or FleetState.Adrift) Assert.Contains(S.Events, e => e.Kind == EventKind.Arrival && e.Ref == f.Id && e.DueMs == f.ArriveMs);
        });
        Assert.All(S.Players.Keys, p => Assert.Contains(S.Sites.Values, s => s.OwnerId == p));
    }
}
