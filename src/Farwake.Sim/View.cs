namespace Farwake.Sim;

// What one player is allowed to see. Everything sent to a browser goes through here (CONTRACTS.md section 13).

public sealed record MeView(string Id, string Name, int Colour, string HomeId, string? AllianceId, long ProtectedUntilMs, int? RestStartHour, int? PendingRestStartHour,
    long? PendingRestFromMs, long AllianceBarredUntilMs, long SeenMs, int GuideStep, int CommandUsed, int CommandCapacity, int FuelPercent, int MooringsUsed, int Moorings);
public sealed record PlayerView(string Id, string Name, int Colour, string? AllianceId, string? AllianceTag, bool Rival, bool Vacant, bool Protected, int Colonies, int? RestStartHour, bool Bot);
public sealed record OrbitView(int[] Offsets, long[] PeriodsMs, string LaneKey, long NextTurnMs);
public sealed record OccupationView(string OccupierId, long StartedMs, long RequiredMs, long ElapsedMs, long? RunningSinceMs, long? ContestedUntilMs, long? EndsMs,
    bool Resting, IReadOnlyList<FleetView>? Forces, int? Guard);
public sealed record IntelView(long AtMs, string ById, string? OwnerId, IReadOnlyDictionary<string, int> Ships, IReadOnlyDictionary<string, int> Levels, int Alloy, int Propellant, int Guard);
public sealed record UpgradeView(string Structure, int Level, int NextLevel, int Alloy, int Propellant, long Ms, string Before, string After, string? Blocked);
public sealed record YardView(string Ship, int Alloy, int Propellant, long Ms, int Room, string? Blocked);
public sealed record ColonyView(double Alloy, double Propellant, int AlloyRate, int PropellantRate, int Cap, int Reserve, IReadOnlyDictionary<string, int> Levels,
    IReadOnlyDictionary<string, int> Garrison, IReadOnlyList<BuildItem> Builds, IReadOnlyList<ShipItem> Yard, int BuildSpeed, int Guard, int GuardPercent, int SensorMinutes,
    long? UnrestUntilMs, long? GraceUntilMs, IReadOnlyList<UpgradeView>? Upgrades, IReadOnlyList<YardView>? Ships);
public sealed record SiteView(string Id, string Name, int Ring, int Index, string Trait, bool Relay, SiteKind Kind, string? OwnerId, string Access, bool LastColony,
    OccupationView? Occupation, ColonyView? Colony, IntelView? Intel);
public sealed record FleetView(string Id, string OwnerId, string OriginId, string TargetId, Mission Mission, Side Side, FleetState State, IReadOnlyDictionary<string, int> Ships,
    int Alloy, int Propellant, IReadOnlyList<string> Path, long DepartMs, long ArriveMs, int FromPermille, string? SosId);
public sealed record ThreatView(string FleetId, string TargetId, string? OriginId, long ArriveMs, string? Size, string? Mission);
public sealed record AllianceInviteView(string AllianceId, string Name, string Tag, string ById, long AtMs);
public sealed record WorldView(string Name, bool Sandbox, bool RestWindows, long UtcMidnightOffsetMs, long Version, long NowMs, MeView Me, OrbitView Orbit, IReadOnlyList<PlayerView> Players,
    IReadOnlyList<SiteView> Sites, IReadOnlyList<FleetView> Fleets, IReadOnlyList<ThreatView> Threats, Alliance? Alliance, IReadOnlyList<AllianceInviteView> AllianceInvites, VictoryState Victory, int RulesRevision, Tuning? Tuning);

public sealed partial class Simulation
{
    public WorldView ViewFor(string playerId)
    {
        var me = S.Players[playerId];
        return new WorldView(S.Name, S.Sandbox, S.RestWindows, S.UtcMidnightOffsetMs, S.Version, Now,
            new MeView(me.Id, me.Name, me.Colour, me.HomeId, me.AllianceId, me.ProtectedUntilMs, me.RestStartHour, me.PendingRestStartHour, me.PendingRestFromMs,
                me.AllianceBarredUntilMs, me.SeenMs, me.GuideStep, CommandUsed(me.Id), CommandCapacity(me.Id),
                100 + B.FuelPercentPerExtraColony * Math.Max(0, ColoniesOf(me.Id).Count() - B.FreeColonies), MooringsUsed(me.Id), Moorings(me.Id)),
            new OrbitView(S.RingOffsets, [Orbits.PeriodMs(S, 0), Orbits.PeriodMs(S, 1), Orbits.PeriodMs(S, 2)], Orbits.LaneKey(S, Now), Orbits.NextTurnMs(S, Now)),
            [.. S.Players.Values.Select(p => new PlayerView(p.Id, p.Name, p.Colour, p.AllianceId, p.AllianceId is null ? null : S.Alliances[p.AllianceId].Tag, p.Rival, p.Vacant,
                p.ProtectedUntilMs > Now, ColoniesOf(p.Id).Count(), RestHourOf(p), p.Bot is not null))],
            [.. S.Sites.Values.Select(s => SiteFor(me, s))],
            [.. S.Fleets.Values.Where(f => Friendly(f.OwnerId, me.Id)).Select(ViewOf)],
            Threats(me),
            me.AllianceId is null ? null : AllianceFor(S.Alliances[me.AllianceId]),
            [.. S.Alliances.Values.SelectMany(a => a.Invites.Where(i => i.PlayerId == me.Id).Select(i => new AllianceInviteView(a.Id, a.Name, a.Tag, i.ById, i.AtMs)))],
            S.Victory, S.RulesRevision, S.Tuning);
    }

    private static FleetView ViewOf(Fleet f) => new(f.Id, f.OwnerId, f.OriginId, f.TargetId, f.Mission, f.Side, f.State, f.Ships, f.Alloy, f.Propellant, f.Path, f.DepartMs, f.ArriveMs, f.FromPermille, f.SosId);

    private SiteView SiteFor(Player me, Site s)
    {
        var access = s.OwnerId == me.Id ? "own" : Allied(s.OwnerId, me.Id) ? "ally" : "none";
        OccupationView? occ = null;
        if (s.Occupation is { } o)
        {
            var insider = access != "none" || Friendly(o.OccupierId, me.Id);
            var forces = OccupyingForces(s).ToList();
            var ends = o.ContestedUntilMs is null ? ProjectOccupationEnd(s) : null;
            occ = new OccupationView(o.OccupierId, o.StartedMs, o.RequiredMs, ElapsedAt(o, Now), o.RunningSinceMs, o.ContestedUntilMs, ends,
                o.ContestedUntilMs is null && IsResting(o, Now), insider ? [.. forces.Select(ViewOf)] : null, insider ? forces.Sum(f => GuardOf(f.Ships)) : null);
        }
        return new SiteView(s.Id, s.Name, s.Ring, s.Index, s.Trait, s.Relay, s.Kind, s.OwnerId, access,
            IsLastColony(s), occ, access == "none" || s.Colony is null ? null : ColonyFor(s, access == "own"), IntelFor(me, s, access));
    }

    private IntelView? IntelFor(Player me, Site s, string access)
    {
        if (access != "none") return null;
        var best = S.Players.Values.Where(p => Friendly(p.Id, me.Id) && p.Intel.ContainsKey(s.Id))
            .Select(p => (p.Id, Intel: p.Intel[s.Id])).OrderByDescending(x => x.Intel.AtMs).ThenByDescending(x => x.Id == me.Id).FirstOrDefault();
        return best.Intel is not { } i ? null : new IntelView(i.AtMs, best.Id, i.OwnerId, i.Ships, i.Levels, i.Alloy, i.Propellant, i.Guard);
    }

    private ColonyView ColonyFor(Site s, bool own)
    {
        var c = s.Colony!;
        var (a, p) = StockAt(s, Now);
        var support = S.Fleets.Values.Where(f => f.TargetId == s.Id && f.State == FleetState.Support);
        return new ColonyView((double)a / Fx.One, (double)p / Fx.One, AlloyRate(s), PropellantRate(s), Cap(s), Reserve(s), c.Levels, c.Garrison, c.Builds, c.Yard, B.BuildSpeedPercent * Handicap(s) / 100,
            (GuardOf(c.Garrison) + support.Sum(f => GuardOf(f.Ships))) * (100 + GuardPercent(s)) / 100, GuardPercent(s), SensorMinutes(s), c.UnrestUntilMs, c.GraceUntilMs,
            own ? [.. Structure.All.Select(k => UpgradeFor(s, k, a, p))] : null, own ? [.. Ship.All.Select(k => YardFor(s, k, a, p))] : null);
    }

    private UpgradeView UpgradeFor(Site s, string key, long alloy, long propellant)
    {
        var c = s.Colony!;
        var level = c.Level(key) + c.Builds.Count(b => b.Structure == key);
        if (level >= B.MaxLevel) return new UpgradeView(key, c.Level(key), level, 0, 0, 0, Effect(s, key, level), Effect(s, key, level), "Highest level");
        var cost = B.StructureCost(key, level);
        return new UpgradeView(key, c.Level(key), level + 1, cost.Alloy, cost.Propellant, BuildMsAt(s, key, level), Effect(s, key, level), Effect(s, key, level + 1),
            s.Occupation is not null ? "Occupied: nothing can be ordered here"
            : c.Builds.Count >= B.MaxQueue ? "Construction queue is full" : Shortfall(s, cost, alloy, propellant));
    }

    private YardView YardFor(Site s, string ship, long alloy, long propellant)
    {
        var spec = B.Ships[ship];
        return new YardView(ship, spec.Alloy, spec.Propellant, ShipMsAt(s, ship), MooringRoom(s.OwnerId!, ship),
            s.Occupation is not null ? "Occupied: nothing can be ordered here"
            : s.Colony!.Level(Structure.Shipyard) < spec.Shipyard ? $"Needs shipyard level {spec.Shipyard}"
            : MooringRoom(s.OwnerId!, ship) == 0 ? "No free moorings. Raise a shipyard, or take another colony"
            : s.Colony.Yard.Count >= B.MaxQueue ? "Shipyard queue is full" : Shortfall(s, new Cost(spec.Alloy, spec.Propellant), alloy, propellant));
    }

    private string? Shortfall(Site s, Cost cost, long alloy, long propellant)
    {
        if (cost.Alloy > Cap(s) || cost.Propellant > Cap(s)) return "Costs more than this depot can hold. Raise the depot first.";
        long a = cost.Alloy - alloy / Fx.One, p = cost.Propellant - propellant / Fx.One;
        return (a, p) switch
        {
            ( > 0, > 0) => $"Needs {a} alloy and {p} propellant more",
            ( > 0, _) => $"Needs {a} more alloy",
            (_, > 0) => $"Needs {p} more propellant",
            _ => null,
        };
    }

    private string Effect(Site s, string key, int level) => key switch
    {
        Structure.Mine => $"{AlloyRate(s, level)} alloy/h",
        Structure.Refinery => $"{PropellantRate(s, level)} propellant/h",
        Structure.Depot => $"holds {Cap(s, level)}, {Reserve(s, level)} safe from raiders",
        Structure.Shipyard => $"interceptor in {ShipMsAt(s, Ship.Interceptor, level) / 1000 / 60.0:0.#} min, moorings for {MooringsAt(level)} ships{(level >= B.Ships[Ship.Anchor].Shipyard ? ", builds anchors" : "")}",
        Structure.Sensor => $"{SensorMinutes(s, level)} min warning{(level >= B.SensorMissionLevel ? ", size and intent" : level >= B.SensorSizeLevel ? ", fleet size" : "")}",
        _ => $"+{GuardPercent(s, level)}% garrison guard, +{level / B.SpireLevelsPerCommand} command (one per {B.SpireLevelsPerCommand} levels)",
    };

    private List<ThreatView> Threats(Player me)
    {
        var list = new List<ThreatView>();
        foreach (var f in S.Fleets.Values)
        {
            if (f.State != FleetState.Outbound || Friendly(f.OwnerId, me.Id)) continue;
            var target = S.Sites[f.TargetId];
            if (f.Detected && Friendly(target.OwnerId, me.Id))
            {
                var level = target.Colony!.Level(Structure.Sensor);
                list.Add(new ThreatView(f.Id, f.TargetId, f.OriginId, f.ArriveMs, level >= B.SensorSizeLevel ? SizeBand(f.Ships.Values.Sum()) : null,
                    level >= B.SensorMissionLevel ? f.Mission.ToString().ToLowerInvariant() : null));
            }
            else if (target.Occupation is { } o && Friendly(o.OccupierId, me.Id) && f.ArriveMs - Now <= B.OccupierSightMinutes * 60_000L)
                list.Add(new ThreatView(f.Id, f.TargetId, null, f.ArriveMs, null, null));
        }
        return [.. list.OrderBy(t => t.ArriveMs).ThenBy(t => t.FleetId, IdOrder.Instance)];
    }

    private static string SizeBand(int ships) => ships switch { <= 3 => "a few (1-3)", <= 10 => "a squadron (4-10)", <= 25 => "a wing (11-25)", _ => "an armada (26+)" };
}
