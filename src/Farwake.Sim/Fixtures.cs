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
        _ => throw new RuleException("no_such_fixture", "There is no such sandbox."),
    };
}

public sealed partial class Simulation
{
    /// <summary>A person takes over a named seat, colonies and all.</summary>
    public Player TakeSeat(string seatId, string name)
    {
        if (!S.Players.TryGetValue(seatId, out var p) || !p.Vacant) throw new RuleException("seat_taken", "That seat is not free.");
        if (S.Players.Values.Any(x => x != p && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) throw new RuleException("name_taken", "Another captain here already uses that call sign.");
        (p.Name, p.Vacant, p.SeenMs, p.GuideStep) = (name, false, Now, 0);
        S.Version++;
        return p;
    }
}
