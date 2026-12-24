namespace Farwake.Sim;

/// <summary>What a battle report stores. Every number needed to redo the sum by hand is here.</summary>
public sealed record BattleReport(
    string SiteId, string SiteName, string Kind, long AtMs, string? OwnerId, string ArrivingLabel, string HoldingLabel, BattleOutcome Battle,
    string Verdict, IReadOnlyDictionary<string, string> Names, int LootAlloy, int LootPropellant, long? ElapsedMs, long? RequiredMs, long? EndsMs, string? Turning);

/// <summary>Raids, conquest, the occupation clock and relief. CONTRACTS.md sections 6 to 9.</summary>
public sealed partial class Simulation
{
    // ---- Who is in orbit ----

    internal IEnumerable<Fleet> OccupyingForces(Site site) => S.Fleets.Values.Where(f => f.TargetId == site.Id && f.State == FleetState.Occupying);
    internal IEnumerable<Fleet> ReliefForces(Site site) => S.Fleets.Values.Where(f => f.TargetId == site.Id && f.State == FleetState.Relief);
    internal IEnumerable<Fleet> SupportAt(Site site) => S.Fleets.Values.Where(f => f.TargetId == site.Id && f.State == FleetState.Support);
    private static Force AsForce(Fleet f) => new(f.Id, f.OwnerId, f.Ships);

    private List<Force> Defenders(Site site) =>
        site.Colony is null ? [] : [new Force(null, site.OwnerId, site.Colony.Garrison), .. SupportAt(site).Select(AsForce)];

    // ---- The clock ----

    public long RequiredOccupationMs(Site site) =>
        (site.OwnerId is not null ? B.OccupationMinutes.Player : site.Colony is not null ? B.OccupationMinutes.Neutral : B.OccupationMinutes.Outpost) * 60_000L;

    public int? RestHourOf(Player p) => !S.RestWindows ? null : p.PendingRestFromMs <= Now ? p.PendingRestStartHour : p.RestStartHour;

    private const long Day = 24 * 3_600_000L;

    /// <summary>Milliseconds until the next change between resting and not, and which it is now.</summary>
    private (bool Resting, long Until) RestAt(int? startHour, long t)
    {
        if (startHour is not { } h) return (false, long.MaxValue);
        var into = ((S.UtcMidnightOffsetMs + t - h * 3_600_000L) % Day + Day) % Day;
        var rest = B.RestHours * 3_600_000L;
        return into < rest ? (true, rest - into) : (false, Day - into);
    }

    internal bool IsResting(Occupation o, long t) => RestAt(o.RestStartHour, t).Resting;

    internal long ElapsedAt(Occupation o, long t)
    {
        if (o.RunningSinceMs is not { } at) return o.ElapsedMs;
        var elapsed = o.ElapsedMs;
        while (at < t)
        {
            var (resting, until) = RestAt(o.RestStartHour, at);
            var step = Math.Min(until, t - at);
            if (!resting) elapsed += step;
            at += step;
        }
        return Math.Min(elapsed, o.RequiredMs);
    }

    /// <summary>When a clock needing <paramref name="needed"/> more milliseconds and running from <paramref name="from"/> would finish.</summary>
    private long EndOf(int? restHour, long from, long needed)
    {
        for (var at = from; ;)
        {
            var (resting, until) = RestAt(restHour, at);
            if (needed <= 0) return at;
            if (resting) { at += until; continue; }
            if (needed <= until) return at + needed;
            needed -= until;
            at += until;
        }
    }

    internal long? ProjectOccupationEnd(Site site) => site.Occupation is { RunningSinceMs: { } since } o ? EndOf(o.RestStartHour, since, o.RequiredMs - o.ElapsedMs) : null;
    internal long ProjectOccupationEnd(Site target, long arriveMs, long requiredMs) =>
        EndOf(target.OwnerId is { } id ? RestHourOf(S.Players[id]) : null, arriveMs, requiredMs);

    private void RunClock(Site site)
    {
        var o = site.Occupation!;
        o.RunningSinceMs = Now;
        o.ContestedUntilMs = null;
        Schedule(EventKind.OccupationDone, ProjectOccupationEnd(site)!.Value, site.Id, o.Id, seq: o.Seq);
    }

    private void PauseClock(Occupation o)
    {
        o.ElapsedMs = ElapsedAt(o, Now);
        o.RunningSinceMs = null;
    }

    // ---- Hostile arrivals ----

    /// <summary>Everyone friendly who arrives this very instant on the same errand fights as one force.</summary>
    private List<Fleet> TakeWave(Fleet f)
    {
        var wave = S.Fleets.Values.Where(x => x == f || (x.State == FleetState.Outbound && x.ArriveMs == f.ArriveMs && x.TargetId == f.TargetId
            && x.Mission == f.Mission && x.Side == f.Side && Friendly(x.OwnerId, f.OwnerId))).ToList();
        return wave;
    }

    /// <summary>Checks the politics again on arrival. Returns a reason to go home, or null.</summary>
    private string? NoLongerLegal(Fleet f, Site target)
    {
        if (Friendly(target.OwnerId, f.OwnerId)) return "it is friendly now.";
        if (target.Occupation is { } o && Friendly(o.OccupierId, f.OwnerId)) return $"{NameOf(o.OccupierId)} already holds that orbit.";
        if (target.OwnerId is { } t && S.Players[t].ProtectedUntilMs > Now) return $"{NameOf(t)} is under newcomer protection.";
        if (AtTruce(f.OwnerId, target.OwnerId) || AtTruce(f.OwnerId, target.Occupation?.OccupierId)) return "the truce with your former ally still stands.";
        if (f.Mission == Mission.Raid && target.Colony is null) return "there is nothing to raid.";
        if (f.Mission == Mission.Conquest && target.Colony?.GraceUntilMs > Now) return "it changed hands moments ago.";
        if (f.Mission == Mission.Conquest && IsLastColony(target)) return "it is now its owner's last colony.";
        if (f.Mission == Mission.Conquest && WithdrewUntil(target, f.OwnerId) is not null) return "you or an ally gave up an occupation there too recently.";
        return null;
    }

    private void ArriveRaid(Fleet f, Site target)
    {
        if (NoLongerLegal(f, target) is { } why) { TurnedAway(f, why); return; }
        var wave = TakeWave(f);
        if (!FightIn(wave, target, "Raid", out var last)) return;
        var alive = wave.Where(x => S.Fleets.ContainsKey(x.Id)).ToList();
        if (alive.Count == 0)
        {
            PublishBattle(last! with { Verdict = $"{Names(wave)} beat the defenders of {target.Name}, but no ship was left to carry anything home." }, target, wave);
            return;
        }
        var (alloy, propellant) = Loot(alive, target);
        PublishBattle(last! with
        {
            LootAlloy = alloy, LootPropellant = propellant,
            Verdict = $"{Names(alive)} broke through and carried off {alloy} alloy and {propellant} propellant. {target.Name} did not change hands: a raid never takes a colony.",
        }, target, wave);
        foreach (var x in alive) SendHome(x);
    }

    private (int, int) Loot(List<Fleet> alive, Site target)
    {
        if (target.Colony is not { } c) return (0, 0);
        Settle(target);
        int a = Math.Max(0, Fx.Floor(c.AlloyFx) - Reserve(target)), p = Math.Max(0, Fx.Floor(c.PropellantFx) - Reserve(target));
        int tookA = 0, tookP = 0;
        foreach (var f in alive)
        {
            var hold = HoldOf(f.Ships);
            int la = Math.Min(a, hold / 2), lp = Math.Min(p, hold - hold / 2);
            la += Math.Min(a - la, hold - la - lp);
            lp += Math.Min(p - lp, hold - la - lp);
            (f.Alloy, f.Propellant) = (la, lp);
            a -= la; p -= lp; tookA += la; tookP += lp;
        }
        c.AlloyFx -= Fx.Of(tookA);
        c.PropellantFx -= Fx.Of(tookP);
        return (tookA, tookP);
    }

    private void ArriveConquest(Fleet f, Site target)
    {
        if (NoLongerLegal(f, target) is { } why) { TurnedAway(f, why); return; }
        var wave = TakeWave(f);
        if (!FightIn(wave, target, "Conquest", out var last)) return;
        var alive = wave.Where(x => S.Fleets.ContainsKey(x.Id)).ToList();
        var lead = alive.FirstOrDefault(x => x.Ships.ContainsKey(Ship.Anchor));
        if (lead is null)
        {
            PublishBattle(last! with { Verdict = alive.Count == 0 ? $"{Names(wave)} beat the defenders of {target.Name}, but no ship was left to claim it."
                : $"{Names(alive)} won the battle but lost every anchor, so there is no claim. Survivors are going home." }, target, wave);
            foreach (var x in alive) SendHome(x);
            return;
        }

        Settle(target);
        SuspendQueues(target);
        target.Occupation = new Occupation
        {
            Id = S.MakeId("O"), OccupierId = lead.OwnerId, StartedMs = Now, RequiredMs = RequiredOccupationMs(target), Seq = S.NextSeq++,
            RestStartHour = target.OwnerId is { } o ? RestHourOf(S.Players[o]) : null,
        };
        foreach (var x in alive) { x.State = FleetState.Occupying; x.Side = Side.Occupier; x.Mission = x.OwnerId == lead.OwnerId ? Mission.Conquest : Mission.Reinforce; }
        RunClock(target);
        WatchApproaches(target);
        var ends = ProjectOccupationEnd(target);
        var report = PublishBattle(last! with
        {
            ElapsedMs = 0, RequiredMs = target.Occupation.RequiredMs, EndsMs = ends,
            Verdict = $"{NameOf(lead.OwnerId)} holds the orbit. {(target.OwnerId is null ? "The site" : NameOf(target.OwnerId) + " keeps the title until")} "
                + (target.OwnerId is null ? "becomes theirs when the occupation completes." : "the occupation completes. Relief can still break it."),
        }, target, wave);
        Tell(target.OwnerId, "occupied", $"{target.Name} is under occupation by {NameOf(lead.OwnerId)}. Break it before the clock runs out.", target.Id, report);
        TellAllies(target.OwnerId, "ally-occupied", $"{NameOf(target.OwnerId)}'s {target.Name} is under occupation by {NameOf(lead.OwnerId)}.", target.Id);
        Log("occupation-start", $"{NameOf(lead.OwnerId)} began occupying {target.Name}.", lead.OwnerId, target.Id, lead.Id);
        TouchVictory();
    }

    /// <summary>
    /// Fights whoever holds the site: the garrison, or at an occupied site the occupiers and then any contesting relief. Returns true if some
    /// of the wave won through. The winning battle is left for the caller to publish, because only the caller knows what it led to.
    /// </summary>
    private bool FightIn(List<Fleet> wave, Site target, string kind, out BattleReport? last)
    {
        if (target.Occupation is null)
        {
            var won = Fight(wave, Defenders(target), target, kind, "attackers", "garrison", GuardPercent(target), out last);
            if (!won) PublishBattle(last with { Verdict = $"The garrison of {target.Name} held. {(kind == "Conquest" ? "No occupation began." : "Nothing was taken.")}" }, target, wave);
            return won;
        }
        var occupier = NameOf(target.Occupation.OccupierId);
        var occupiers = OccupyingForces(target).ToList();
        if (!Fight(wave, [.. occupiers.Select(AsForce)], target, kind, "attackers", "occupiers", 0, out last))
        {
            PublishBattle(last with { Verdict = $"{occupier} beat off {NameOf(wave[0].OwnerId)} and still holds the orbit." }, target, [.. wave, .. occupiers]);
            CheckAnchor(target);
            return false;
        }
        var relief = ReliefForces(target).ToList();
        if (relief.Count > 0)
        {
            PublishBattle(last with { Verdict = $"{NameOf(wave[0].OwnerId)} destroyed {occupier}'s occupying force and turned on the relief." }, target, [.. wave, .. occupiers]);
            EndOccupation(target, resume: false);
            var through = wave.Where(x => S.Fleets.ContainsKey(x.Id)).ToList();
            if (through.Count == 0)
            {
                // They broke the occupation and died doing it. Nobody is left to fight the relief, which has the orbit to itself.
                SettleRelief(target);
                ResumeQueues(target);
                return false;
            }
            if (!Fight(through, [.. relief.Select(AsForce)], target, kind, "attackers", "relief", 0, out last))
            {
                PublishBattle(last with { Verdict = $"The relief of {target.Name} held. The occupation is over." }, target, [.. wave, .. relief]);
                SettleRelief(target);
                ResumeQueues(target);
                return false;
            }
        }
        else EndOccupation(target, resume: false);
        if (kind == "Raid") ResumeQueues(target);
        return true;
    }

    // ---- Relief and occupier support ----

    private void ArriveDefence(Fleet f, Site target)
    {
        if (!Friendly(target.OwnerId, f.OwnerId)) { TurnedAway(f, "it is no longer in friendly hands."); return; }
        if (target.Occupation is null)
        {
            StationAt(f, target);
            Tell(f.OwnerId, "reinforced", $"{Describe(f.Ships)} arrived at {target.Name}.", target.Id);
            if (target.OwnerId != f.OwnerId) Tell(target.OwnerId, "reinforced", $"{NameOf(f.OwnerId)}'s {Describe(f.Ships)} arrived to defend {target.Name}.", target.Id);
            return;
        }
        var o = target.Occupation;
        if (o.ContestedUntilMs is not null)
        {
            f.State = FleetState.Relief;
            TellOrbit(target, "contest-join", $"{NameOf(f.OwnerId)}'s {Describe(f.Ships)} joined the relief of {target.Name}.");
            return;
        }
        var wave = TakeWave(f);
        if (wave.Sum(x => StrikeOf(x.Ships)) == 0) { TurnedAway(f, "it is occupied, and these ships cannot fight."); return; }
        foreach (var x in wave) x.State = FleetState.Relief;
        long strike = Battle.Strike(B, wave.Select(AsForce)), guard = Battle.Guard(B, OccupyingForces(target).Select(AsForce), 0);
        if (Math.Min(strike, guard) * 1000 >= Math.Max(strike, guard) * B.ContestedRatioPermille)
        {
            PauseClock(o);
            o.ContestedUntilMs = Now + B.ContestedMinutes * 60_000L;
            Schedule(EventKind.ContestDecided, o.ContestedUntilMs.Value, target.Id, o.Id);
            TellOrbit(target, "contested", $"The orbit of {target.Name} is contested, {strike / 100} strike against {guard / 100} guard. The clock is paused for {B.ContestedMinutes} minutes, then one battle decides it.");
            Log("contested", $"{target.Name} contested, {strike / 100} v {guard / 100}.", f.OwnerId, target.Id, f.Id);
            return;
        }
        DecideRelief(target);
    }

    private void OnContestDecided(ScheduledEvent ev)
    {
        var site = S.Sites[ev.Ref];
        if (site.Occupation is { } o && o.Id == ev.Token && o.ContestedUntilMs == ev.DueMs) DecideRelief(site);
    }

    private void DecideRelief(Site target)
    {
        var o = target.Occupation!;
        List<Fleet> relief = [.. ReliefForces(target)], occupiers = [.. OccupyingForces(target)];
        if (o.RunningSinceMs is not null) PauseClock(o);
        var decisive = Decisive(relief, occupiers, target);
        if (Fight(relief, [.. occupiers.Select(AsForce)], target, "Relief", "relief", "occupiers", 0, out var report))
        {
            PublishBattle(report with
            {
                ElapsedMs = o.ElapsedMs, RequiredMs = o.RequiredMs, Turning = decisive,
                Verdict = $"The occupation is broken after {Span(o.ElapsedMs)} of {Span(o.RequiredMs)}. {NameOf(target.OwnerId)} keeps {target.Name}.",
            }, target, [.. relief, .. occupiers]);
            EndOccupation(target, resume: false);
            SettleRelief(target);
            ResumeQueues(target);
            TouchVictory();
            return;
        }
        o.ContestedUntilMs = null;
        var held = OccupyingForces(target).Any(x => x.OwnerId == o.OccupierId && x.Ships.ContainsKey(Ship.Anchor));
        if (held) RunClock(target);
        PublishBattle(report with
        {
            ElapsedMs = o.ElapsedMs, RequiredMs = o.RequiredMs, EndsMs = held ? ProjectOccupationEnd(target) : null, Turning = decisive,
            Verdict = held
                ? $"The occupiers held and their anchor survived. {Span(o.RequiredMs - o.ElapsedMs)} of occupation remain."
                : $"The occupiers held but {NameOf(o.OccupierId)}'s last anchor was destroyed, so the occupation is over. {NameOf(target.OwnerId)} keeps {target.Name}.",
        }, target, [.. relief, .. occupiers]);
        CheckAnchor(target);
    }

    /// <summary>Names each ally without whom this battle would have gone the other way. Recomputed from the same formula, not guessed.</summary>
    private string? Decisive(List<Fleet> relief, List<Fleet> occupiers, Site target)
    {
        long strike = Battle.Strike(B, relief.Select(AsForce)), guard = Battle.Guard(B, occupiers.Select(AsForce), 0);
        var won = strike > guard;
        var (side, lead) = won ? (relief, target.OwnerId) : (occupiers, target.Occupation!.OccupierId);
        var names = side.Where(f => f.OwnerId != lead).GroupBy(f => f.OwnerId).Where(g =>
        {
            var part = won ? Battle.Strike(B, g.Select(AsForce)) : Battle.Guard(B, g.Select(AsForce), 0);
            return won ? strike - part <= guard : strike > guard - part;
        }).Select(g => (Name: NameOf(g.Key), Ships: g.Aggregate(new SortedDictionary<string, int>(StringComparer.Ordinal), (acc, f) => { AddShips(acc, f.Ships); return acc; }))).ToList();
        return names.Count == 0 ? null
            : string.Join(" ", names.Select(n => $"Without {n.Name}'s {Describe(n.Ships)} this battle would have gone the other way."));
    }

    private void ArriveOccupierSupport(Fleet f, Site target)
    {
        if (target.Occupation is { } o && Friendly(o.OccupierId, f.OwnerId))
        {
            f.State = FleetState.Occupying;
            TellOrbit(target, "occupier-support", $"{NameOf(f.OwnerId)}'s {Describe(f.Ships)} joined the occupation of {target.Name}.");
            Log("occupier-support", $"{f.Id} joined the occupation of {target.Name}.", f.OwnerId, target.Id, f.Id);
        }
        else if (target.Occupation is null && Friendly(target.OwnerId, f.OwnerId))
        {
            f.Side = Side.Owner;
            StationAt(f, target);
            Tell(f.OwnerId, "reinforced", $"{Describe(f.Ships)} arrived at {target.Name}, which is already in friendly hands.", target.Id);
        }
        else TurnedAway(f, "the occupation there is over.");
    }

    /// <summary>The owner's own ships join the garrison; an ally's stay theirs, on station.</summary>
    private void StationAt(Fleet f, Site target)
    {
        if (target.OwnerId == f.OwnerId)
        {
            S.Fleets.Remove(f.Id);
            AddShips(target.Colony!.Garrison, f.Ships);
        }
        else { f.State = FleetState.Support; f.Side = Side.Owner; }
        Log("station", $"{f.Id} on station at {target.Name}: {Describe(f.Ships)}.", f.OwnerId, target.Id, f.Id);
    }

    private void SettleRelief(Site target)
    {
        foreach (var f in ReliefForces(target).ToList()) StationAt(f, target);
    }

    private void WithdrawOccupying(Fleet f)
    {
        var site = S.Sites[f.TargetId];
        var o = site.Occupation;
        SendHome(f);
        TellOrbit(site, "withdrew", $"{NameOf(f.OwnerId)} withdrew {Describe(f.Ships)} from {site.Name}.");
        CheckAnchor(site);
        // Otherwise a siege could be given up a minute before its end and begun again for ever, and the owner would never get to act.
        if (site.Occupation is null && o is not null && site.OwnerId is not null) (site.Withdrew ??= new(StringComparer.Ordinal))[o.OccupierId] = Now + B.GraceHours * 3_600_000L;
    }

    internal long? WithdrewUntil(Site site, string playerId) =>
        site.Withdrew?.Where(x => x.Value > Now && Friendly(x.Key, playerId)).Select(x => (long?)x.Value).Max();

    /// <summary>An occupation lives only as long as one of the occupier's own anchors is there.</summary>
    private void CheckAnchor(Site site)
    {
        if (site.Occupation is not { } o || OccupyingForces(site).Any(f => f.OwnerId == o.OccupierId && f.Ships.ContainsKey(Ship.Anchor))) return;
        TellOrbit(site, "occupation-ended", $"The occupation of {site.Name} is over: no anchor of {NameOf(o.OccupierId)}'s remains.");
        EndOccupation(site, resume: true);
        SettleRelief(site);
        TouchVictory();
    }

    /// <summary>Ends without a transfer. Any occupying fleets still there go home.</summary>
    internal void EndOccupation(Site site, bool resume)
    {
        Settle(site);
        var o = site.Occupation!;
        site.Occupation = null;
        foreach (var f in OccupyingForces(site).ToList()) SendHome(f);
        if (resume) ResumeQueues(site);
        TouchVictory(); // an occupied relay stops the count
        Log("occupation-end", $"Occupation {o.Id} of {site.Name} ended without a transfer.", o.OccupierId, site.Id);
    }

    // ---- Completion ----

    private void OnOccupationDone(ScheduledEvent ev)
    {
        var site = S.Sites[ev.Ref];
        if (site.Occupation is not { ContestedUntilMs: null } o || o.Id != ev.Token || ProjectOccupationEnd(site) != ev.DueMs) return;
        if (IsLastColony(site)) { LiftLastColony(site); return; }

        var (loser, winner) = (site.OwnerId, S.Players[o.OccupierId]);
        if (site.Colony is null) site.Colony = Generation.NewColony(Now); else Settle(site);
        var c = site.Colony;
        site.Occupation = null;
        site.OwnerId = winner.Id;
        site.Kind = SiteKind.Player;
        c.AcquiredMs = Now;
        site.Withdrew = null;
        c.GraceUntilMs = Now + B.GraceHours * 3_600_000L;

        var anchorSpent = false;
        List<string> allies = [];
        foreach (var f in OccupyingForces(site).ToList())
        {
            if (f.OwnerId != winner.Id) { f.State = FleetState.Support; f.Side = Side.Owner; allies.Add($"{NameOf(f.OwnerId)}: {Describe(f.Ships)}"); continue; }
            if (!anchorSpent && f.Ships.ContainsKey(Ship.Anchor)) { AddShips(f.Ships, Ship.Anchor, -1); Count(S.ShipsLost, Ship.Anchor, 1); anchorSpent = true; }
            AddShips(c.Garrison, f.Ships);
            S.Fleets.Remove(f.Id);
        }
        if (loser is not null)
        {
            c.UnrestUntilMs = Now + B.UnrestHours * 3_600_000L;
            Schedule(EventKind.UnrestEnd, c.UnrestUntilMs.Value, site.Id);
        }
        ResumeQueues(site);
        S.Players[winner.Id].Intel.Remove(site.Id);

        var names = new Dictionary<string, string> { [winner.Id] = winner.Name };
        if (loser is not null) names[loser] = NameOf(loser);
        var report = AddReport("transfer", site.Id, [winner.Id, loser, .. SupportAt(site).Select(f => f.OwnerId)], $"{site.Name} belongs to {winner.Name}", new
        {
            siteId = site.Id, siteName = site.Name, fromId = loser, toId = winner.Id, names, levels = new SortedDictionary<string, int>(c.Levels), alloy = Fx.Floor(c.AlloyFx), propellant = Fx.Floor(c.PropellantFx),
            garrison = new SortedDictionary<string, int>(c.Garrison), support = allies, builds = c.Builds.Count, yard = c.Yard.Sum(y => y.Count), startedMs = o.StartedMs, unrestUntilMs = c.UnrestUntilMs, graceUntilMs = c.GraceUntilMs,
            policy = "Structures, stock and paid orders carried over as they stood. Nobody was refunded. One anchor was spent founding the new rule.",
        });
        Tell(winner.Id, "captured", $"{site.Name} is yours. Build and launch from it now.", site.Id, report);
        Tell(loser, "lost", $"{site.Name} now belongs to {winner.Name}.", site.Id, report);
        Log("transfer", $"{site.Name} passed from {NameOf(loser)} to {winner.Name}.", winner.Id, site.Id);

        RescanFor(site);
        if (loser is not null)
            foreach (var last in ColoniesOf(loser).Where(s => s.Occupation is not null && IsLastColony(s)).ToList()) LiftLastColony(last);
        TouchVictory();
    }

    private void LiftLastColony(Site site)
    {
        TellOrbit(site, "last-colony", $"{site.Name} is now {NameOf(site.OwnerId)}'s last colony and cannot be taken. The occupation is lifted.");
        EndOccupation(site, resume: true);
        SettleRelief(site);
    }

    // ---- Battles ----

    private bool Fight(List<Fleet> arriving, List<Force> holding, Site site, string kind, string arrivingLabel, string holdingLabel, int guardPercent, out BattleReport report)
    {
        var result = Battle.Resolve(B, [.. arriving.Select(AsForce)], holding, guardPercent);
        foreach (var side in result.Arriving.Concat(result.Holding))
        {
            foreach (var (ship, n) in side.Lost) Count(S.ShipsLost, ship, n);
            var ships = side.FleetId is { } id ? S.Fleets[id].Ships : site.Colony!.Garrison;
            foreach (var (ship, n) in side.Lost.ToList()) AddShips(ships, ship, -n);
            if (side.FleetId is { } gone && ships.Count == 0) S.Fleets.Remove(gone);
        }
        var names = result.Arriving.Concat(result.Holding).Select(f => f.OwnerId).Append(site.OwnerId).OfType<string>().Distinct().ToDictionary(id => id, NameOf);
        report = new BattleReport(site.Id, site.Name, kind, Now, site.OwnerId, arrivingLabel, holdingLabel, result, "", names, 0, 0, null, null, null, null);
        Log("battle", $"{kind} at {site.Name}: {result.ArrivingPower / 100} v {result.HoldingPower / 100}, {(result.ArrivingWins ? arrivingLabel : holdingLabel)} won.", arriving[0].OwnerId, site.Id, arriving[0].Id);
        return result.ArrivingWins;
    }

    private string PublishBattle(BattleReport r, Site site, IEnumerable<Fleet> involved)
    {
        var audience = r.Battle.Arriving.Concat(r.Battle.Holding).Select(f => f.OwnerId).Append(site.OwnerId).Concat(involved.Select(f => (string?)f.OwnerId)).OfType<string>().Distinct().ToList();
        var id = AddReport("battle", site.Id, audience, $"{r.Kind} at {site.Name}", r);
        foreach (var p in audience) Tell(p, "battle", $"{r.Kind} at {site.Name}. {r.Verdict}", site.Id, id);
        return id;
    }

    /// <summary>Everybody with a stake in an occupied orbit: owner, occupiers, relief, and the allies of both leaders.</summary>
    private void TellOrbit(Site site, string kind, string text)
    {
        var people = OccupyingForces(site).Concat(ReliefForces(site)).Select(f => f.OwnerId).ToList();
        if (site.OwnerId is { } o) people.AddRange(S.Players.Values.Where(p => Friendly(o, p.Id)).Select(p => p.Id));
        if (site.Occupation is { } occ) people.AddRange(S.Players.Values.Where(p => Friendly(occ.OccupierId, p.Id)).Select(p => p.Id));
        foreach (var p in people.Distinct()) Tell(p, kind, text, site.Id);
    }

    private void TellAllies(string? playerId, string kind, string text, string? siteId)
    {
        foreach (var p in S.Players.Values.Where(p => Allied(playerId, p.Id))) Tell(p.Id, kind, text, siteId);
    }

    private string Names(IEnumerable<Fleet> fleets) => string.Join(" and ", fleets.Select(f => NameOf(f.OwnerId)).Distinct());
    private static string Span(long ms) => ms % 3_600_000 == 0 ? $"{ms / 3_600_000} h" : ms < 3_600_000 ? $"{ms / 60_000} min" : $"{ms / 3_600_000} h {ms / 60_000 % 60} min";

    private CommandResult SetRest(Player me, RestPayload p)
    {
        if (!S.RestWindows) throw new RuleException("no_rest", "This world has no rest windows.");
        if (p.StartHourUtc is < 0 or > 23) throw new RuleException("bad_hour", "Choose an hour from 0 to 23.");
        me.RestStartHour = RestHourOf(me);
        me.PendingRestStartHour = p.StartHourUtc;
        me.PendingRestFromMs = Now + B.RestNoticeHours * 3_600_000L;
        return Ok($"Your rest window changes in {B.RestNoticeHours} hours.");
    }
}
