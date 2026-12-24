using System.Text.Json;

namespace Farwake.Sim;

/// <summary>What a bot is mostly interested in. Idle is a captain who signed up and never came back.</summary>
public enum BotStyle { Balanced, Raider, Builder, Idle }
/// <summary>How developed a spawned bot's home is.</summary>
public enum BotStrength { Newcomer, Settled, Veteran }

/// <summary>How much a bot is to build of something. Off means never of its own accord; the host can still order it.</summary>
public enum Wish { Off, Low, Normal, High }

public sealed record BotNote(long AtMs, string Text);
public sealed record BotSpec(string? Name = null, BotStyle Style = BotStyle.Balanced, int EveryMinutes = 10, BotStrength Strength = BotStrength.Newcomer, bool Social = true, string? SeatId = null);

/// <summary>Set on a player whose seat is played by a program that stands in for a person. Sandboxes only.</summary>
public sealed class BotPlan
{
    public BotStyle Style { get; set; }
    public BotStrength Strength { get; set; }
    /// <summary>Off while the host gives this bot's orders.</summary>
    public bool Autopilot { get; set; } = true;
    /// <summary>Accepts invitations, answers calls for help and raises its own.</summary>
    public bool Social { get; set; } = true;
    /// <summary>World minutes between looks at the game.</summary>
    public int EveryMinutes { get; set; } = 10;
    /// <summary>How fast its structures and ships are finished, in percent of everybody else's.</summary>
    public int BuildSpeed { get; set; } = 100;
    /// <summary>Structures and ships it wants more, less or not at all. What is not named is left to its own judgement.</summary>
    public SortedDictionary<string, Wish> Wishes { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Its last few orders, newest last, for the host.</summary>
    public List<BotNote> Recent { get; set; } = [];
}

public sealed record BotView(string Id, string Name, string HomeId, BotStyle Style, BotStrength Strength, bool Autopilot, bool Social, int EveryMinutes, int BuildSpeed, IReadOnlyDictionary<string, Wish> Wishes, string? AllianceTag, bool Invited,
    int Colonies, IReadOnlyDictionary<string, int> Ships, int FleetsOut, int Occupying, long? NextLookMs, IReadOnlyList<BotNote> Recent);

/// <summary>
/// Stand-ins for people, for trying a world out alone. To the rules a bot is an ordinary captain: it has a seat, is invited, attacked and protected like one, and acts only
/// through Execute. What sets it apart is that its host may play it, equip it and send it away. None of this exists outside a sandbox.
/// </summary>
public sealed partial class Simulation
{
    public const int MaxCaptains = 20, MinEveryMinutes = 5, MaxEveryMinutes = 1440, MaxGrant = 500, KeepNotes = 12;

    private static readonly string[] BotNames =
    [
        "Tamsin Reed", "Joss Okafor", "Mirela", "Dav Pell", "Odile", "Captain Biscuit", "Kestrel", "Ravi S.", "Nan Harrow", "Lumen", "Petra Voss", "Old Tom", "Yuki", "Sable Finch",
        "Grim Otter", "Ines", "Wick", "Marguerite", "Bo Lindqvist", "Hex", "Aunt Vee", "Corin", "Zed Marlow", "Pilar",
    ];

    private void RequireSandbox()
    {
        if (!S.Sandbox) throw new RuleException("not_a_sandbox", "Bots and other test controls exist only in sandboxes.");
    }

    public bool IsBot(string? playerId) => playerId is not null && S.Players.TryGetValue(playerId, out var p) && p.Bot is not null;
    private Player RequireBot(string? playerId) => IsBot(playerId) ? S.Players[playerId!] : throw new RuleException("not_a_bot", "That captain is not a bot.");

    // ---- Coming and going ----

    /// <summary>Puts a bot in a vacant seat, at a free berth, or, when a hand-made sandbox has no berths left, at the outpost farthest from everybody.</summary>
    public Player SpawnBot(BotSpec spec, string? id = null)
    {
        RequireSandbox();
        CheckPlan(spec.Style, spec.EveryMinutes);
        if (!Enum.IsDefined(spec.Strength)) throw new RuleException("bad_bot", "There is no such starting strength.");
        Player p;
        if (spec.SeatId is { } seat)
        {
            var name = S.Players.GetValueOrDefault(seat)?.Name ?? "";
            // Worlds saved before the mark existed show it by the seat having been used after it was made.
            var held = S.Players.TryGetValue(seat, out var was) && (was.HeldByPerson || was.SeenMs != was.JoinedMs);
            p = TakeSeat(seat, spec.Name ?? name);
            if (held)
            {
                if (p.AllianceId is not null) LeaveAlliance(p);
                p.Intel.Clear();
                p.HeldByPerson = false;
            }
        }
        else
        {
            if (S.Players.Count >= MaxCaptains) throw new RuleException("world_full", $"A world holds {MaxCaptains} captains. Put a bot in an empty seat instead.");
            if (FreeBerths == 0) OpenBerth();
            var name = spec.Name ?? BotNames.Concat(Enumerable.Range(2, MaxCaptains).Select(n => $"Deckhand {n}")).First(n => S.Players.Values.All(x => !string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase)));
            p = AddPlayer(id ?? S.MakeId("bot-"), name);
            Equip(p.Id, spec.Strength);
        }
        (p.GuideStep, p.SeenMs) = (99, p.JoinedMs);
        p.Bot = new BotPlan { Style = spec.Style, Strength = spec.Strength, EveryMinutes = spec.EveryMinutes, Social = spec.Social };
        // The first look comes soon, and not at the same moment for a whole crowd.
        PlanLook(p, 1 + S.Players.Values.Count(x => x.Bot is not null) % 5);
        Log("bot", $"{p.Name} is played by a bot.", p.Id, p.HomeId);
        S.Version++;
        return p;
    }

    private void OpenBerth()
    {
        var homes = S.Players.Values.Select(p => S.Sites[p.HomeId]).ToList();
        int Room(Site x) => homes.Count == 0 ? 0 : homes.Min(h => Math.Min((h.Index - x.Index + 20) % 20, (x.Index - h.Index + 20) % 20) + 3 * Math.Abs(h.Ring - x.Ring));
        var site = S.Sites.Values.Where(x => x is { Kind: SiteKind.Outpost, OwnerId: null, Colony: null, Occupation: null, Relay: false } && S.Fleets.Values.All(f => f.TargetId != x.Id))
            .OrderByDescending(Room).ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault() ?? throw new RuleException("world_full", "No empty outpost is left to settle a bot at.");
        (site.Kind, site.Trait) = (SiteKind.Berth, "hearth");
    }

    /// <summary>Brings a captain's home up to a chosen strength. The new ships are counted as created, so the books still balance.</summary>
    public void Equip(string playerId, BotStrength strength)
    {
        RequireSandbox();
        if (strength == BotStrength.Newcomer) return;
        var home = S.Sites[S.Players[playerId].HomeId];
        var c = home.Colony!;
        Settle(home);
        var veteran = strength == BotStrength.Veteran;
        foreach (var k in Structure.All) c.Levels[k] = Math.Max(c.Level(k), Math.Min(B.MaxLevel, veteran ? k == Structure.Spire ? 6 : 8 : k == Structure.Spire ? 3 : 4));
        var fleet = veteran ? new[] { (Ship.Raider, 30), (Ship.Interceptor, 36), (Ship.Anchor, 2), (Ship.Scout, 4), (Ship.Hauler, 4) }
            : [(Ship.Raider, 14), (Ship.Interceptor, 16), (Ship.Anchor, 1), (Ship.Scout, 3), (Ship.Hauler, 2)];
        foreach (var (ship, n) in fleet) AddNew(home, ship, Math.Max(0, n - c.Garrison.GetValueOrDefault(ship)));
        var half = Fx.Of(Cap(home) / 2);
        (c.AlloyFx, c.PropellantFx) = (Math.Max(c.AlloyFx, half), Math.Max(c.PropellantFx, half));
    }

    private void AddNew(Site site, string ship, int n)
    {
        if (n == 0) return;
        AddShips(site.Colony!.Garrison, ship, n);
        Count(S.ShipsCreated, ship, n);
    }

    /// <summary>Seats everybody from an earlier state in this restored one, people first: in the same seat where it exists, otherwise at a berth of their own.</summary>
    public void BringBack(WorldState from)
    {
        RequireSandbox();
        // The host's numbers are settings, not part of the position, so they stay.
        if (from.Tuning is { } t) { Tune(t); S.RulesRevision = from.RulesRevision + 1; }
        // Seats change names with their captains, and a newcomer may bear the name another seat began with. The earlier names were all different, so they are taken over together.
        foreach (var p in S.Players.Values) if (from.Players.TryGetValue(p.Id, out var then)) p.Name = then.Name;
        foreach (var old in from.Players.Values.Where(p => !p.Rival && !p.Vacant).OrderBy(p => p.Bot is not null).ThenBy(p => p.JoinedMs).ThenBy(p => p.Id, IdOrder.Instance))
        {
            var seat = S.Players.ContainsKey(old.Id) ? old.Id : null;
            if (old.Bot is { } plan)
            {
                var bot = SpawnBot(new BotSpec(old.Name, plan.Style, plan.EveryMinutes, plan.Strength, plan.Social, seat), old.Id).Bot!;
                (bot.Autopilot, bot.Wishes) = (plan.Autopilot, new(plan.Wishes, StringComparer.Ordinal));
                if (plan.BuildSpeed != 100) Retime(ColoniesOf(old.Id).ToList(), () => bot.BuildSpeed = plan.BuildSpeed);
                continue;
            }
            if (seat is not null) { TakeSeat(seat, old.Name); continue; }
            if (FreeBerths == 0) OpenBerth();
            AddPlayer(old.Id, old.Name);
        }
    }

    // ---- The host's controls ----

    private static void CheckPlan(BotStyle style, int everyMinutes)
    {
        if (!Enum.IsDefined(style)) throw new RuleException("bad_bot", "There is no such way to play.");
        if (everyMinutes is < MinEveryMinutes or > MaxEveryMinutes) throw new RuleException("bad_bot", $"A bot looks at the game every {MinEveryMinutes} to {MaxEveryMinutes} minutes.");
    }

    public void SetBot(string playerId, BotStyle? style, int? everyMinutes, bool? autopilot, bool? social, int? buildSpeed = null, IReadOnlyDictionary<string, Wish>? wishes = null)
    {
        RequireSandbox();
        var p = RequireBot(playerId);
        var plan = p.Bot!;
        CheckPlan(style ?? plan.Style, everyMinutes ?? plan.EveryMinutes);
        if (buildSpeed is < 10 or > 10_000) throw new RuleException("bad_bot", "A bot builds at 10 to 10000 percent of normal speed.");
        foreach (var (k, w) in wishes ?? new Dictionary<string, Wish>())
            if (!Enum.IsDefined(w) || !(Structure.All.Contains(k) || B.Ships.ContainsKey(k))) throw new RuleException("bad_bot", "Bots do not know how to build that.");
        if (buildSpeed is { } speed && speed != plan.BuildSpeed) Retime(ColoniesOf(p.Id).ToList(), () => plan.BuildSpeed = speed);
        // Only what is named changes, so a wish for every bot leaves each one's other wishes alone.
        foreach (var (k, w) in wishes ?? new Dictionary<string, Wish>()) if (w == Wish.Normal) plan.Wishes.Remove(k); else plan.Wishes[k] = w;
        var sooner = (everyMinutes ?? plan.EveryMinutes) != plan.EveryMinutes || (autopilot == true && !plan.Autopilot);
        (plan.Style, plan.EveryMinutes, plan.Autopilot, plan.Social) = (style ?? plan.Style, everyMinutes ?? plan.EveryMinutes, autopilot ?? plan.Autopilot, social ?? plan.Social);
        if (sooner) PlanLook(p, 1);
        S.Version++;
    }

    private void PlanLook(Player p, int minutes)
    {
        S.Events.RemoveAll(e => e.Kind == EventKind.RivalThink && e.Ref == p.Id);
        Schedule(EventKind.RivalThink, Now + minutes * 60_000L, p.Id);
    }

    /// <summary>One quick order for a bot. It picks the port and the ships; every rule still applies.</summary>
    public string DirectBot(string playerId, string? act, string? siteId, string? text, int count = 1)
    {
        RequireSandbox();
        var me = RequireBot(playerId);
        CommandResult Do(string type, object payload)
        {
            var r = Execute(me.Id, type, JsonSerializer.SerializeToElement(payload, SimJson.Options));
            if (!r.Ok) throw new RuleException(r.Code, r.Message);
            Remember(me, r.Message);
            return r;
        }
        switch (act)
        {
            case "scout": return Send(me, siteId, Mission.Scout, Side.Owner, Do);
            case "raid": return Send(me, siteId, Mission.Raid, Side.Owner, Do);
            case "conquest": return Send(me, siteId, Mission.Conquest, Side.Owner, Do);
            case "defend": return Send(me, siteId, Mission.Reinforce, SiteOf(siteId).Occupation is { } o && Friendly(o.OccupierId, me.Id) ? Side.Occupier : Side.Owner, Do);
            case "recall":
                var back = 0;
                RuleException? refused = null;
                foreach (var f in S.Fleets.Values.Where(f => f.OwnerId == me.Id && f.State is not (FleetState.Returning or FleetState.Adrift)).ToList())
                    try { Do("fleet.recall", new { fleetId = f.Id }); back++; } catch (RuleException e) { refused = e; }
                return back > 0 ? $"{me.Name} called {back} {(back == 1 ? "fleet" : "fleets")} home." : throw refused ?? new RuleException("nothing_out", $"{me.Name} has no fleet to call home.");
            case "build": return $"{me.Name}: " + Do("build.enqueue", new { siteId, structure = text }).Message;
            case "ships": return $"{me.Name}: " + Do("ship.enqueue", new { siteId, ship = text, count }).Message;
            case "sos": return Do("sos.raise", new { siteId, note = text }).Message;
            case "say": return Do("alliance.say", new { text }).Message;
            case "look":
                var before = _remembered;
                Turn(me);
                var made = _remembered - before;
                S.Version++;
                return made == 0 ? $"{me.Name} looked around and gave no orders." : $"{me.Name} gave {made} {(made == 1 ? "order" : "orders")}.";
            case "leave": return Do("alliance.leave", new { }).Message;
            default: throw new RuleException("bad_action", "Bots do not know that order.");
        }
    }

    /// <summary>The same order for every bot. Those that cannot obey are named; it only fails when none could.</summary>
    public string DirectAllBots(string? act, string? siteId, string? text)
    {
        RequireSandbox();
        var bots = S.Players.Values.Where(p => p.Bot is not null).Select(p => p.Id).ToList();
        if (bots.Count == 0) throw new RuleException("no_bots", "There are no bots here yet.");
        var did = 0;
        RuleException? refused = null;
        foreach (var id in bots) try { DirectBot(id, act, siteId, text); did++; } catch (RuleException e) { refused ??= e; }
        return did == 0 ? throw refused! : did == bots.Count ? $"All {did} bots did it." : $"{did} of {bots.Count} bots did it. Refused: {refused!.Message}";
    }

    private string Send(Player me, string? siteId, Mission mission, Side side, Func<string, object, CommandResult> order)
    {
        var target = SiteOf(siteId);
        var hops = Orbits.Distances(S, target.Id, Now);
        RuleException? refused = null;
        foreach (var from in ColoniesOf(me.Id).Where(s => s.Id != target.Id && s.Occupation is null).OrderBy(s => hops[s.Id]).ThenBy(s => s.Id, StringComparer.Ordinal))
        {
            var port = from.Colony!.Garrison;
            int Have(string ship) => port.GetValueOrDefault(ship);
            var ships = new Dictionary<string, int>();
            void Take(string ship, int n) { if (n > 0) ships[ship] = n; }
            switch (mission)
            {
                case Mission.Scout: Take(Ship.Scout, Math.Min(1, Have(Ship.Scout))); break;
                case Mission.Raid: Take(Ship.Raider, Have(Ship.Raider)); break;
                // Half the interceptors stay to guard the port, unless it is an empty place that needs none.
                case Mission.Conquest: Take(Ship.Anchor, Math.Min(1, Have(Ship.Anchor))); Take(Ship.Raider, target.Colony is null ? 0 : Have(Ship.Raider)); Take(Ship.Interceptor, target.Colony is null ? Math.Min(2, Have(Ship.Interceptor)) : Have(Ship.Interceptor) / 2); break;
                default: Take(Ship.Raider, Have(Ship.Raider)); Take(Ship.Interceptor, Have(Ship.Interceptor)); break;
            }
            if (ships.Count == 0 || (mission == Mission.Conquest && !ships.ContainsKey(Ship.Anchor))) continue;
            try { return $"{me.Name}: " + order("fleet.launch", new { originId = from.Id, targetId = target.Id, mission, side, ships, laneKey = Orbits.LaneKey(S, Now) }).Message; }
            catch (RuleException e) { refused ??= e; }
        }
        throw refused ?? new RuleException("no_ships", $"{me.Name} has no {mission switch { Mission.Scout => "scout", Mission.Raid => "raiders", Mission.Conquest => "anchor", _ => "warships" }} in any port that can launch.");
    }

    /// <summary>Invites a bot into the host's own alliance and answers for it.</summary>
    public string AllyBot(string hostId, string playerId)
    {
        RequireSandbox();
        var bot = RequireBot(playerId);
        var host = S.Players[hostId];
        if (host.AllianceId is not { } id) throw new RuleException("no_alliance", "Found an alliance first, in the Alliance panel. Then your bots can join it.");
        if (!S.Alliances[id].Invites.Any(i => i.PlayerId == bot.Id)) Must(hostId, "alliance.invite", new { playerId = bot.Id });
        var said = Must(bot.Id, "alliance.accept", new { allianceId = id });
        Remember(bot, said);
        return $"{bot.Name} joined {S.Alliances[id].Name}.";
    }

    private string Must(string playerId, string type, object payload)
    {
        var r = Execute(playerId, type, JsonSerializer.SerializeToElement(payload, SimJson.Options));
        return r.Ok ? r.Message : throw new RuleException(r.Code, r.Message);
    }

    /// <summary>Gives ships and stock to a colony of a bot or of the host. Never to another person's: a gift would tell the host what is there.</summary>
    public string Grant(string hostId, string? siteId, IReadOnlyDictionary<string, int>? ships, int alloy, int propellant)
    {
        RequireSandbox();
        var site = SiteOf(siteId);
        if (site.Colony is not { } c || (site.OwnerId != hostId && !IsBot(site.OwnerId))) throw new RuleException("not_yours", "Choose a colony of your own or of a bot.");
        if (site.Occupation is not null) throw new RuleException("occupied", $"{site.Name} is occupied. Nothing can be landed there.");
        var wanted = (ships ?? new Dictionary<string, int>()).Where(x => x.Value != 0).ToList();
        if (wanted.Any(x => !B.Ships.ContainsKey(x.Key) || x.Value is < 0 or > MaxGrant)) throw new RuleException("bad_grant", $"Give 0 to {MaxGrant} of each ship.");
        if (alloy is < 0 or > 1_000_000 || propellant is < 0 or > 1_000_000) throw new RuleException("bad_grant", "That is not an amount of stock.");
        if (wanted.Count == 0 && alloy == 0 && propellant == 0) throw new RuleException("bad_grant", "Choose what to give.");
        Settle(site);
        var cap = Fx.Of(Cap(site));
        (c.AlloyFx, c.PropellantFx) = (Math.Min(cap, c.AlloyFx + Fx.Of(alloy)), Math.Min(cap, c.PropellantFx + Fx.Of(propellant)));
        foreach (var (ship, n) in wanted) AddNew(site, ship, n);
        Log("grant", $"The host gave {site.Name} {(wanted.Count > 0 ? Describe(new SortedDictionary<string, int>(wanted.ToDictionary(), StringComparer.Ordinal)) : "stock")}.", site.OwnerId, site.Id);
        S.Version++;
        return $"Delivered to {site.Name}. Stock above its depot's capacity was left out.";
    }

    public IReadOnlyList<BotView> Bots() =>
    [
        .. S.Players.Values.Where(p => p.Bot is not null).OrderBy(p => p.JoinedMs).ThenBy(p => p.Id, IdOrder.Instance).Select(p =>
        {
            var ships = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var fleets = S.Fleets.Values.Where(f => f.OwnerId == p.Id).ToList();
            foreach (var s in ColoniesOf(p.Id)) AddShips(ships, s.Colony!.Garrison);
            foreach (var f in fleets) AddShips(ships, f.Ships);
            return new BotView(p.Id, p.Name, p.HomeId, p.Bot!.Style, p.Bot.Strength, p.Bot.Autopilot, p.Bot.Social, p.Bot.EveryMinutes, p.Bot.BuildSpeed, p.Bot.Wishes, p.AllianceId is { } a ? S.Alliances[a].Tag : null,
                S.Alliances.Values.Any(x => x.Invites.Any(i => i.PlayerId == p.Id)), ColoniesOf(p.Id).Count(), ships, fleets.Count, S.Sites.Values.Count(s => s.Occupation?.OccupierId == p.Id),
                p.Bot.Autopilot ? S.Events.Where(e => e.Kind == EventKind.RivalThink && e.Ref == p.Id).Min(e => (long?)e.DueMs) : null, p.Bot.Recent);
        }),
    ];

    /// <summary>Bot orders since this simulation was loaded. Only for telling the host how many a turn gave.</summary>
    private int _remembered;

    private void Remember(Player p, string text)
    {
        if (p.Bot is not { } plan) return;
        _remembered++;
        plan.Recent.Add(new BotNote(Now, text));
        if (plan.Recent.Count > KeepNotes) plan.Recent.RemoveRange(0, plan.Recent.Count - KeepNotes);
    }
}
