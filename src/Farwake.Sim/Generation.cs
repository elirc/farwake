namespace Farwake.Sim;

public sealed record WorldOptions(string Name, ulong Seed, int Seats, int Rivals, bool Sandbox = false, bool RestWindows = true, long UtcMidnightOffsetMs = 0);

/// <summary>Builds a new world. The seed decides everything; it is the only randomness in the game.</summary>
public static class Generation
{
    private static readonly string[][] Names =
    [
        ["Tallow", "Brandt's Reach", "Kesh", "Ironmere", "Ossel", "Pyre Landing", "Quillon", "Sable Dock", "Vantry", "Umber",
         "Ashgarth", "Morrow", "Cindral", "Hearthwick", "Lode", "Garnet Steps", "Fennimore", "Tock", "Slagholm", "Emberly"],
        ["Loomgate", "Verrin", "Halfway", "Copperquay", "Istra", "Cinder Crossing", "Nettle", "Oriel", "Pallas Yard", "Wren's Berth",
         "Tarn", "Skerry", "Bellwether", "Marrowby", "Juno Weir", "Dunmarch", "Larkspur", "Thole", "Causeway", "Ravel"],
        ["Hush", "Farrow Light", "Zenna", "Coldharbour", "Night Ferry", "Little Orrery", "Anselm", "Driftless", "Yarrow", "Lastwater",
         "Gallowglass", "Pale Anchor", "Rime", "Solace", "Outer Kell", "Wick's End", "Tamsin", "Bleakwater", "Threnody", "Vesper Mole"],
    ];

    private static readonly string[] Common = ["vein", "seep", "slipways", "vaults", "lens", "bastion", "slingshot"];

    private sealed class Rng(ulong seed)
    {
        private ulong _s = seed;
        public int Next(int max)
        {
            _s += 0x9E3779B97F4A7C15UL;
            var z = _s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return (int)((z ^ (z >> 31)) % (ulong)max);
        }
        public int Between(int low, int high) => low + Next(high - low + 1);
    }

    /// <summary>
    /// Home berths alternate between the inner and outer rings and are spread evenly round the circle, leaving the whole middle ring
    /// as frontier. Each has an undeveloped outpost on its right-hand side and a lightly held settlement on its left (unless that is a
    /// neighbour's outpost).
    /// </summary>
    public static List<string> BerthsFor(int seats) =>
        [.. Enumerable.Range(0, seats).Select(j => j * Orbits.Slots / seats).Select(k => Orbits.SiteId(k % 2 == 0 ? 0 : 2, k))];

    public static WorldState Create(WorldOptions o)
    {
        if (o.Seats is < 1 or > 20 || o.Rivals < 0 || o.Rivals >= o.Seats + 1) throw new ArgumentOutOfRangeException(nameof(o));
        var rng = new Rng(o.Seed);
        var s = new WorldState
        {
            Name = o.Name, Seed = o.Seed, Sandbox = o.Sandbox, RestWindows = o.RestWindows, UtcMidnightOffsetMs = o.UtcMidnightOffsetMs,
            RingOffsets = [rng.Next(20), rng.Next(20), rng.Next(20)],
        };
        var berths = BerthsFor(o.Seats);
        var claims = berths.Select(b => Orbits.SiteId(Orbits.RingOf(b), (Orbits.IndexOf(b) + 1) % 20)).ToHashSet();
        var easy = berths.Select(b => Orbits.SiteId(Orbits.RingOf(b), (Orbits.IndexOf(b) + 19) % 20)).ToHashSet();
        var relays = Enumerable.Range(0, 3).Select(r => RelayFor(r, berths, rng)).ToHashSet();

        for (var ring = 0; ring < 3; ring++)
            for (var i = 0; i < Orbits.Slots; i++)
            {
                var id = Orbits.SiteId(ring, i);
                var site = new Site { Id = id, Name = Names[ring][i], Ring = ring, Index = i };
                s.Sites.Add(id, site);
                var trait = Common[rng.Next(Common.Length)];
                var roll = rng.Next(100);
                if (berths.Contains(id)) { site.Kind = SiteKind.Berth; site.Trait = "hearth"; }
                else if (relays.Contains(id)) { site.Kind = SiteKind.Settlement; site.Relay = true; site.Trait = "bastion"; Settle(s, site, rng, 3, 4, 22, 26); }
                else if (claims.Contains(id)) { site.Kind = SiteKind.Outpost; site.Trait = rng.Next(2) == 0 ? "vein" : "seep"; }
                else if (easy.Contains(id)) { site.Kind = SiteKind.Settlement; site.Trait = trait; Settle(s, site, rng, 1, 2, 2, 3); }
                else if (roll < 45) { site.Kind = SiteKind.Outpost; site.Trait = trait; }
                else { site.Kind = SiteKind.Settlement; site.Trait = trait; Settle(s, site, rng, 1, 3, ring == 1 ? 6 : 4, ring == 1 ? 14 : 9); }
            }

        var sim = new Simulation(s);
        sim.StartClockwork();
        for (var i = 0; i < o.Rivals; i++) sim.AddPlayer($"rival-{i + 1}", RivalNames[i % RivalNames.Length], rival: true);
        return s;
    }

    private static readonly string[] RivalNames = ["Magistrate Orlo", "The Quiet Fleet", "Dame Ysolde Kerr", "House Tamber", "Provost Ninefold", "The Gilt Company", "Warden Sook", "Captain Marl"];

    private static string RelayFor(int ring, List<string> berths, Rng rng)
    {
        var taken = berths.Where(b => Orbits.RingOf(b) == ring).Select(Orbits.IndexOf).ToList();
        int Gap(int i) => taken.Count == 0 ? 0 : taken.Min(t => Math.Min((i - t + 20) % 20, (t - i + 20) % 20));
        var best = Enumerable.Range(0, 20).Where(i => !taken.Contains(i)).GroupBy(Gap).MaxBy(g => g.Key)!.ToList();
        return Orbits.SiteId(ring, best[rng.Next(best.Count)]);
    }

    private static void Settle(WorldState s, Site site, Rng rng, int lowLevel, int highLevel, int lowGuard, int highGuard)
    {
        var c = NewColony(0);
        foreach (var k in Structure.All) c.Levels[k] = rng.Between(lowLevel, highLevel);
        c.Garrison[Ship.Interceptor] = rng.Between(lowGuard, highGuard);
        c.AlloyFx = Fx.Of(rng.Between(150, 500));
        c.PropellantFx = Fx.Of(rng.Between(100, 350));
        s.ShipsCreated[Ship.Interceptor] = s.ShipsCreated.GetValueOrDefault(Ship.Interceptor) + c.Garrison[Ship.Interceptor];
        site.Colony = c;
    }

    /// <summary>What an anchor founds on an empty outpost: level 1 of everything, so it can build and launch at once.</summary>
    internal static Colony NewColony(long now)
    {
        var c = new Colony { SettledMs = now, AcquiredMs = now };
        foreach (var k in Structure.All) c.Levels[k] = 1;
        return c;
    }
}

public sealed partial class Simulation
{
    internal void StartClockwork()
    {
        for (var r = 0; r < 3; r++) Schedule(EventKind.RingStep, (Orbits.Step(S, r, Now) + 1) * Orbits.PeriodMs(S, r), r.ToString());
    }

    public int FreeBerths => S.Sites.Values.Count(x => x.Kind == SiteKind.Berth);

    /// <summary>Seats a new player at the free berth farthest from anyone already playing.</summary>
    public Player AddPlayer(string id, string name, bool rival = false, int? restStartHour = null)
    {
        if (S.Players.ContainsKey(id)) throw new RuleException("already_joined", "You are already part of this world.");
        if (S.Players.Values.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) throw new RuleException("name_taken", "Another captain here already uses that call sign.");
        var free = S.Sites.Values.Where(x => x.Kind == SiteKind.Berth).ToList();
        if (free.Count == 0) throw new RuleException("world_full", "Every berth in this world is taken.");
        var homes = S.Players.Values.Select(p => S.Sites[p.HomeId].Index).ToList();
        int Room(Site x) => homes.Count == 0 ? 0 : homes.Min(h => Math.Min((h - x.Index + 20) % 20, (x.Index - h + 20) % 20));
        var home = free.OrderByDescending(Room).ThenBy(x => x.Id, StringComparer.Ordinal).First();
        var player = new Player
        {
            Id = id, Name = name, Rival = rival, Colour = S.Players.Count, RestStartHour = restStartHour, HomeId = home.Id, JoinedMs = Now, SeenMs = Now,
            ProtectedUntilMs = S.Sandbox ? 0 : Now + B.ProtectionHours * 3_600_000L,
        };
        S.Players.Add(id, player);
        FoundHome(home, player);
        if (rival) Schedule(EventKind.RivalThink, Now + B.RivalThinkMinutes * 60_000L, id);
        Log("join", $"{name} took the berth at {home.Name}.", id, home.Id);
        S.Version++;
        return player;
    }

    private void FoundHome(Site home, Player player)
    {
        var c = Generation.NewColony(Now);
        foreach (var (k, v) in B.Start.Levels) c.Levels[k] = v;
        AddShips(c.Garrison, B.Start.Ships);
        foreach (var (k, v) in B.Start.Ships) Count(S.ShipsCreated, k, v);
        c.AlloyFx = Fx.Of(B.Start.Alloy);
        c.PropellantFx = Fx.Of(B.Start.Propellant);
        home.Kind = SiteKind.Player;
        home.OwnerId = player.Id;
        home.Colony = c;
    }
}
