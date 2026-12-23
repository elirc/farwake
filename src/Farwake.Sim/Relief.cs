namespace Farwake.Sim;

/// <param name="MarginMs">Time to spare before the deadline. Zero still counts; negative is too late.</param>
public sealed record ReliefTrip(long DepartMs, long ArriveMs, int Hops, int Fuel, long MarginMs, bool InTime);

/// <summary>What one colony could do. Now is null when it can send nothing at all, and Blocked says why.</summary>
/// <param name="Ships">The fastest useful fleet: every warship there that flies at the best speed.</param>
/// <param name="FuelShort">How much propellant is missing to send all of them at once; zero when affordable.</param>
/// <param name="Later">The best departure at a coming turn of the rings that is shorter and still in time.</param>
/// <param name="WaitIsBetter">Leaving then arrives sooner than leaving now, or is the only way to be in time.</param>
public sealed record ReliefOption(string SiteId, IReadOnlyDictionary<string, int> Available, IReadOnlyDictionary<string, int> Ships, int Strike, int Guard, int MinutesPerHop,
    ReliefTrip? Now, bool Affordable, int FuelShort, ReliefTrip? Later, bool WaitIsBetter, string? Blocked);

/// <param name="Cause">incoming, occupied, contested or holding.</param>
/// <param name="Before">Arriving in the very same instant would be too late: an incoming relief lands ahead of the occupier's friends.</param>
public sealed record ReliefPlan(string SosId, string SiteId, Side Side, string Cause, long DeadlineMs, bool Before, long NowMs, string LaneKey, long NextTurnMs, IReadOnlyList<ReliefOption> Options);

/// <summary>Answers "which of my colonies can get there in time?" It uses the same routes, fuel and deadlines as real orders, and changes nothing.</summary>
public sealed partial class Simulation
{
    public ReliefPlan PlanRelief(string playerId, string? sosId)
    {
        var me = S.Players[playerId];
        var sos = RequireSos(me, sosId);
        var need = NeedOf(sos)!;
        var options = ColoniesOf(playerId).Where(c => c.Id != sos.SiteId).Select(c => OptionFrom(me, c, sos.SiteId, need))
            .OrderBy(o => o.Blocked is null ? 0 : 1).ThenByDescending(BestMargin).ThenBy(o => o.SiteId, StringComparer.Ordinal).ToList();
        return new ReliefPlan(sos.Id, sos.SiteId, sos.Side, need.Cause, need.DeadlineMs, need.Before, Now, Orbits.LaneKey(S, Now), Orbits.NextTurnMs(S, Now), options);
    }

    private static long BestMargin(ReliefOption o) => Math.Max(o.Now?.MarginMs ?? long.MinValue, o.Later?.MarginMs ?? long.MinValue);

    private ReliefOption OptionFrom(Player me, Site from, string to, Need need)
    {
        var garrison = from.Colony!.Garrison;
        var warships = garrison.Where(s => s.Key != Ship.Anchor && B.Ships[s.Key].Strike > 0).ToList();
        if (from.Occupation is not null) return CannotHelp(garrison, from, "It is occupied itself. Nothing can leave.");
        if (warships.Count == 0) return CannotHelp(garrison, from, garrison.Count == 0 ? "No ships are based here." : "No interceptors or raiders are based here.");
        if (S.Fleets.Values.Count(f => f.OwnerId == me.Id) >= B.MaxFleets) return CannotHelp(garrison, from, $"You already have {B.MaxFleets} fleets out.");

        var perHop = warships.Min(s => B.Ships[s.Key].MinutesPerHop);
        var ships = new SortedDictionary<string, int>(warships.Where(s => B.Ships[s.Key].MinutesPerHop == perHop).ToDictionary(), StringComparer.Ordinal);
        ReliefTrip Trip(Departure d)
        {
            var margin = need.DeadlineMs - d.ArriveMs;
            return new ReliefTrip(d.DepartMs, d.ArriveMs, d.Hops, FuelFor(from, ships, d.Hops), margin, need.Before ? margin > 0 : margin >= 0);
        }

        var forecast = Orbits.Forecast(S, from.Id, to, perHop, Now, Math.Max(0, need.DeadlineMs - Now));
        var now = Trip(forecast.Now!);
        var later = forecast.Windows.Skip(1).Where(w => w.Hops < now.Hops).Select(Trip).Where(t => t.InTime).MinBy(t => t.ArriveMs);
        var tank = Fx.Floor(StockAt(from, Now).Propellant);
        var one = ships.Keys.Min(k => FuelFor(from, [new(k, 1)], now.Hops));
        if (one > tank && later is null) return CannotHelp(garrison, from, $"Not enough propellant: one ship needs {one} and the tanks hold {tank}.");
        return new ReliefOption(from.Id, garrison, ships, StrikeOf(ships), GuardOf(ships), perHop, now, now.Fuel <= tank, Math.Max(0, now.Fuel - tank), later,
            later is not null && (!now.InTime || later.ArriveMs < now.ArriveMs), null);
    }

    private static ReliefOption CannotHelp(IReadOnlyDictionary<string, int> garrison, Site from, string why) =>
        new(from.Id, garrison, new Dictionary<string, int>(), 0, 0, 0, null, false, 0, null, false, why);

    /// <summary>
    /// Ties a departing reinforcement to the open call it answers, matched by place and side so that help sent straight from the chart counts too.
    /// The promise it fulfils is dropped: from here on the fleet is the fact.
    /// </summary>
    private string? AnswerSos(Player me, Site target, Quote q)
    {
        if (q.Mission != Mission.Reinforce || me.AllianceId is not { } id) return null;
        if (S.Alliances[id].Sos.FirstOrDefault(s => s.SiteId == target.Id && s.Side == q.Side && NeedOf(s) is not null) is not { } sos) return null;
        sos.Pledges.RemoveAll(p => p.PlayerId == me.Id);
        if (sos.ById != me.Id) Tell(sos.ById, "answered", $"{me.Name} launched help for {target.Name}. It arrives in {Span(q.ArriveMs - Now)}.", target.Id);
        return sos.Id;
    }
}
