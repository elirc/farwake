namespace Farwake.Sim;

/// <summary>What a host changed about one kind of ship. Null leaves the number as the world began with it.</summary>
public sealed record ShipTuning(int? Strike = null, int? Guard = null, int? Hold = null, int? Alloy = null, int? Propellant = null, int? Minutes = null, int? FuelPerHop = null, int? MinutesPerHop = null);

/// <summary>Everything a host changed about a sandbox's numbers. Percentages are of the numbers the world began with; more is always more of the thing named.</summary>
public sealed record Tuning
{
    public int Production { get; init; } = 100;
    public int Storage { get; init; } = 100;
    public int Costs { get; init; } = 100;
    public int BuildSpeed { get; init; } = 100;
    public int YardSpeed { get; init; } = 100;
    public int TravelSpeed { get; init; } = 100;
    public int OccupationTime { get; init; } = 100;
    public int? VictoryHours { get; init; }
    public int? CommandCapacity { get; init; }
    public int? MooringsPerColony { get; init; }
    public SortedDictionary<string, ShipTuning> Ships { get; init; } = new(StringComparer.Ordinal);

    internal void Check(Balance from)
    {
        static void In(int? value, int least, int most, string what)
        {
            if (value < least || value > most) throw new RuleException("bad_setting", $"{what} must be {least} to {most}.");
        }
        In(Production, 10, 10_000, "Production, in percent,");
        In(Storage, 10, 10_000, "Storage, in percent,");
        In(Costs, 1, 1_000, "Costs, in percent,");
        In(BuildSpeed, 10, 10_000, "Construction speed, in percent,");
        In(YardSpeed, 10, 10_000, "Shipbuilding speed, in percent,");
        In(TravelSpeed, 25, 1_000, "Travel speed, in percent,");
        In(OccupationTime, 1, 1_000, "Occupation time, in percent,");
        In(VictoryHours, 1, 720, "Hours to victory");
        In(CommandCapacity, 1, 60, "Colonies each captain can command");
        In(MooringsPerColony, 1, 1_000, "Moorings per colony");
        foreach (var (key, t) in Ships ?? throw new RuleException("bad_setting", "Name the ships to change."))
        {
            if (t is null || !from.Ships.TryGetValue(key, out var spec)) throw new RuleException("bad_ship", "There is no such ship.");
            var name = Simulation.Label(key);
            // What a kind of ship is for cannot be taken from it: a raider without strike or an interceptor without guard leaves no way to play.
            In(t.Strike, Math.Min(spec.Strike, 1), 500, $"{name} strike");
            In(t.Guard, Math.Min(spec.Guard, 1), 500, $"{name} guard");
            In(t.Hold, Math.Min(spec.Hold, 1), 10_000, $"{name} hold");
            In(t.Alloy, 1, 10_000, $"{name} alloy cost");
            In(t.Propellant, 1, 10_000, $"{name} propellant cost");
            In(t.Minutes, 1, 1_440, $"{name} building minutes");
            In(t.FuelPerHop, 1, 100, $"{name} fuel per hop");
            In(t.MinutesPerHop, 1, 60, $"{name} minutes per hop");
        }
    }

    public Balance Apply(Balance b)
    {
        static int Share(int value, int percent) => value == 0 ? 0 : (int)Math.Max(1, ((long)value * percent + 50) / 100);
        return b with
        {
            MineRate = [.. b.MineRate.Select(x => Share(x, Production))],
            RefineryRate = [.. b.RefineryRate.Select(x => Share(x, Production))],
            DepotCap = [.. b.DepotCap.Select(x => Share(x, Storage))],
            BuildSpeedPercent = BuildSpeed,
            YardSpeedPercent = YardSpeed,
            VictoryHours = VictoryHours ?? b.VictoryHours,
            BaseCommandCapacity = CommandCapacity ?? b.BaseCommandCapacity,
            MooringsPerColony = MooringsPerColony ?? b.MooringsPerColony,
            OccupationMinutes = new(Share(b.OccupationMinutes.Player, OccupationTime), Share(b.OccupationMinutes.Neutral, OccupationTime), Share(b.OccupationMinutes.Outpost, OccupationTime)),
            Structures = new(b.Structures.ToDictionary(x => x.Key, x => x.Value with { Alloy = Share(x.Value.Alloy, Costs), Propellant = Share(x.Value.Propellant, Costs) }), StringComparer.Ordinal),
            Ships = new(b.Ships.ToDictionary(x => x.Key, x =>
            {
                var (s, t) = (x.Value, Ships.GetValueOrDefault(x.Key) ?? new());
                return s with
                {
                    Strike = t.Strike ?? s.Strike, Guard = t.Guard ?? s.Guard, Hold = t.Hold ?? s.Hold, Minutes = t.Minutes ?? s.Minutes, FuelPerHop = t.FuelPerHop ?? s.FuelPerHop,
                    Alloy = Share(t.Alloy ?? s.Alloy, Costs), Propellant = Share(t.Propellant ?? s.Propellant, Costs),
                    // The forecast plans with at most 120 minutes a hop.
                    MinutesPerHop = Math.Clamp(((t.MinutesPerHop ?? s.MinutesPerHop) * 100 + TravelSpeed - 1) / TravelSpeed, 1, 120),
                };
            }), StringComparer.Ordinal),
        };
    }
}

/// <summary>The host's hand on a sandbox's numbers. The rules themselves stay the same, and the numbers the world began with are kept.</summary>
public sealed partial class Simulation
{
    public void Tune(Tuning t)
    {
        RequireSandbox();
        var began = S.BaseBalance ?? S.Balance;
        t.Check(began);
        Retime(S.Sites.Values, () => { S.BaseBalance = began; S.Tuning = t; S.Balance = t.Apply(began); });
        // A count towards victory that is running goes on, to its new end.
        if (S.Victory is { Winner: null, Holder: { } holder, RunningSinceMs: { } since } v)
        {
            S.Events.RemoveAll(e => e.Kind == EventKind.VictoryCheck);
            Schedule(EventKind.VictoryCheck, Math.Max(Now, since + B.VictoryHours * 3_600_000L - v.ElapsedMs), holder);
        }
        S.RulesRevision++;
        Log("tuned", "The host changed this sandbox's numbers.");
        S.Version++;
    }

    /// <summary>Changes a number that rates or building times depend on. What was produced so far is kept, and work under way keeps the share of it that is done.</summary>
    private void Retime(IEnumerable<Site> where, Action change)
    {
        var sites = where.Where(s => s.Colony is not null).ToList();
        long Full(Site s, BuildItem i) => BuildMsAt(s, i.Structure, i.ToLevel - 1);
        var builds = new List<(Site Site, BuildItem Item, long Was)>();
        var ships = new List<(Site Site, ShipItem Item, long Was)>();
        foreach (var s in sites)
        {
            Settle(s);
            SuspendQueues(s);
            S.Events.RemoveAll(e => e.Kind is EventKind.StructureDone or EventKind.ShipDone && e.Ref == s.Id);
            builds.AddRange(s.Colony!.Builds.Select(i => (s, i, Full(s, i))));
            ships.AddRange(s.Colony.Yard.Select(i => (s, i, ShipMsAt(s, i.Ship))));
        }
        change();
        static long Scale(long left, long was, long now) => (long)((Int128)left * now / Math.Max(1, was));
        foreach (var (s, i, was) in builds) i.RemainingMs = Scale(i.RemainingMs, was, Full(s, i));
        foreach (var (s, i, was) in ships) i.RemainingMs = Scale(i.RemainingMs, was, ShipMsAt(s, i.Ship));
        foreach (var s in sites)
        {
            var cap = Fx.Of(Cap(s));
            (s.Colony!.AlloyFx, s.Colony.PropellantFx) = (Math.Min(cap, s.Colony.AlloyFx), Math.Min(cap, s.Colony.PropellantFx));
            ResumeQueues(s);
        }
    }

    /// <summary>Sets structure levels at a colony of the host or of a bot.</summary>
    public string SetLevels(string hostId, string? siteId, IReadOnlyDictionary<string, int>? levels)
    {
        RequireSandbox();
        var site = SiteOf(siteId);
        if (site.Colony is not { } c || (site.OwnerId != hostId && !IsBot(site.OwnerId))) throw new RuleException("not_yours", "Choose a colony of your own or of a bot.");
        if (levels is null || levels.Count == 0) throw new RuleException("bad_setting", "Choose a level to change.");
        foreach (var (k, n) in levels)
        {
            if (!Structure.All.Contains(k)) throw new RuleException("bad_structure", "There is no such structure.");
            if (n < 1 || n > B.MaxLevel) throw new RuleException("bad_setting", $"Levels run from 1 to {B.MaxLevel}.");
            if (n != c.Level(k) && c.Builds.Any(b => b.Structure == k)) throw new RuleException("being_built", $"{Label(k)} is in the construction queue at {site.Name}. Wait until it is finished.");
        }
        Retime([site], () => { foreach (var (k, n) in levels) c.Levels[k] = n; });
        RescanFor(site);
        Log("levels", $"The host set structure levels at {site.Name}.", site.OwnerId, site.Id);
        S.Version++;
        return $"{site.Name} is changed.";
    }
}
