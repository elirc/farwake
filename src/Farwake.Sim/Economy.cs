namespace Farwake.Sim;

public sealed partial class Simulation
{
    // ---- Rates and capabilities. Everything the player is told about a level comes from here. ----

    public int AlloyRate(Site site, int? level = null) => Rate(site, B.MineRate[level ?? site.Colony!.Level(Structure.Mine)], TraitOf(site).AlloyPercent);
    public int PropellantRate(Site site, int? level = null) => Rate(site, B.RefineryRate[level ?? site.Colony!.Level(Structure.Refinery)], TraitOf(site).PropellantPercent);

    private int Rate(Site site, int basic, int traitPercent)
    {
        var rate = basic * (100 + traitPercent) / 100;
        if (site.Occupation is not null) rate = rate * B.OccupationProductionPercent / 100;
        if (site.Colony!.UnrestUntilMs is not null) rate = rate * B.UnrestProductionPercent / 100;
        return rate;
    }

    public TraitSpec TraitOf(Site site) => B.Traits[site.Trait];
    public int Cap(Site site, int? level = null) => B.DepotCap[level ?? site.Colony!.Level(Structure.Depot)] * (100 + TraitOf(site).CapPercent) / 100;
    public int Reserve(Site site, int? level = null) => Cap(site, level) * B.ReservePercent / 100;
    public int SensorMinutes(Site site, int? level = null) => (level ?? site.Colony!.Level(Structure.Sensor)) * B.SensorMinutesPerLevel + TraitOf(site).SensorMinutes;
    public int GuardPercent(Site site, int? level = null) => (level ?? site.Colony?.Level(Structure.Spire) ?? 0) * B.SpireGuardPercentPerLevel + TraitOf(site).GuardPercent;
    public long ShipMsAt(Site site, string ship, int? level = null) =>
        Math.Max(1000, B.ShipMs(ship, level ?? site.Colony!.Level(Structure.Shipyard)) * 100 / (100 + TraitOf(site).YardPercent) * 100 / Handicap(site));
    /// <summary>From <paramref name="level"/> to the next.</summary>
    public long BuildMsAt(Site site, string structure, int level) => Math.Max(1000, B.StructureMs(structure, level) * 100 / Handicap(site));
    /// <summary>A bot may be set to build faster or slower than people do. A hundred for everybody else.</summary>
    private int Handicap(Site site) => site.OwnerId is { } o && S.Players[o].Bot is { } bot ? bot.BuildSpeed : 100;

    public int CommandCapacity(string playerId) =>
        B.BaseCommandCapacity + ColoniesOf(playerId).Sum(s => s.Colony!.Level(Structure.Spire) / B.SpireLevelsPerCommand);

    public int MooringsAt(int shipyardLevel) => B.MooringsPerColony + B.MooringsPerShipyardLevel * shipyardLevel;
    public int Moorings(string playerId) => ColoniesOf(playerId).Sum(s => MooringsAt(s.Colony!.Level(Structure.Shipyard)));

    /// <summary>Every ship a player owns or has on order, wherever it is. Losing colonies never destroys ships; it only stops new ones.</summary>
    public int MooringsUsed(string playerId) =>
        ColoniesOf(playerId).Sum(s => s.Colony!.Garrison.Sum(x => B.Ships[x.Key].Moorings * x.Value) + s.Colony.Yard.Sum(y => B.Ships[y.Ship].Moorings * y.Count))
        + S.Fleets.Values.Where(f => f.OwnerId == playerId).Sum(f => f.Ships.Sum(x => B.Ships[x.Key].Moorings * x.Value));

    /// <summary>How many more of a ship may be ordered. The first of each kind always finds a mooring, so a captain who has lost colonies but kept a great fleet can still build
    /// the anchor that wins one back.</summary>
    public int MooringRoom(string playerId, string ship)
    {
        var room = Math.Max(0, Moorings(playerId) - MooringsUsed(playerId)) / B.Ships[ship].Moorings;
        return room > 0 ? room : ShipsOwned(playerId, ship) == 0 ? 1 : 0;
    }

    private int ShipsOwned(string playerId, string ship) =>
        ColoniesOf(playerId).Sum(s => s.Colony!.Garrison.GetValueOrDefault(ship) + s.Colony.Yard.Where(y => y.Ship == ship).Sum(y => y.Count))
        + S.Fleets.Values.Where(f => f.OwnerId == playerId).Sum(f => f.Ships.GetValueOrDefault(ship));

    /// <summary>Colonies held, occupations under way and conquest fleets still outbound.</summary>
    public int CommandUsed(string playerId) =>
        ColoniesOf(playerId).Count()
        + S.Sites.Values.Count(s => s.Occupation?.OccupierId == playerId)
        + S.Fleets.Values.Count(f => f.OwnerId == playerId && f is { Mission: Mission.Conquest, State: FleetState.Outbound });

    // ---- Stock ----

    /// <summary>Brings stock up to date. Must run before owner, stock, rate, cap or level changes.</summary>
    internal void Settle(Site site)
    {
        if (site.Colony is not { } c) return;
        var dt = Now - c.SettledMs;
        c.SettledMs = Now;
        if (dt <= 0) return;
        var cap = Fx.Of(Cap(site));
        c.AlloyFx = Math.Min(cap, c.AlloyFx + AlloyRate(site) * dt);
        c.PropellantFx = Math.Min(cap, c.PropellantFx + PropellantRate(site) * dt);
    }

    /// <summary>Current stock without changing anything, for views.</summary>
    public (long Alloy, long Propellant) StockAt(Site site, long t)
    {
        var c = site.Colony!;
        var dt = Math.Max(0, t - c.SettledMs);
        var cap = Fx.Of(Cap(site));
        return (Math.Min(cap, c.AlloyFx + AlloyRate(site) * dt), Math.Min(cap, c.PropellantFx + PropellantRate(site) * dt));
    }

    private void RequireStock(Site site, Cost cost)
    {
        var (a, p) = StockAt(site, Now);
        var shortA = cost.Alloy - Fx.Floor(a);
        var shortP = cost.Propellant - Fx.Floor(p);
        if (shortA <= 0 && shortP <= 0) return;
        var parts = new List<string>();
        if (shortA > 0) parts.Add($"{shortA} more alloy");
        if (shortP > 0) parts.Add($"{shortP} more propellant");
        throw new RuleException("too_costly", $"{site.Name} needs {string.Join(" and ", parts)}.");
    }

    private void Spend(Site site, Cost cost)
    {
        Settle(site);
        site.Colony!.AlloyFx -= Fx.Of(cost.Alloy);
        site.Colony.PropellantFx -= Fx.Of(cost.Propellant);
    }

    /// <summary>Unloads what fits and returns what did not.</summary>
    internal (int Alloy, int Propellant) Deposit(Site site, int alloy, int propellant)
    {
        Settle(site);
        var c = site.Colony!;
        var cap = Fx.Of(Cap(site));
        var a = Math.Min(alloy, (int)((cap - c.AlloyFx) / Fx.One));
        var p = Math.Min(propellant, (int)((cap - c.PropellantFx) / Fx.One));
        c.AlloyFx += Fx.Of(a);
        c.PropellantFx += Fx.Of(p);
        return (alloy - a, propellant - p);
    }

    // ---- Queues ----

    private CommandResult EnqueueBuild(Player me, BuildPayload p)
    {
        var site = OwnedColony(me, p.SiteId);
        if (p.Structure is null || !Structure.All.Contains(p.Structure)) throw new RuleException("bad_structure", "There is no such structure.");
        var c = site.Colony!;
        if (c.Builds.Count >= B.MaxQueue) throw new RuleException("queue_full", $"The construction queue at {site.Name} is full.");
        var from = c.Level(p.Structure) + c.Builds.Count(b => b.Structure == p.Structure);
        if (from >= B.MaxLevel) throw new RuleException("max_level", "That structure is already at its highest level.");
        var cost = B.StructureCost(p.Structure, from);
        RequireStock(site, cost);

        Spend(site, cost);
        var item = new BuildItem { Id = S.MakeId("B"), Structure = p.Structure, ToLevel = from + 1, RemainingMs = BuildMsAt(site, p.Structure, from) };
        c.Builds.Add(item);
        ResumeQueues(site);
        Log("build", $"{me.Name} queued {p.Structure} {item.ToLevel} at {site.Name} for {cost.Alloy} alloy, {cost.Propellant} propellant.", me.Id, site.Id);
        return Ok($"{Label(p.Structure)} level {item.ToLevel} queued at {site.Name}.", new { itemId = item.Id, dueMs = item.DueMs });
    }

    private CommandResult EnqueueShips(Player me, ShipPayload p)
    {
        var site = OwnedColony(me, p.SiteId);
        if (p.Ship is null || !B.Ships.TryGetValue(p.Ship, out var spec)) throw new RuleException("bad_ship", "There is no such ship.");
        if (p.Count < 1 || p.Count > B.MaxShipBatch) throw new RuleException("bad_count", $"Order between 1 and {B.MaxShipBatch} ships.");
        var c = site.Colony!;
        if (c.Level(Structure.Shipyard) < spec.Shipyard) throw new RuleException("shipyard_level", $"{Label(p.Ship)}s need shipyard level {spec.Shipyard}.");
        if (c.Yard.Count >= B.MaxQueue) throw new RuleException("queue_full", $"The shipyard queue at {site.Name} is full.");
        var room = MooringRoom(me.Id, p.Ship);
        if (p.Count > room) throw new RuleException("moorings", $"Your colonies have moorings for {room} more {p.Ship}{(room == 1 ? "" : "s")}. Raise a shipyard, or take another colony.");
        var cost = new Cost(spec.Alloy, spec.Propellant) * p.Count;
        RequireStock(site, cost);

        Spend(site, cost);
        var item = new ShipItem { Id = S.MakeId("Y"), Ship = p.Ship, Count = p.Count, RemainingMs = ShipMsAt(site, p.Ship) };
        c.Yard.Add(item);
        ResumeQueues(site);
        Log("yard", $"{me.Name} ordered {p.Count} {p.Ship} at {site.Name} for {cost.Alloy} alloy, {cost.Propellant} propellant.", me.Id, site.Id);
        return Ok($"{p.Count} {Label(p.Ship).ToLowerInvariant()}{(p.Count == 1 ? "" : "s")} ordered at {site.Name}.", new { itemId = item.Id, dueMs = item.DueMs });
    }

    internal static string Label(string key) => key switch
    {
        Structure.Sensor => "Sensor array",
        Structure.Spire => "Command spire",
        _ => char.ToUpperInvariant(key[0]) + key[1..],
    };

    /// <summary>Starts whatever is at the head of each queue. Safe to call at any time; does nothing while occupied.</summary>
    internal void ResumeQueues(Site site)
    {
        if (site.Occupation is not null || site.Colony is not { } c) return;
        if (c.Builds.FirstOrDefault() is { DueMs: null } b)
        {
            b.DueMs = Now + b.RemainingMs;
            Schedule(EventKind.StructureDone, b.DueMs.Value, site.Id, b.Id);
        }
        if (c.Yard.FirstOrDefault() is { DueMs: null } y)
        {
            y.DueMs = Now + y.RemainingMs;
            Schedule(EventKind.ShipDone, y.DueMs.Value, site.Id, y.Id);
        }
    }

    /// <summary>Freezes both queues, keeping the time already worked.</summary>
    internal void SuspendQueues(Site site)
    {
        if (site.Colony is not { } c) return;
        if (c.Builds.FirstOrDefault() is { DueMs: { } bd } b) { b.RemainingMs = Math.Max(0, bd - Now); b.DueMs = null; }
        if (c.Yard.FirstOrDefault() is { DueMs: { } yd } y) { y.RemainingMs = Math.Max(0, yd - Now); y.DueMs = null; }
    }

    private void OnStructureDone(ScheduledEvent ev)
    {
        var site = S.Sites[ev.Ref];
        if (site.Colony?.Builds.FirstOrDefault() is not { } item || item.Id != ev.Token || item.DueMs != ev.DueMs) return;
        Settle(site);
        site.Colony.Levels[item.Structure] = item.ToLevel;
        site.Colony.Builds.RemoveAt(0);
        ResumeQueues(site);
        if (item.Structure == Structure.Sensor) RescanFor(site);
        Tell(site.OwnerId, "built", $"{Label(item.Structure)} level {item.ToLevel} finished at {site.Name}.", site.Id);
    }

    private void OnShipDone(ScheduledEvent ev)
    {
        var site = S.Sites[ev.Ref];
        if (site.Colony?.Yard.FirstOrDefault() is not { } item || item.Id != ev.Token || item.DueMs != ev.DueMs) return;
        AddShips(site.Colony.Garrison, item.Ship, 1);
        Count(S.ShipsCreated, item.Ship, 1);
        item.DueMs = null;
        if (--item.Count > 0) item.RemainingMs = ShipMsAt(site, item.Ship);
        else
        {
            site.Colony.Yard.RemoveAt(0);
            Tell(site.OwnerId, "ships", $"The last {Label(item.Ship).ToLowerInvariant()} of the order at {site.Name} is ready.", site.Id);
        }
        ResumeQueues(site);
    }

    private void OnUnrestEnd(ScheduledEvent ev)
    {
        var site = S.Sites[ev.Ref];
        if (site.Colony?.UnrestUntilMs != ev.DueMs) return;
        Settle(site);
        site.Colony.UnrestUntilMs = null;
        Tell(site.OwnerId, "unrest", $"{site.Name} is back to full production.", site.Id);
    }

    internal static void AddShips(SortedDictionary<string, int> to, string ship, int n)
    {
        var total = to.GetValueOrDefault(ship) + n;
        if (total < 0) throw new InvalidOperationException($"Negative {ship} count.");
        if (total == 0) to.Remove(ship); else to[ship] = total;
    }

    internal static void AddShips(SortedDictionary<string, int> to, IEnumerable<KeyValuePair<string, int>> ships)
    {
        foreach (var (ship, n) in ships.ToList()) AddShips(to, ship, n);
    }

    private static void Count(SortedDictionary<string, long> tally, string ship, long n) => tally[ship] = tally.GetValueOrDefault(ship) + n;
}
