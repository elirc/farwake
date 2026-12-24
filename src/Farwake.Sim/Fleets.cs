namespace Farwake.Sim;

/// <summary>Everything the order composer shows before confirmation. Launch uses the same calculation.</summary>
public sealed record Quote(
    string OriginId, string TargetId, Mission Mission, Side Side, IReadOnlyList<string> Path, int Hops, int MinutesPerHop, int Fuel,
    long DepartMs, long ArriveMs, long? HomeMs, string LaneKey, long NextTurnMs, int Hold, int Strike, int Guard,
    int HomeGuardAfter, IReadOnlyDictionary<string, int> HomeShipsAfter, long? OccupationEndsMs, long? OccupationRequiredMs, string? Warning);

public sealed partial class Simulation
{
    public int StrikeOf(IEnumerable<KeyValuePair<string, int>> ships) => ships.Sum(s => B.Ships[s.Key].Strike * s.Value);
    public int GuardOf(IEnumerable<KeyValuePair<string, int>> ships) => ships.Sum(s => B.Ships[s.Key].Guard * s.Value);
    public int HoldOf(IEnumerable<KeyValuePair<string, int>> ships) => ships.Sum(s => B.Ships[s.Key].Hold * s.Value);
    public int MinutesPerHop(IEnumerable<KeyValuePair<string, int>> ships) => ships.Where(s => s.Value > 0).Max(s => B.Ships[s.Key].MinutesPerHop);

    public int FuelFor(Site origin, IEnumerable<KeyValuePair<string, int>> ships, int hops)
    {
        var perHop = ships.Sum(s => (long)B.Ships[s.Key].FuelPerHop * s.Value);
        var extra = Math.Max(0, ColoniesOf(origin.OwnerId!).Count() - B.FreeColonies);
        var percent = 100 + B.FuelPercentPerExtraColony * extra + TraitOf(origin).FuelPercent;
        return (int)Math.Clamp((perHop * hops * percent + 99) / 100, 1, int.MaxValue);
    }

    /// <summary>Validates an order completely without changing anything.</summary>
    public Quote QuoteLaunch(Player me, LaunchPayload p)
    {
        var origin = OwnedColony(me, p.OriginId);
        var target = SiteOf(p.TargetId);
        if (origin == target) throw new RuleException("same_site", "Choose somewhere else to send this fleet.");
        var ships = CleanShips(p.Ships);
        foreach (var (ship, n) in ships)
            if (origin.Colony!.Garrison.GetValueOrDefault(ship) < n)
                throw new RuleException("not_enough_ships", $"{origin.Name} has only {origin.Colony.Garrison.GetValueOrDefault(ship)} {Label(ship).ToLowerInvariant()}s.");
        if (S.Fleets.Values.Count(f => f.OwnerId == me.Id) >= B.MaxFleets) throw new RuleException("too_many_fleets", $"You already have {B.MaxFleets} fleets out.");

        if (!Enum.IsDefined(p.Mission) || !Enum.IsDefined(p.Side)) throw new RuleException("bad_mission", "There is no such mission.");
        var side = p.Mission == Mission.Reinforce ? p.Side : Side.Owner;
        CheckMission(me, target, p.Mission, side, ships);

        int alloy = p.Cargo?.Alloy ?? 0, propellant = p.Cargo?.Propellant ?? 0;
        if (alloy < 0 || propellant < 0) throw new RuleException("bad_cargo", "Cargo cannot be negative.");
        var hold = HoldOf(ships);
        if (p.Mission != Mission.Supply && alloy + propellant > 0) throw new RuleException("bad_cargo", "Only supply convoys leave with cargo.");
        if (p.Mission == Mission.Supply && alloy + propellant == 0) throw new RuleException("bad_cargo", "Load some cargo first.");
        if ((long)alloy + propellant > hold) throw new RuleException("over_hold", $"These ships can carry {hold}. Take less, or send more haulers.");

        var path = Orbits.Route(S, origin.Id, target.Id, Now);
        var hops = path.Count - 1;
        var perHop = MinutesPerHop(ships);
        var fuel = FuelFor(origin, ships, hops);
        RequireStock(origin, new Cost(alloy, checked(propellant + fuel)));

        var travel = hops * perHop * 60_000L;
        var after = new SortedDictionary<string, int>(origin.Colony!.Garrison, StringComparer.Ordinal);
        foreach (var (ship, n) in ships) AddShips(after, ship, -n);
        var arrive = Now + travel;
        long? required = p.Mission == Mission.Conquest ? RequiredOccupationMs(target) : null;
        long? ends = required is { } r ? ProjectOccupationEnd(target, arrive, r) : null;
        return new Quote(origin.Id, target.Id, p.Mission, side, path, hops, perHop, fuel, Now, arrive,
            p.Mission is Mission.Scout or Mission.Raid or Mission.Supply ? arrive + travel : null,
            Orbits.LaneKey(S, Now), Orbits.NextTurnMs(S, Now), hold, StrikeOf(ships), GuardOf(ships),
            GuardOf(after) * (100 + GuardPercent(origin)) / 100, after, ends, required, LaunchWarning(me, target, p.Mission, side));
    }

    private SortedDictionary<string, int> CleanShips(Dictionary<string, int>? ships)
    {
        var clean = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (ship, n) in ships ?? [])
        {
            if (!B.Ships.ContainsKey(ship)) throw new RuleException("bad_ship", "There is no such ship.");
            if (n is < 0 or > 1_000_000) throw new RuleException("bad_count", "Ship counts must be whole and positive.");
            if (n > 0) clean[ship] = n;
        }
        return clean.Count > 0 ? clean : throw new RuleException("no_ships", "Choose at least one ship.");
    }

    private void CheckMission(Player me, Site target, Mission mission, Side side, SortedDictionary<string, int> ships)
    {
        if (target.Kind == SiteKind.Berth) throw new RuleException("berth", $"{target.Name} is held for a captain who has not joined yet.");
        var friendly = Friendly(target.OwnerId, me.Id);
        switch (mission)
        {
            case Mission.Scout:
                if (!ships.ContainsKey(Ship.Scout) || ships.Count > 1) throw new RuleException("scouts_only", "A scouting run is flown by scouts alone.");
                if (target.OwnerId == me.Id) throw new RuleException("own_site", "You can already see your own colony.");
                break;
            case Mission.Raid:
                if (friendly) throw new RuleException("friendly", $"{target.Name} is friendly.");
                if (target.Colony is null) throw new RuleException("nothing_there", "There is nothing to raid at an outpost.");
                if (StrikeOf(ships) == 0) throw new RuleException("no_strike", "This fleet cannot fight. Add raiders or interceptors.");
                CheckTarget(me, target);
                break;
            case Mission.Conquest:
                if (friendly) throw new RuleException("friendly", $"{target.Name} is friendly.");
                if (!ships.ContainsKey(Ship.Anchor)) throw new RuleException("no_anchor", "Conquest needs at least one anchor ship.");
                CheckTarget(me, target);
                if (IsLastColony(target)) throw new RuleException("last_colony", $"{target.Name} is {NameOf(target.OwnerId)}'s last colony. It can be raided but never taken.");
                if (target.Colony?.GraceUntilMs > Now) throw new RuleException("grace", $"{target.Name} changed hands recently and cannot be claimed again yet.");
                if (WithdrewUntil(target, me.Id) is { } until) throw new RuleException("withdrew", $"You or an ally gave up an occupation of {target.Name}. Neither of you can begin another for {Span(until - Now + 59_999)}.");
                if (CommandUsed(me.Id) >= CommandCapacity(me.Id)) throw new RuleException("command_capacity", "Your command capacity is full. Raise a command spire to govern another colony.");
                break;
            case Mission.Reinforce when side == Side.Owner:
                if (!friendly) throw new RuleException("not_friendly", "You can only defend your own and your allies' colonies.");
                break;
            case Mission.Reinforce:
                if (target.Occupation is not { } occ || !Friendly(occ.OccupierId, me.Id)) throw new RuleException("no_occupation", "Neither you nor an ally is occupying that site.");
                break;
            case Mission.Supply:
                if (!friendly) throw new RuleException("not_friendly", "Convoys only go to your own and your allies' colonies.");
                if (target.Occupation is not null) throw new RuleException("occupied", $"{target.Name} is occupied. A convoy cannot land.");
                break;
        }
    }

    private void CheckTarget(Player me, Site target)
    {
        if (target.Occupation is { } o && Friendly(o.OccupierId, me.Id)) throw new RuleException("friendly", $"{NameOf(o.OccupierId)} already holds that orbit. Send reinforcements instead.");
        if (AtTruce(me.Id, target.Occupation?.OccupierId)) throw new RuleException("truce", $"You and {NameOf(target.Occupation!.OccupierId)} were allies until recently, and they hold that orbit. The truce between you still stands.");
        if (target.OwnerId is not { } t) return;
        if (S.Players[t].ProtectedUntilMs > Now) throw new RuleException("protected", $"{NameOf(t)} is under newcomer protection.");
        if (AtTruce(me.Id, t)) throw new RuleException("truce", $"You and {NameOf(t)} were allies until recently. The truce between you still stands.");
    }

    /// <summary>A player's last non-relay colony can never be taken.</summary>
    internal bool IsLastColony(Site site) => site.OwnerId is { } o && !site.Relay && ColoniesOf(o).Count(s => !s.Relay) == 1;

    private string? LaunchWarning(Player me, Site target, Mission mission, Side side) => me.ProtectedUntilMs > Now && EndsProtection(me, target, mission, side)
        ? "Launching this ends your newcomer protection immediately." : null;

    private static bool EndsProtection(Player me, Site target, Mission mission, Side side) => mission switch
    {
        Mission.Raid => target.OwnerId is not null || target.Occupation is not null,
        Mission.Conquest => target.OwnerId is not null || target.Occupation is not null || target.Relay,
        Mission.Reinforce when side == Side.Occupier => target.OwnerId is not null,
        Mission.Reinforce => target.OwnerId != me.Id && target.Occupation is not null,
        _ => false,
    };

    private CommandResult Launch(Player me, LaunchPayload p)
    {
        if (p.LaneKey != Orbits.LaneKey(S, Now)) throw new RuleException("lanes_changed", "The rings have turned since this route was drawn. Check the new route and confirm again.");
        var q = QuoteLaunch(me, p);
        var origin = S.Sites[q.OriginId];
        var target = S.Sites[q.TargetId];
        var ships = CleanShips(p.Ships);
        int alloy = p.Cargo?.Alloy ?? 0, propellant = p.Cargo?.Propellant ?? 0;

        Spend(origin, new Cost(alloy, propellant + q.Fuel));
        foreach (var (ship, n) in ships) AddShips(origin.Colony!.Garrison, ship, -n);
        if (EndsProtection(me, target, q.Mission, q.Side)) EndProtection(me);
        var fleet = new Fleet
        {
            Id = S.MakeId("F"), OwnerId = me.Id, OriginId = origin.Id, TargetId = target.Id, Mission = q.Mission, Side = q.Side,
            State = FleetState.Outbound, Ships = ships, Alloy = alloy, Propellant = propellant, Path = [.. q.Path],
            DepartMs = Now, ArriveMs = q.ArriveMs, WakeMs = q.ArriveMs - Now, SosId = AnswerSos(me, target, q),
        };
        S.Fleets.Add(fleet.Id, fleet);
        ScheduleArrival(fleet);
        ScheduleDetection(fleet);
        Log("launch", $"{me.Name} launched {Describe(ships)} from {origin.Name} to {target.Name} ({q.Mission}), {q.Hops} hops, {q.Fuel} fuel.", me.Id, target.Id, fleet.Id);
        return Ok($"Fleet {fleet.Id} away. Arrives in {(fleet.ArriveMs - Now) / 60_000} min.", new { fleetId = fleet.Id, arriveMs = fleet.ArriveMs, path = fleet.Path, fuel = q.Fuel });
    }

    internal static string Describe(IEnumerable<KeyValuePair<string, int>> ships) =>
        string.Join(", ", ships.Select(s => $"{s.Value} {Label(s.Key).ToLowerInvariant()}{(s.Value == 1 ? "" : "s")}"));

    private void EndProtection(Player p)
    {
        if (p.ProtectedUntilMs <= Now) return;
        p.ProtectedUntilMs = Now;
        Tell(p.Id, "protection", "Your newcomer protection has ended because of your own attack.");
    }

    private void ScheduleArrival(Fleet f) => Schedule(EventKind.Arrival, f.ArriveMs, f.Id, f.State.ToString(), f switch
    {
        { State: FleetState.Returning or FleetState.Adrift } => 40,
        { Mission: Mission.Supply } => 40,
        { Mission: Mission.Reinforce, Side: Side.Owner } => 41,
        { Mission: Mission.Reinforce } => 42,
        { Mission: Mission.Scout } => 43,
        { Mission: Mission.Raid } => 44,
        _ => 45,
    });

    private CommandResult Recall(Player me, RecallPayload p)
    {
        if (p.FleetId is null || !S.Fleets.TryGetValue(p.FleetId, out var f) || f.OwnerId != me.Id) throw new RuleException("no_such_fleet", "That fleet is not yours to command.");
        if (f.State is FleetState.Occupying or FleetState.Relief && S.Sites[f.TargetId].Occupation?.ContestedUntilMs is not null)
            throw new RuleException("contested", "That orbit is contested. No fleet can leave until the battle is decided.");
        switch (f.State)
        {
            case FleetState.Outbound: TurnRound(f); break;
            case FleetState.Support: SendHome(f); break;
            case FleetState.Occupying: WithdrawOccupying(f); break;
            default: throw new RuleException("already_home_bound", "That fleet is already on its way home.");
        }
        Log("recall", $"{me.Name} recalled {f.Id}.", me.Id, f.TargetId, f.Id);
        return Ok($"Fleet {f.Id} is coming home. Arrives in {(f.ArriveMs - Now + 59_999) / 60_000} min.", new { fleetId = f.Id, arriveMs = f.ArriveMs });
    }

    // ---- Going home ----

    /// <summary>Rides the wake home from the target: exactly as long as the trip out.</summary>
    internal void SendHome(Fleet f) => Homeward(f, f.WakeMs, [.. Enumerable.Reverse(f.Path)], 0);

    /// <summary>Turns back part-way: exactly as long as already flown.</summary>
    internal void TurnRound(Fleet f)
    {
        var flown = Now - f.DepartMs;
        var total = Math.Max(1, f.ArriveMs - f.DepartMs);
        Homeward(f, flown, [.. Enumerable.Reverse(f.Path)], (int)(1000 - flown * 1000 / total));
    }

    private void Homeward(Fleet f, long duration, List<string> path, int fromPermille)
    {
        f.State = FleetState.Returning;
        f.Path = path;
        f.FromPermille = fromPermille;
        f.DepartMs = Now;
        f.ArriveMs = Now + duration;
        ScheduleArrival(f);
    }

    private void OnArrival(ScheduledEvent ev)
    {
        if (!S.Fleets.TryGetValue(ev.Ref, out var f) || f.ArriveMs != ev.DueMs || f.State.ToString() != ev.Token) return;
        if (f.State is FleetState.Returning or FleetState.Adrift) { Dock(f); return; }
        if (f.State != FleetState.Outbound) return;
        var target = S.Sites[f.TargetId];
        switch (f.Mission)
        {
            case Mission.Scout: ArriveScout(f, target); break;
            case Mission.Raid: ArriveRaid(f, target); break;
            case Mission.Conquest: ArriveConquest(f, target); break;
            case Mission.Reinforce when f.Side == Side.Owner: ArriveDefence(f, target); break;
            case Mission.Reinforce: ArriveOccupierSupport(f, target); break;
            case Mission.Supply: ArriveSupply(f, target); break;
        }
    }

    private void Dock(Fleet f)
    {
        var port = S.Sites[f.OriginId];
        if (port.OwnerId == f.OwnerId && port.Occupation is null)
        {
            S.Fleets.Remove(f.Id);
            AddShips(port.Colony!.Garrison, f.Ships);
            var (a, p) = Deposit(port, f.Alloy, f.Propellant);
            var brought = f.Alloy + f.Propellant - a - p;
            Tell(f.OwnerId, "home", $"{Describe(f.Ships)} home at {port.Name}{(brought > 0 ? $" with {f.Alloy - a} alloy and {f.Propellant - p} propellant" : "")}"
                + (a + p > 0 ? $". {a + p} units would not fit and were lost." : "."), port.Id);
            Log("dock", $"{f.Id} docked at {port.Name}: {Describe(f.Ships)}.", f.OwnerId, port.Id, f.Id);
            return;
        }
        // The documented stranded-ships rule: nearest open friendly port from here, or wait in deep space.
        var dist = Orbits.Distances(S, port.Id, Now);
        var open = ColoniesOf(f.OwnerId).Where(s => s.Occupation is null).OrderBy(s => dist[s.Id]).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
        if (open is null)
        {
            f.State = FleetState.Adrift;
            f.DepartMs = Now;
            f.ArriveMs = Now + B.StrandedRetryMinutes * 60_000L;
            ScheduleArrival(f);
            return;
        }
        Tell(f.OwnerId, "diverted", $"{port.Name} is closed to you. {Describe(f.Ships)} diverted to {open.Name}.", open.Id, fleetId: f.Id);
        Log("divert", $"{f.Id} diverted from {port.Name} to {open.Name}.", f.OwnerId, open.Id, f.Id);
        f.OriginId = open.Id;
        var path = Orbits.Route(S, port.Id, open.Id, Now);
        Homeward(f, (path.Count - 1) * MinutesPerHop(f.Ships) * 60_000L, path, 0);
    }

    private void TurnedAway(Fleet f, string why)
    {
        SendHome(f);
        Tell(f.OwnerId, "turned", $"Fleet {f.Id} turned home from {S.Sites[f.TargetId].Name}: {why}", f.TargetId, fleetId: f.Id);
        Log("turned", $"{f.Id} turned home: {why}", f.OwnerId, f.TargetId, f.Id);
    }

    // ---- Peaceful arrivals ----

    private void ArriveSupply(Fleet f, Site target)
    {
        if (!Friendly(target.OwnerId, f.OwnerId)) { TurnedAway(f, "it is no longer friendly."); return; }
        if (target.Occupation is not null) { TurnedAway(f, "the orbit is occupied, so the cargo stayed aboard."); return; }
        int sentA = f.Alloy, sentP = f.Propellant;
        (f.Alloy, f.Propellant) = Deposit(target, f.Alloy, f.Propellant);
        var text = $"Convoy landed {sentA - f.Alloy} alloy and {sentP - f.Propellant} propellant at {target.Name}."
            + (f.Alloy + f.Propellant > 0 ? $" The depot is full; {f.Alloy + f.Propellant} are coming back." : "");
        Tell(f.OwnerId, "supply", text, target.Id);
        if (target.OwnerId != f.OwnerId) Tell(target.OwnerId, "supply", $"{NameOf(f.OwnerId)}: {text}", target.Id);
        Log("supply", text, f.OwnerId, target.Id, f.Id);
        SendHome(f);
    }

    private void ArriveScout(Fleet f, Site target)
    {
        var defenders = (target.Colony?.Garrison.GetValueOrDefault(Ship.Scout) ?? 0)
            + S.Fleets.Values.Where(x => x.TargetId == target.Id && x is { State: FleetState.Support }).Sum(x => x.Ships.GetValueOrDefault(Ship.Scout));
        if (!Friendly(target.OwnerId, f.OwnerId) && defenders > f.Ships[Ship.Scout])
        {
            S.Fleets.Remove(f.Id);
            foreach (var (ship, n) in f.Ships) Count(S.ShipsLost, ship, n);
            AddReport("scout-lost", target.Id, [f.OwnerId], $"Scouts lost at {target.Name}", new { lost = f.Ships, reason = "More enemy scouts were on patrol than you sent." });
            Tell(f.OwnerId, "scout-lost", $"Your scouts did not come back from {target.Name}. More enemy scouts were on patrol.", target.Id);
            Tell(target.OwnerId, "scout-caught", $"Your scouts at {target.Name} caught and destroyed an intruder.", target.Id);
            Log("scout-lost", $"{f.Id} lost at {target.Name}.", f.OwnerId, target.Id, f.Id);
            return;
        }
        var intel = Photograph(target);
        S.Players[f.OwnerId].Intel[target.Id] = intel;
        var report = AddReport("scout", target.Id, [f.OwnerId], $"Scouted {target.Name}", intel);
        Tell(f.OwnerId, "scout", $"Scouts photographed {target.Name}: guard {intel.Guard}.", target.Id, report);
        SendHome(f);
    }

    internal Intel Photograph(Site site)
    {
        var intel = new Intel { AtMs = Now, OwnerId = site.OwnerId };
        if (site.Colony is not { } c) return intel;
        AddShips(intel.Ships, c.Garrison);
        foreach (var f in S.Fleets.Values.Where(x => x.TargetId == site.Id && x is { State: FleetState.Support })) AddShips(intel.Ships, f.Ships);
        foreach (var (k, v) in c.Levels) intel.Levels[k] = v;
        var (a, p) = StockAt(site, Now);
        (intel.Alloy, intel.Propellant) = (Fx.Floor(a), Fx.Floor(p));
        intel.Guard = GuardOf(intel.Ships) * (100 + GuardPercent(site)) / 100;
        return intel;
    }

    // ---- Detection ----

    private bool Hostile(Fleet f) => f is { State: FleetState.Outbound } && (f.Mission is Mission.Raid or Mission.Conquest or Mission.Scout || f is { Mission: Mission.Reinforce, Side: Side.Occupier });

    private long DetectionMs(Fleet f, Site target) => f.ArriveMs - SensorMinutes(target) * 60_000L;

    private void ScheduleDetection(Fleet f)
    {
        var target = S.Sites[f.TargetId];
        if (target.Occupation is not null) Schedule(EventKind.Detection, Math.Max(Now, SightMs(f)), f.Id);
        if (target.OwnerId is null || target.Colony is null || !Hostile(f)) return;
        Schedule(EventKind.Detection, Math.Max(Now, DetectionMs(f, target)), f.Id);
    }

    private long SightMs(Fleet f) => f.ArriveMs - B.OccupierSightMinutes * 60_000L;

    /// <summary>Fleets already on their way when an occupation begins must still come into the occupier's view on time.</summary>
    private void WatchApproaches(Site site)
    {
        foreach (var f in S.Fleets.Values.Where(f => f.TargetId == site.Id && f.State == FleetState.Outbound).ToList())
        {
            f.Sighted = false;
            Schedule(EventKind.Detection, Math.Max(Now, SightMs(f)), f.Id);
        }
    }

    private void OnDetection(ScheduledEvent ev)
    {
        if (!S.Fleets.TryGetValue(ev.Ref, out var f) || f.State != FleetState.Outbound) return;
        TryDetect(f);
        var target = S.Sites[f.TargetId];
        if (f.Sighted || target.Occupation is not { } o || SightMs(f) > Now || Friendly(o.OccupierId, f.OwnerId)) return;
        f.Sighted = true;
        foreach (var p in S.Players.Values.Where(p => Friendly(o.OccupierId, p.Id)))
            Tell(p.Id, "threat", $"Ships are closing on {target.Name}, which {(p.Id == o.OccupierId ? "you are" : NameOf(o.OccupierId) + " is")} occupying. They arrive in {(f.ArriveMs - Now + 59_999) / 60_000} min.", target.Id, fleetId: f.Id);
    }

    private void TryDetect(Fleet f)
    {
        var target = S.Sites[f.TargetId];
        if (f.Detected || !Hostile(f) || target.OwnerId is null || target.Colony is null || Friendly(target.OwnerId, f.OwnerId) || DetectionMs(f, target) > Now) return;
        f.Detected = true;
        Tell(target.OwnerId, "threat", $"Unknown ships inbound to {target.Name} from {S.Sites[f.OriginId].Name}. They arrive in {(f.ArriveMs - Now) / 60_000} min.", target.Id, fleetId: f.Id);
    }

    /// <summary>A better sensor array, or a new owner, may already be able to see what is coming.</summary>
    internal void RescanFor(Site site)
    {
        if (site.Colony is null) return;
        foreach (var f in S.Fleets.Values.Where(f => f.TargetId == site.Id && Hostile(f) && !f.Detected).ToList())
            Schedule(EventKind.Detection, Math.Max(Now, DetectionMs(f, site)), f.Id);
    }
}
