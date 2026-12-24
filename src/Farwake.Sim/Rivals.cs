using System.Text.Json;

namespace Farwake.Sim;

/// <summary>How a server-run captain likes to play. Enough to be told apart after an evening, and to be planned against.</summary>
public enum Temperament { Patient, Raider, Hoarder }

/// <param name="War">Percent of the time a colony arms first and builds second.</param>
/// <param name="NeutralMargin">Strike wanted against an independent garrison, in percent of its guard.</param>
/// <param name="PlayerMargin">The same against a captain, on top of an allowance for the age of the photograph.</param>
/// <param name="ReliefPermille">Strike against occupiers' guard at which relief is worth launching.</param>
/// <param name="GuardBase">Garrison guard wanted at every colony, plus <paramref name="GuardPerLevel"/> for each level of its mine.</param>
/// <param name="Raids">Percent of thinks on which a raid is considered.</param>
internal sealed record Habits(int War, int NeutralMargin, int PlayerMargin, int ReliefPermille, int GuardBase, int GuardPerLevel, int Raids, int RaiderShare)
{
    public static Habits Of(Temperament t) => t switch
    {
        Temperament.Raider => new(60, 145, 160, 600, 30, 14, 45, 80),
        Temperament.Hoarder => new(35, 170, 220, 1050, 60, 28, 8, 55),
        _ => new(45, 160, 180, 1050, 45, 20, 15, 65),
    };
}

public sealed partial class Simulation
{
    private void OnRivalThink(ScheduledEvent ev)
    {
        // First of all the next one, so that whatever goes wrong below, the world and this rival both carry on.
        if (!S.Players.TryGetValue(ev.Ref, out var me) || (!me.Rival && me.Bot is null)) return; // a bot's seat was given up
        Schedule(EventKind.RivalThink, Now + (me.Bot?.EveryMinutes ?? B.RivalThinkMinutes) * 60_000L, ev.Ref);
        if (me.Vacant || me.Bot is { Autopilot: false }) return;
        try { Turn(me); }
        catch (Exception e) { Log("rival-error", $"{me.Name} lost the thread: {e.GetType().Name}, {e.Message}", me.Id); }
    }

    private void Turn(Player me)
    {
        if (me.Bot?.Style == BotStyle.Idle) return;
        if (me.Bot is { Social: true } && (me.AllianceId is not null || S.Alliances.Values.Any(a => a.Invites.Any(i => i.PlayerId == me.Id)))) new RivalMind(this, me).Mix();
        new RivalMind(this, me).Think(); // a fresh look, because an answered call has changed its fleets
    }

    /// <summary>Gives every server-run captain a first turn. For fixtures, whose clock is rewound after seating.</summary>
    internal void WakeRivals()
    {
        foreach (var p in S.Players.Values.Where(p => p.Rival && !S.Events.Any(e => e.Kind == EventKind.RivalThink && e.Ref == p.Id)))
            Schedule(EventKind.RivalThink, Now + B.RivalThinkMinutes * 60_000L, p.Id);
    }

    public static Temperament TemperamentOf(string name) => name switch
    {
        "The Quiet Fleet" or "Dame Ysolde Kerr" or "Captain Marl" => Temperament.Raider,
        "House Tamber" or "The Gilt Company" => Temperament.Hoarder,
        "Magistrate Orlo" or "Provost Ninefold" or "Warden Sook" => Temperament.Patient,
        _ => (Temperament)(RivalMind.Hash(name) % 3),
    };

    /// <summary>
    /// One turn of one server-run captain. It reads only what the same seat would be shown in a browser: public facts about every site, its own
    /// colonies and fleets, detected threats, forces at orbits it is part of, and its own dated photographs. It acts only through Execute, so every
    /// rule that binds a person binds it. Everything it reads about others goes through the members under "What it can see".
    /// </summary>
    private sealed class RivalMind
    {
        private const long Minute = 60_000, Hour = 60 * Minute;
        /// <summary>Raiders kept back from raids so that a second colony can be relieved.</summary>
        private const int ReliefReserve = 10;
        private const int SmallRealm = 2;
        /// <summary>Rivals leave the third relay alone for this long, so that a world of people is not over before they have found each other.</summary>
        private const long NoVictoryBefore = 14 * 24 * Hour;

        private readonly Simulation sim;
        private readonly Player me;
        private readonly Habits habit;
        private readonly Balance b;
        private readonly List<Site> mine, open;
        private readonly List<Fleet> fleets;
        private readonly List<ThreatView> threats;
        private readonly Site? arsenal, spireSite;
        private readonly Dictionary<string, Dictionary<string, int>> hops = new(StringComparer.Ordinal);
        /// <summary>Colonies per captain, as the World panel lists them.</summary>
        private readonly Dictionary<string, int> realm = new(StringComparer.Ordinal);
        private readonly HashSet<string> aimed;
        /// <summary>Relays held or being taken.</summary>
        private readonly int relays;
        /// <summary>Moorings still free across the realm.</summary>
        private int berths;
        private readonly Dictionary<string, bool> crowded = new(StringComparer.Ordinal);

        public RivalMind(Simulation sim, Player me)
        {
            (this.sim, this.me, b) = (sim, me, sim.B);
            habit = Habits.Of(me.Bot?.Style switch { null => TemperamentOf(me.Name), BotStyle.Raider => Temperament.Raider, BotStyle.Builder => Temperament.Hoarder, _ => Temperament.Patient });
            mine = [.. sim.ColoniesOf(me.Id)];
            open = [.. mine.Where(s => s.Occupation is null)];
            fleets = [.. sim.S.Fleets.Values.Where(f => f.OwnerId == me.Id)];
            threats = sim.Threats(me);
            aimed = [.. fleets.Where(f => f.State is not FleetState.Returning && f.Mission is Mission.Raid or Mission.Conquest).Select(f => f.TargetId)];
            relays = sim.S.Sites.Values.Count(s => s.Relay && (IsMine(s) || aimed.Contains(s.Id)));
            foreach (var s in sim.S.Sites.Values) if (s.OwnerId is { } o) realm[o] = realm.GetValueOrDefault(o) + 1;
            arsenal = open.OrderByDescending(s => s.Colony!.Level(Structure.Shipyard) * 3 + s.Colony.Level(Structure.Mine) + (s.Id == me.HomeId ? 2 : 0)).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
            spireSite = CheapestSpire();
            berths = sim.Moorings(me.Id) - sim.MooringsUsed(me.Id);
        }

        /// <summary>Where the next step of command capacity is cheapest.</summary>
        private Site? CheapestSpire() => sim.CommandCapacity(me.Id) - sim.CommandUsed(me.Id) > 1 || mine.Any(s => s.Colony!.Builds.Any(x => x.Structure == Structure.Spire)) ? null
            : open.Where(s => s.Colony!.Level(Structure.Mine) >= 3 && s.Colony.Level(Structure.Spire) < b.MaxLevel).OrderBy(s => s.Colony!.Level(Structure.Spire)).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();

        public void Think()
        {
            Relieve();
            Defend();
            foreach (var site in open)
            {
                Build(site);
                // Once is enough for a yard that works at everybody's pace. A faster one is given work until the next look.
                for (var n = -1; site.Colony!.Yard.Count > n && (n < 0 || Depth > 2);) { n = site.Colony.Yard.Count; Arm(site); }
            }
            if (arsenal is null) return;
            Scout();
            Expand();
            Raid();
            Muster();
        }

        // ---- What it can see ----

        private long Now => sim.Now;
        /// <summary>A warfleet's time for one hop.</summary>
        private long HopMs => Math.Max(b.Ships[Ship.Raider].MinutesPerHop, b.Ships[Ship.Interceptor].MinutesPerHop) * Minute;
        private bool IsMine(Site s) => s.OwnerId == me.Id;
        private Intel? Photo(Site s, long maxAge) => me.Intel.TryGetValue(s.Id, out var i) && Now - i.AtMs <= maxAge && i.OwnerId == s.OwnerId ? i : null;

        /// <summary>A target the rules and good manners allow. Ownership, protection, occupation and last colonies are public.</summary>
        private bool FairGame(Site s, bool conquest)
        {
            if (IsMine(s) || s.Kind == SiteKind.Berth || s.Occupation is not null || aimed.Contains(s.Id)) return false;
            if (s.Relay && (me.ProtectedUntilMs > Now || (Now < NoVictoryBefore && relays >= 2))) return false;
            if (s.OwnerId is not { } o) return true;
            if (sim.Friendly(me.Id, o) || sim.AtTruce(me.Id, o)) return false;
            // A bot stands in for a person, and people do not hold back. Only the rules protect others from it.
            if (me.Bot is not null) return me.ProtectedUntilMs <= Now && sim.S.Players[o].ProtectedUntilMs <= Now && (!conquest || (!sim.IsLastColony(s) && sim.WithdrewUntil(s, me.Id) is null && !(s.Colony?.GraceUntilMs > Now)));
            // A captain down to one colony is left alone to recover, and a person with two keeps them.
            if (me.ProtectedUntilMs > Now || sim.S.Players[o].ProtectedUntilMs > Now || realm[o] <= 1 || Crowded(o)) return false;
            return !conquest || (!sim.IsLastColony(s) && sim.WithdrewUntil(s, me.Id) is null && (sim.S.Players[o].Rival || realm[o] > SmallRealm));
        }

        /// <summary>
        /// Rivals never gang up on a person: one at a time, and at most two fleets. This looks at other rivals' orders, which is restraint and
        /// not intelligence: it can only ever stop an attack.
        /// </summary>
        private bool Crowded(string victim)
        {
            if (me.Bot is not null || sim.S.Players[victim].Rival) return false;
            return crowded.TryGetValue(victim, out var known) ? known : crowded[victim] = CountHostile(victim);
        }

        private bool CountHostile(string victim)
        {
            var own = 0;
            foreach (var f in sim.S.Fleets.Values)
            {
                if (f.State is not (FleetState.Outbound or FleetState.Occupying) || f.Mission is not (Mission.Raid or Mission.Conquest or Mission.Scout)) continue;
                if (sim.S.Sites[f.TargetId].OwnerId != victim || !sim.S.Players[f.OwnerId].Rival) continue;
                if (f.OwnerId != me.Id || ++own >= 2) return true;
            }
            return false;
        }

        // ---- Its own affairs ----

        private int Hops(Site from, Site to)
        {
            if (!hops.TryGetValue(from.Id, out var d)) hops[from.Id] = d = Orbits.Distances(sim.S, from.Id, Now);
            return d[to.Id];
        }
        private static int Have(Site s, string ship) => s.Colony!.Garrison.GetValueOrDefault(ship);
        private static int Queued(Site s, string ship) => s.Colony!.Yard.Where(y => y.Ship == ship).Sum(y => y.Count);
        private int Everywhere(string ship) => mine.Sum(s => Have(s, ship) + Queued(s, ship)) + fleets.Sum(f => f.Ships.GetValueOrDefault(ship));
        private int GuardOf(Site s) => (sim.GuardOf(s.Colony!.Garrison) + sim.SupportAt(s).Sum(f => sim.GuardOf(f.Ships))) * (100 + sim.GuardPercent(s)) / 100;
        private int GuardGoal(Site s) => habit.GuardBase + habit.GuardPerLevel * s.Colony!.Level(Structure.Mine);
        /// <summary>Interceptors beyond what the garrison should keep.</summary>
        private int SpareInterceptors(Site s) =>
            Math.Clamp((GuardOf(s) - GuardGoal(s)) * 100 / (b.Ships[Ship.Interceptor].Guard * (100 + sim.GuardPercent(s))), 0, Have(s, Ship.Interceptor));
        private (int Alloy, int Propellant) Stock(Site s) { var (a, p) = sim.StockAt(s, Now); return (Fx.Floor(a), Fx.Floor(p)); }

        internal static uint Hash(string text)
        {
            var h = 2166136261;
            foreach (var c in text) h = (h ^ c) * 16777619;
            h ^= h >> 15; h *= 0x85ebca6b; h ^= h >> 13;
            return h;
        }
        /// <summary>The only thing resembling chance: a hash of the seed, the captain, the question and the period.</summary>
        private int Roll(string question, int sides, long every) => (int)(Hash($"{sim.S.Seed}/{me.Id}/{question}/{Now / every}") % (uint)sides);

        private bool Order(string type, object payload)
        {
            var r = sim.Execute(me.Id, type, JsonSerializer.SerializeToElement(payload, SimJson.Options));
            if (r.Ok) sim.Remember(me, r.Message);
            return r.Ok;
        }
        private bool Launch(Site from, Site to, Mission mission, Dictionary<string, int> ships, Side side = Side.Owner)
        {
            // Asked first because a refusal is an exception and costs far more time than an answer.
            var perHop = ships.Sum(x => b.Ships[x.Key].FuelPerHop * x.Value) * (100 + sim.TraitOf(from).FuelPercent) / 100;
            if (Stock(from).Propellant * 100L < (long)perHop * Hops(from, to) * (100 + b.FuelPercentPerExtraColony * Math.Max(0, mine.Count - b.FreeColonies))) return false;
            if (!Order("fleet.launch", new { originId = from.Id, targetId = to.Id, mission, side, ships, laneKey = Orbits.LaneKey(sim.S, Now) })) return false;
            aimed.Add(to.Id);
            crowded.Clear();
            return true;
        }
        private static Dictionary<string, int> Fleet(int raiders, int interceptors, int anchors = 0)
        {
            var d = new Dictionary<string, int>();
            if (raiders > 0) d[Ship.Raider] = raiders;
            if (interceptors > 0) d[Ship.Interceptor] = interceptors;
            if (anchors > 0) d[Ship.Anchor] = anchors;
            return d;
        }

        // ---- 0. Company. Only bots, which stand in for people, have any. ----

        public void Mix()
        {
            if (me.AllianceId is null)
            {
                if (sim.S.Alliances.Values.FirstOrDefault(a => a.Invites.Any(i => i.PlayerId == me.Id)) is not { } inviter || !Order("alliance.accept", new { allianceId = inviter.Id })) return;
                Order("alliance.say", new { text = "Hello, and thanks for the invitation. Shout if you need ships." });
            }
            var ours = sim.S.Alliances[me.AllianceId!];
            foreach (var site in mine.Where(s => s.Occupation is not null && !ours.Sos.Any(x => x.SiteId == s.Id && x.ById == me.Id)))
                Order("sos.raise", new { siteId = site.Id, note = $"They are in my orbit at {site.Name}. Can anyone get here?" });
            foreach (var call in ours.Sos.Where(x => x.ById != me.Id).ToList()) Answer(call);
        }

        /// <summary>Sends what the relief planner suggests to a person in the same seat, from the first colony that would be in time, if it is not a waste of ships.</summary>
        private void Answer(Sos call)
        {
            if (sim.NeedOf(call) is null || fleets.Any(f => f.TargetId == call.SiteId && f.Mission == Mission.Reinforce && f.State is not FleetState.Returning)) return;
            var site = sim.S.Sites[call.SiteId];
            var plan = sim.PlanRelief(me.Id, call.Id);
            // An ally is shown who holds the orbit, as in a browser.
            var guard = call.Side == Side.Owner && site.Occupation is not null ? sim.OccupyingForces(site).Sum(f => (long)sim.GuardOf(f.Ships)) : 0;
            foreach (var o in plan.Options.Where(o => o.Blocked is null && o is { Affordable: true, Now.InTime: true } && o.Strike * 1000L >= guard * b.ContestedRatioPermille))
            {
                if (!Launch(sim.S.Sites[o.SiteId], site, Mission.Reinforce, o.Ships.ToDictionary(), call.Side)) continue;
                Order("alliance.say", new { text = $"On my way to {site.Name} from {sim.S.Sites[o.SiteId].Name}: {Describe(o.Ships)}, there in {Span(o.Now!.ArriveMs - Now)}." });
                return;
            }
        }

        // ---- 1. A colony under occupation ----

        private void Relieve()
        {
            foreach (var site in mine)
            {
                if (site.Occupation is not { } o) continue;
                var forces = sim.OccupyingForces(site).ToList(); // the owner of an occupied colony is shown who is in its orbit
                long guard = forces.Sum(f => (long)sim.GuardOf(f.Ships));
                var anchors = forces.Where(f => f.OwnerId == o.OccupierId).Sum(f => f.Ships.GetValueOrDefault(Ship.Anchor));
                var deadline = o.ContestedUntilMs ?? sim.ProjectOccupationEnd(site) ?? Now;
                var coming = fleets.Where(f => f.TargetId == site.Id && f.Mission == Mission.Reinforce && f.State is FleetState.Outbound or FleetState.Relief).Sum(f => (long)sim.StrikeOf(f.Ships));
                if (coming > 0 && o.ContestedUntilMs is null) continue; // one plan at a time

                var launched = false;
                foreach (var from in open.OrderBy(s => Hops(s, site)).ThenBy(s => s.Id, StringComparer.Ordinal))
                {
                    if (Now + Hops(from, site) * HopMs > deadline) break;
                    int raiders = Have(from, Ship.Raider), interceptors = Have(from, Ship.Interceptor);
                    // Raiders first; interceptors only as far as they are needed to win clearly.
                    int sr = b.Ships[Ship.Raider].Strike, si = b.Ships[Ship.Interceptor].Strike;
                    var wanted = Math.Max(0, guard * 5 / 4 - coming - (long)raiders * sr);
                    interceptors = (int)Math.Min(interceptors, (wanted + si - 1) / si);
                    var strike = coming + (long)raiders * sr + interceptors * si;
                    if (raiders + interceptors == 0 || !WorthIt(strike, guard, anchors)) continue;
                    if (Launch(from, site, Mission.Reinforce, Fleet(raiders, interceptors))) { launched = true; break; }
                }
                if (!launched && coming == 0 && fleets.FirstOrDefault(f => f is { Mission: Mission.Raid, State: FleetState.Outbound } && sim.StrikeOf(f.Ships) >= 60) is { } raid)
                    Order("fleet.recall", new { fleetId = raid.Id }); // bring somebody home who can help next time
            }
        }

        /// <summary>Win outright, or lose but take every anchor along: k anchors die when the squared ratio reaches (2k-1)/2k. A raider tries sooner.</summary>
        private bool WorthIt(long strike, long guard, int anchors) =>
            strike * 1000 >= guard * habit.ReliefPermille || (anchors > 0 && strike * strike * 2 * anchors >= guard * guard * (2 * anchors - 1));

        // ---- 2. Ships on their way here ----

        private void Defend()
        {
            foreach (var t in threats)
            {
                var site = sim.S.Sites[t.TargetId];
                var holding = !IsMine(site); // an orbit this captain occupies
                if (holding ? site.Occupation?.OccupierId != me.Id : site.Occupation is not null) continue;
                if (fleets.Any(f => f.TargetId == site.Id && f is { Mission: Mission.Reinforce, State: FleetState.Outbound })) continue;
                if (!holding && GuardOf(site) >= GuardGoal(site) * 3) continue;
                foreach (var from in open.Where(s => s != site && Have(s, Ship.Interceptor) >= 6).OrderBy(s => Hops(s, site)).ThenBy(s => s.Id, StringComparer.Ordinal))
                {
                    if (Now + Hops(from, site) * HopMs > t.ArriveMs) break;
                    if (Launch(from, site, Mission.Reinforce, Fleet(0, Have(from, Ship.Interceptor) / 2), holding ? Side.Occupier : Side.Owner)) return;
                }
            }
        }

        // ---- 3. The economy ----

        private bool CommandFull => sim.CommandUsed(me.Id) >= sim.CommandCapacity(me.Id);

        private void Build(Site site)
        {
            var c = site.Colony!;
            for (var n = c.Builds.Count; n < Depth; n++)
            {
                if (NextStructure(site) is not { } k) return;
                var cost = b.StructureCost(k, Planned(site, k));
                var (a, p) = Stock(site);
                if (a < cost.Alloy || p < cost.Propellant || !Order("build.enqueue", new { siteId = site.Id, structure = k })) return;
            }
        }

        /// <summary>A bot that finishes things many times faster than people needs longer queues, or it would wait for its own next look.</summary>
        private int Depth => me.Bot is { BuildSpeed: > 100 } || b.BuildSpeedPercent > 100 || b.YardSpeedPercent > 100 ? b.MaxQueue : 2;
        private Wish WishFor(string k) => me.Bot is { } bot && bot.Wishes.TryGetValue(k, out var w) ? w : Wish.Normal;

        private static int Planned(Site s, string k) => s.Colony!.Level(k) + s.Colony.Builds.Count(x => x.Structure == k);

        private bool MayRaiseDepot(Site site) => Planned(site, Structure.Depot) < b.MaxLevel && WishFor(Structure.Depot) != Wish.Off;
        /// <summary>What costs more than the depot holds is only worth wanting while the depot can still be raised for it.</summary>
        private bool Fits(Site site, string k)
        {
            if (MayRaiseDepot(site) || Planned(site, k) >= b.MaxLevel) return true;
            var cost = b.StructureCost(k, Planned(site, k));
            return Math.Max(cost.Alloy, cost.Propellant) <= sim.Cap(site);
        }

        private string? NextStructure(Site site)
        {
            var home = site == arsenal;
            if (Planned(site, Structure.Mine) >= 2 && Planned(site, Structure.Shipyard) < 2 && WishFor(Structure.Shipyard) != Wish.Off) return Structure.Shipyard;
            var best = (Key: (string?)null, Score: int.MaxValue);
            foreach (var k in Structure.All)
            {
                var level = Planned(site, k);
                var wish = WishFor(k);
                if (level >= b.MaxLevel || wish == Wish.Off || !Fits(site, k) || (k == Structure.Spire && site != spireSite && wish != Wish.High)) continue; // a spire is raised for the room it gives, not for its own sake
                var weight = k switch
                {
                    Structure.Mine => 10,
                    Structure.Refinery => 11,
                    Structure.Depot => habit.War < 40 ? 11 : 13,
                    Structure.Shipyard => berths < 15 ? 6 : home ? 11 : 16,
                    Structure.Spire => 5,
                    _ => 20,
                };
                weight = wish switch { Wish.High => weight, Wish.Low => weight * 9, _ => weight * 3 };
                if (level * weight < best.Score) best = (k, level * weight);
            }
            // With all else finished a spire is still worth its stronger guard.
            if (best.Key is null && Planned(site, Structure.Spire) < b.MaxLevel && WishFor(Structure.Spire) != Wish.Off && Fits(site, Structure.Spire)) best.Key = Structure.Spire;
            if (best.Key is not { } key) return null;
            var (a, p) = Stock(site);
            var cap = sim.Cap(site);
            // Fuel runs dry long before ore does in a large realm.
            if (p < cap / 10 && a > cap / 2 && Planned(site, Structure.Refinery) < b.MaxLevel && WishFor(Structure.Refinery) != Wish.Off && Fits(site, Structure.Refinery)) key = Structure.Refinery;
            var cost = b.StructureCost(key, Planned(site, key));
            var tight = Math.Max(cost.Alloy, cost.Propellant) > cap || a >= cap * 9 / 10 || p >= cap * 9 / 10;
            return tight && MayRaiseDepot(site) ? Structure.Depot : key;
        }

        /// <summary>Colonies arm first in some six-hour spells and build first in others. Whatever is over goes to the yard either way.</summary>
        private void Arm(Site site)
        {
            var c = site.Colony!;
            if (c.Yard.Count >= Depth) return;
            var (alloy, propellant) = Stock(site);
            var cap = sim.Cap(site);
            var missing = GuardGoal(site) - GuardOf(site) - Queued(site, Ship.Interceptor) * b.Ships[Ship.Interceptor].Guard;
            var danger = threats.Any(t => t.TargetId == site.Id);
            if (!danger && Roll("arm" + site.Id, 100, 6 * Hour) >= habit.War && NextStructure(site) is { } next)
            {
                var keep = b.StructureCost(next, Planned(site, next));
                (alloy, propellant) = (alloy - keep.Alloy, propellant - keep.Propellant);
            }
            var fuel = Math.Min(cap / 5, 1200); // something left to fly with
            propellant -= fuel;
            if (site == arsenal)
            {
                if (Everywhere(Ship.Scout) < (WishFor(Ship.Scout) == Wish.Low ? 1 : Math.Min(6, 2 + mine.Count / 3)) && Yard(site, Ship.Scout, 1, ref alloy, ref propellant)) return;
                // Without interceptors to order, a thin garrison is meant, and must not keep a bot from growing.
                if (!CommandFull && WishFor(Ship.Anchor) != Wish.Off && (missing <= 0 || WishFor(Ship.Interceptor) < Wish.Normal) && Everywhere(Ship.Anchor) - fleets.Count(f => f.State == FleetState.Occupying) < (mine.Count >= 5 ? 2 : 1))
                {
                    var spec = b.Ships[Ship.Anchor];
                    if (c.Level(Structure.Shipyard) >= spec.Shipyard && cap >= spec.Alloy)
                    {
                        propellant += fuel;
                        if (!Yard(site, Ship.Anchor, 1, ref alloy, ref propellant) && alloy < cap * 8 / 10 && WishFor(Ship.Anchor) != Wish.Low) return; // save up
                    }
                }
            }
            if ((danger && WishFor(Ship.Interceptor) != Wish.Off) || (missing > 0 && WishFor(Ship.Interceptor) > Wish.Low)) { Yard(site, Ship.Interceptor, Math.Clamp((missing + b.Ships[Ship.Interceptor].Guard - 1) / b.Ships[Ship.Interceptor].Guard, 2, 12), ref alloy, ref propellant); return; }
            if (site != arsenal && alloy < cap / 3) return;
            if (Hull(site) is { } hull) Yard(site, hull, hull == Ship.Anchor ? 1 : 12, ref alloy, ref propellant);
        }

        /// <summary>The next ship for the fleet at large: raiders and interceptors as the captain likes them, unless a host wished for something else.</summary>
        private string? Hull(Site site)
        {
            if (me.Bot is not { Wishes.Count: > 0 }) return Roll("hull" + site.Id, 100, Hour) < habit.RaiderShare ? Ship.Raider : Ship.Interceptor;
            var shares = Ship.All.Where(k => site.Colony!.Level(Structure.Shipyard) >= b.Ships[k].Shipyard).Select(k =>
            {
                var usual = k == Ship.Raider ? habit.RaiderShare : k == Ship.Interceptor ? 100 - habit.RaiderShare : 0;
                return (Ship: k, Share: WishFor(k) switch { Wish.Off => 0, Wish.Low => usual / 4, Wish.High => Math.Max(50, usual) * 4, _ => usual });
            }).ToList();
            var all = shares.Sum(x => x.Share);
            if (all == 0) return null;
            // Rolled anew for every order, not every hour: with several wishes each gets its turn.
            var pick = Roll($"hull{site.Id}/{site.Colony!.Yard.Count}", all, b.RivalThinkMinutes * Minute);
            foreach (var (ship, share) in shares) if ((pick -= share) < 0) return ship;
            return null;
        }

        private bool Yard(Site site, string ship, int most, ref int alloy, ref int propellant)
        {
            if (WishFor(ship) == Wish.Off) return false;
            var spec = b.Ships[ship];
            var n = Math.Min(most, Math.Min(Math.Max(berths / spec.Moorings, Everywhere(ship) == 0 ? 1 : 0), Math.Min(alloy / spec.Alloy, propellant / spec.Propellant)));
            if (n < 1 || !Order("ship.enqueue", new { siteId = site.Id, ship, count = n })) return false;
            berths -= n * spec.Moorings;
            (alloy, propellant) = (alloy - n * spec.Alloy, propellant - n * spec.Propellant);
            return true;
        }

        // ---- 4. Photographs ----

        private void Scout()
        {
            var ports = open.Where(s => Have(s, Ship.Scout) > 0).ToList();
            if (ports.Count == 0) return;
            (Site From, Site To, int Score)? best = null;
            foreach (var to in sim.S.Sites.Values)
            {
                if (IsMine(to) || sim.Friendly(me.Id, to.OwnerId) || to.Kind is SiteKind.Berth or SiteKind.Outpost || fleets.Any(f => f.TargetId == to.Id && f is { Mission: Mission.Scout, State: FleetState.Outbound })) continue;
                var person = to.OwnerId is { } o && !sim.S.Players[o].Rival;
                if (Photo(to, (to.OwnerId is null ? 48 : person ? 12 : 5) * Hour) is not null) continue;
                // Every scout rings a person's alarm, so they come one at a time and not at every hour.
                if (person && (Crowded(to.OwnerId!) || Roll("visit" + to.OwnerId, 100, 2 * Hour) >= 30)) continue;
                var whim = Roll("look" + to.Id, 25, 3 * Hour);
                foreach (var from in ports)
                {
                    var score = Hops(from, to) * 10 + whim;
                    if (Hops(from, to) <= 9 && (best is null || score < best.Value.Score)) best = (from, to, score);
                }
            }
            if (best is { } go) Launch(go.From, go.To, Mission.Scout, new() { [Ship.Scout] = Math.Min(2, Have(go.From, Ship.Scout)) }); // a lone scout is easily caught
        }

        // ---- 5. More colonies ----

        private void Expand()
        {
            if (CommandFull || !open.Any(s => Have(s, Ship.Anchor) > 0)) return;
            var prizes = sim.S.Sites.Values.Where(s => FairGame(s, conquest: true)).Select(s => (Site: s, Whim: Roll("take" + s.Id, 60, 6 * Hour))).ToList();
            (Site From, Site To, Dictionary<string, int> Ships, int Score)? best = null;
            foreach (var from in open)
            {
                if (Have(from, Ship.Anchor) == 0) continue;
                int raiders = Have(from, Ship.Raider), spare = SpareInterceptors(from);
                int sr = b.Ships[Ship.Raider].Strike, si = b.Ships[Ship.Interceptor].Strike;
                foreach (var (to, whim) in prizes)
                {
                    var distance = Hops(from, to);
                    int guard = 0, value = 8;
                    var margin = habit.NeutralMargin;
                    if (to.Kind != SiteKind.Outpost)
                    {
                        if (Photo(to, to.OwnerId is null ? 96 * Hour : 5 * Hour) is not { } photo) continue;
                        guard = photo.Guard;
                        value = to.Relay ? 26 : 10 + photo.Levels.Values.Sum() / 3;
                        if (to.OwnerId is not null)
                        {
                            // A garrison grows between the photograph and the battle.
                            guard += (int)((Now - photo.AtMs) / Hour + 1) * 15;
                            (margin, value) = (habit.PlayerMargin, value + 6);
                        }
                    }
                    var need = guard * margin / 100;
                    if ((long)raiders * sr + spare * si < need) continue;
                    var r = guard == 0 ? 0 : to.OwnerId is null ? Math.Min(raiders, need / sr + 1) : raiders;
                    var i = Math.Max((need - r * sr + si - 1) / si, Math.Min(spare, guard == 0 ? 2 : to.OwnerId is null ? 3 : spare));
                    var score = value * 100 / (distance + 3) + whim;
                    if (best is null || score > best.Value.Score) best = (from, to, Fleet(r, i, 1), score);
                }
            }
            if (best is { } go && Launch(go.From, go.To, Mission.Conquest, go.Ships)) me.Intel.Remove(go.To.Id); // that photograph is spent
        }

        // ---- 6. Raids ----

        private void Raid()
        {
            if (Roll("raid", 100, 20 * Minute) >= habit.Raids) return;
            var prey = sim.S.Sites.Values.Where(s => s.Kind is SiteKind.Settlement or SiteKind.Player && FairGame(s, conquest: false))
                .Select(s => (Site: s, Photo: Photo(s, 5 * Hour))).Where(x => x.Photo is { } i && i.Alloy + i.Propellant >= Math.Min(700, b.DepotCap[^1] / 40)).ToList();
            if (prey.Count == 0) return;
            (Site From, Site To, int Raiders, int Score)? best = null;
            foreach (var from in open)
            {
                var raiders = Have(from, Ship.Raider) - (mine.Count > 1 && from == arsenal ? ReliefReserve : 0);
                if (raiders < 4) continue;
                foreach (var (to, photo) in prey)
                {
                    var loot = photo!.Alloy + photo.Propellant - 400;
                    var need = Math.Max(photo.Guard * 3 / 2 + (to.OwnerId is null ? 0 : 20), 48) / b.Ships[Ship.Raider].Strike + 1;
                    if (need > raiders) continue;
                    var send = Math.Min(raiders, Math.Max(need, loot / b.Ships[Ship.Raider].Hold));
                    var score = Math.Min(loot, send * b.Ships[Ship.Raider].Hold) / (Hops(from, to) + 2);
                    if (best is null || score > best.Value.Score) best = (from, to, send, score);
                }
            }
            if (best is { } go && Launch(go.From, go.To, Mission.Raid, Fleet(go.Raiders, 0))) me.Intel.Remove(go.To.Id);
        }

        // ---- 7. Strength in one place ----

        private void Muster()
        {
            foreach (var from in open)
            {
                if (from == arsenal || Have(from, Ship.Raider) + 20 * Have(from, Ship.Anchor) < 8 || threats.Any(t => t.TargetId == from.Id)) continue;
                if (Launch(from, arsenal!, Mission.Reinforce, Fleet(Have(from, Ship.Raider), 0, Have(from, Ship.Anchor)))) return;
            }
        }
    }
}
