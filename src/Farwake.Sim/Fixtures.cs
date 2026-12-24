namespace Farwake.Sim;

/// <summary>Hand-made starting positions. Each returns an ordinary WorldState; nothing after this point is special.</summary>
public static partial class Fixtures
{
    public const string SeatA = "seat-a", SeatB = "seat-b", SeatC = "seat-c";

    /// <summary>The worked match in CONTRACTS.md section 16. Ansa and Brel are allied; Corvane has two colonies.</summary>
    public static WorldState CinderCrossing()
    {
        var s = Generation.Create(new WorldOptions("Cinder Crossing", 7, 1, 0, Sandbox: true, RestWindows: false));
        s.RingOffsets = [0, 0, 0];
        Warp(s, 17_400_000);
        foreach (var site in s.Sites.Values.Where(x => x.Kind == SiteKind.Berth)) { site.Kind = SiteKind.Outpost; site.Trait = "vein"; }
        Seat(s, SeatA, "Ansa", "O06", new() { ["raider"] = 14, ["interceptor"] = 14, ["anchor"] = 1, ["scout"] = 2, ["hauler"] = 2 });
        Seat(s, SeatB, "Brel", "I01", new() { ["interceptor"] = 16, ["scout"] = 2, ["raider"] = 2 });
        Seat(s, SeatC, "Corvane", "M09", new() { ["raider"] = 14, ["interceptor"] = 8, ["scout"] = 2 });
        var frontier = Give(s, "M05", SeatC, new() { ["interceptor"] = 5 }, 2, 1200, 900);
        frontier.Colony!.Levels[Structure.Spire] = 1;
        frontier.Colony.Levels[Structure.Shipyard] = 3;
        frontier.Trait = "slipways";
        Ally(s, "Lantern Compact", "LMP", SeatA, SeatB);
        return s;
    }

    /// <summary>Moves the clock before play begins. Only valid on a world where nothing but the rings is scheduled.</summary>
    internal static void Warp(WorldState s, long nowMs)
    {
        s.NowMs = nowMs;
        s.Events.Clear();
        new Simulation(s).StartClockwork();
        foreach (var site in s.Sites.Values) if (site.Colony is { } c) { c.SettledMs = nowMs; c.AcquiredMs = nowMs; }
    }

    internal static Player Seat(WorldState s, string id, string name, string homeId, SortedDictionary<string, int> ships, bool rival = false)
    {
        var p = new Player { Id = id, Name = name, Colour = s.Players.Count, HomeId = homeId, JoinedMs = s.NowMs, SeenMs = s.NowMs, Vacant = !rival, Rival = rival, GuideStep = 99 };
        s.Players.Add(id, p);
        Give(s, homeId, id, ships, 4, 2500, 2000).Trait = "hearth";
        return p;
    }

    internal static Site Give(WorldState s, string siteId, string? playerId, SortedDictionary<string, int> ships, int level, int alloy, int propellant)
    {
        var site = s.Sites[siteId];
        if (site.Colony is { } old) foreach (var (k, n) in old.Garrison) s.ShipsCreated[k] -= n;
        site.Colony = Generation.NewColony(s.NowMs);
        foreach (var k in Structure.All) site.Colony.Levels[k] = level;
        site.Kind = playerId is null ? SiteKind.Settlement : SiteKind.Player;
        site.OwnerId = playerId;
        site.Relay = false;
        site.Colony.AlloyFx = Fx.Of(alloy);
        site.Colony.PropellantFx = Fx.Of(propellant);
        foreach (var (k, n) in ships) { site.Colony.Garrison[k] = n; s.ShipsCreated[k] = s.ShipsCreated.GetValueOrDefault(k) + n; }
        return site;
    }

    internal static void Ally(WorldState s, string name, string tag, params string[] players)
    {
        var a = new Alliance { Id = s.MakeId("A"), Name = name, Tag = tag };
        foreach (var p in players)
        {
            a.Members.Add(new AllianceMember { PlayerId = p, Role = a.Members.Count == 0 ? Role.Leader : Role.Member, JoinedMs = s.NowMs });
            s.Players[p].AllianceId = a.Id;
        }
        s.Alliances.Add(a.Id, a);
    }
}

public static partial class Fixtures
{
    /// <summary>Builds a fixture by name and says which seat its creator takes.</summary>
    public static (WorldState State, string CreatorSeat) Create(string name) => name switch
    {
        "cinder-crossing" => (CinderCrossing(), SeatA),
        "first-wake" => (FirstWake(), SeatA),
        "long-frontier" => (LongFrontier(), SeatA),
        "proving-ground" => (ProvingGround(), SeatA),
        _ => throw new RuleException("no_such_fixture", "There is no such sandbox."),
    };
}

public static partial class Fixtures
{
    /// <summary>An ordinary generated map with one settled captain and eleven free berths, for the host to fill with bots.</summary>
    public static WorldState ProvingGround()
    {
        var s = Generation.Create(new WorldOptions("Proving Ground", 41, 12, 0, Sandbox: true, RestWindows: false));
        var sim = new Simulation(s);
        sim.AddPlayer(SeatA, "Host");
        sim.Equip(SeatA, BotStrength.Settled);
        sim.VacateSeat(SeatA);
        return s;
    }

    /// <summary>
    /// The guided sandbox. The newcomer's home and the target lie two hops apart on the same ring, so no turn of the rings can part them; the
    /// rival's home is six hops beyond, so its relief takes an hour. It starts at 01:00. At 07:00 the middle ring turns and brings the home to
    /// a bridge, which puts Little Orrery one hop away instead of five. The rival is poor on purpose: a slow reader must not meet a stronger one.
    /// </summary>
    public static WorldState FirstWake()
    {
        var s = Generation.Create(new WorldOptions("First Wake", 11, 1, 0, Sandbox: true, RestWindows: false));
        s.RingOffsets = [0, 16, 0];
        Warp(s, 3_600_000);
        foreach (var site in s.Sites.Values.Where(x => x.Kind == SiteKind.Berth)) { site.Kind = SiteKind.Outpost; site.Trait = "vein"; }
        Seat(s, SeatA, "Ansa", "M05", new() { ["raider"] = 20, ["interceptor"] = 24, ["anchor"] = 2, ["scout"] = 3, ["hauler"] = 2 });
        Seat(s, SeatC, "Captain Marl", "M13", new() { ["raider"] = 11, ["scout"] = 1 }, rival: true);
        var den = s.Sites["M13"].Colony!;
        foreach (var k in Structure.All) den.Levels[k] = 1;
        (den.Levels[Structure.Shipyard], den.AlloyFx, den.PropellantFx) = (2, Fx.Of(150), Fx.Of(300));
        var target = Give(s, "M07", SeatC, new() { ["interceptor"] = 6 }, 1, 500, 350);
        target.Trait = "slipways";
        target.Colony!.Levels[Structure.Shipyard] = 2;
        Give(s, "O05", null, new() { ["interceptor"] = 3 }, 2, 700, 500).Trait = "seep";
        Relays(s, "I15", "M00", "O15");
        new Simulation(s).WakeRivals();
        return s;
    }

    /// <summary>Puts the three relays where the story wants them, held by independents as in an ordinary world. A generated one may lie under somebody's colony.</summary>
    private static void Relays(WorldState s, params string[] sites)
    {
        foreach (var site in s.Sites.Values) site.Relay = false;
        foreach (var id in sites)
        {
            var site = Give(s, id, null, new() { ["interceptor"] = 24 }, 3, 400, 300);
            (site.Relay, site.Trait) = (true, "bastion");
        }
    }

    /// <summary>A war already under way: one captain with an absent ally between three settled rivals. For testing the middle of a game, and for company.</summary>
    public static WorldState LongFrontier()
    {
        var s = Generation.Create(new WorldOptions("Long Frontier", 23, 1, 0, Sandbox: true, RestWindows: false));
        Warp(s, 12 * 3_600_000L);
        foreach (var site in s.Sites.Values.Where(x => x.Kind == SiteKind.Berth)) { site.Kind = SiteKind.Outpost; site.Trait = "seep"; }
        Realm(SeatA, "Ansa", false, "M05", "M06", "O05", "I04");
        Realm(SeatB, "Brel", false, "M01", "M02", "O01");
        Realm("rival-1", "Magistrate Orlo", true, "I10", "I11", "M10", "I09");
        Realm("rival-2", "Captain Marl", true, "O11", "O12", "M12", "O10");
        Realm("rival-3", "The Gilt Company", true, "M16", "M17", "O17", "I16");
        Relays(s, "I00", "M08", "O08");
        Ally(s, "Lantern Compact", "LMP", SeatA, SeatB);
        new Simulation(s).WakeRivals();
        return s;

        void Realm(string id, string name, bool rival, string home, params string[] others)
        {
            Seat(s, id, name, home, new() { ["raider"] = 16, ["interceptor"] = 18, ["anchor"] = 1, ["scout"] = 3, ["hauler"] = 2 }, rival);
            foreach (var o in others) Give(s, o, id, new() { ["interceptor"] = 9, ["raider"] = 2 }, 3, 1100, 800);
        }
    }
}

public sealed partial class Simulation
{
    /// <summary>Empties a seat. The captain's colonies, ships and alliance stay as they are for whoever takes it next.</summary>
    public void VacateSeat(string playerId)
    {
        if (!S.Players.TryGetValue(playerId, out var p) || p.Rival || p.Vacant) throw new RuleException("no_such_captain", "Nobody is in that seat.");
        p.HeldByPerson |= p.Bot is null;
        p.Vacant = true;
        if (p.Bot is { BuildSpeed: not 100 }) Retime(ColoniesOf(p.Id).ToList(), () => p.Bot = null); // whoever comes next builds like everybody else
        else p.Bot = null;
        Log("vacated", $"{p.Name}'s seat is empty.", p.Id);
        S.Version++;
    }

    /// <summary>A person takes over a named seat, colonies and all.</summary>
    public Player TakeSeat(string seatId, string name)
    {
        if (!S.Players.TryGetValue(seatId, out var p) || !p.Vacant) throw new RuleException("seat_taken", "That seat is not free.");
        if (S.Players.Values.Any(x => x != p && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) throw new RuleException("name_taken", "Another captain here already uses that call sign.");
        (p.Name, p.Vacant, p.Bot, p.SeenMs, p.GuideStep) = (name, false, null, Now, 0);
        S.Version++;
        return p;
    }
}
