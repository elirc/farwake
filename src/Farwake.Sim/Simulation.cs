using System.Text.Json;

namespace Farwake.Sim;

/// <summary>A refused order. Thrown before anything has been changed.</summary>
public sealed class RuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record CommandResult(bool Ok, string Code, string Message, object? Data = null);

public sealed record Report(string Id, string Kind, long AtMs, string? SiteId, IReadOnlyList<string> Audience, string Title, object Body);
public sealed record Notice(string PlayerId, long AtMs, string Kind, string Text, string? SiteId = null, string? ReportId = null, string? FleetId = null);
public sealed record LedgerEntry(long AtMs, string Kind, string? PlayerId, string? SiteId, string? FleetId, string Text);

/// <summary>What one advance or command produced for the host to store beside the new state.</summary>
public sealed class Outbox
{
    public List<Report> Reports { get; } = [];
    public List<Notice> Notices { get; } = [];
    public List<LedgerEntry> Ledger { get; } = [];
}

/// <summary>
/// The only place rules run. Advance time, then apply commands. No clocks, no I/O and no randomness: the same state and
/// the same calls always give the same result. Each feature lives in its own partial file.
/// </summary>
public sealed partial class Simulation(WorldState state)
{
    public WorldState S { get; } = state;
    public Outbox Out { get; private set; } = new();
    private long Now => S.NowMs;
    private Balance B => S.Balance;

    public Outbox TakeOutbox() { var o = Out; Out = new(); return o; }

    public long? NextDueMs => S.Events.Count == 0 ? null : S.Events.Min(e => e.DueMs);

    /// <summary>Runs everything due at or before <paramref name="t"/>, in the documented total order.</summary>
    /// <returns>Number of events that ran.</returns>
    /// <param name="setAside">Keys of events that failed before. They are recorded and passed over instead of run.</param>
    public int AdvanceTo(long t, IReadOnlySet<string>? setAside = null)
    {
        var ran = 0;
        while (TakeDue(t) is { } ev)
        {
            if (ev.DueMs > S.NowMs) S.NowMs = ev.DueMs;
            var key = $"{ev.Kind}/{ev.Seq}/{ev.DueMs}";
            if (setAside?.Contains(key) == true) SetAside(ev);
            else
                try { Run(ev); }
                catch (Exception e) { throw new EventFailedException(key, e); }
            ran++;
        }
        if (t > S.NowMs) S.NowMs = t;
        if (ran > 0) S.Version++;
        return ran;
    }

    /// <summary>A fault in one event must not stop a world. The fault is on record, and a fleet it concerned goes home.</summary>
    private void SetAside(ScheduledEvent ev)
    {
        Log("event-failed", $"{ev.Kind} for {ev.Ref} failed and was set aside.");
        if (ev.Kind != EventKind.Arrival || !S.Fleets.TryGetValue(ev.Ref, out var f) || f.ArriveMs != ev.DueMs) return;
        if (f.State == FleetState.Outbound) { SendHome(f); return; }
        (f.State, f.DepartMs, f.ArriveMs) = (FleetState.Adrift, Now, Now + B.StrandedRetryMinutes * 60_000L);
        ScheduleArrival(f);
    }

    private ScheduledEvent? TakeDue(long t)
    {
        var best = -1;
        for (var i = 0; i < S.Events.Count; i++)
        {
            var e = S.Events[i];
            if (e.DueMs > t) continue;
            if (best < 0 || Compare(e, S.Events[best]) < 0) best = i;
        }
        if (best < 0) return null;
        var ev = S.Events[best];
        S.Events.RemoveAt(best);
        return ev;
    }

    private static int Compare(ScheduledEvent a, ScheduledEvent b)
    {
        var c = a.DueMs.CompareTo(b.DueMs);
        if (c == 0) c = a.Priority.CompareTo(b.Priority);
        return c != 0 ? c : a.Seq.CompareTo(b.Seq);
    }

    private void Schedule(EventKind kind, long dueMs, string reference, string? token = null, int? priority = null, long? seq = null) =>
        S.Events.Add(new ScheduledEvent
        {
            Kind = kind, DueMs = dueMs, Ref = reference, Token = token, Seq = seq ?? S.NextSeq++,
            Priority = priority ?? kind switch
            {
                EventKind.RingStep => 10,
                EventKind.Detection or EventKind.UnrestEnd => 20,
                EventKind.StructureDone or EventKind.ShipDone => 30,
                EventKind.Arrival => 40,
                EventKind.ContestDecided => 50,
                EventKind.OccupationDone => 60,
                EventKind.VictoryCheck => 70,
                _ => 90,
            },
        });

    private void Run(ScheduledEvent ev)
    {
        switch (ev.Kind)
        {
            case EventKind.RingStep: OnRingStep(ev); break;
            case EventKind.StructureDone: OnStructureDone(ev); break;
            case EventKind.ShipDone: OnShipDone(ev); break;
            case EventKind.UnrestEnd: OnUnrestEnd(ev); break;
            case EventKind.Arrival: OnArrival(ev); break;
            case EventKind.Detection: OnDetection(ev); break;
            case EventKind.ContestDecided: OnContestDecided(ev); break;
            case EventKind.OccupationDone: OnOccupationDone(ev); break;
            case EventKind.VictoryCheck: OnVictoryCheck(ev); break;
            case EventKind.RivalThink: OnRivalThink(ev); break;
        }
    }

    private void OnRingStep(ScheduledEvent ev)
    {
        var ring = int.Parse(ev.Ref);
        Schedule(EventKind.RingStep, ev.DueMs + Orbits.PeriodMs(S, ring), ev.Ref);
    }

    /// <summary>Applies one command at the current world time. Call AdvanceTo first.</summary>
    public CommandResult Execute(string playerId, string type, JsonElement payload)
    {
        if (!S.Players.TryGetValue(playerId, out var me)) return new(false, "not_a_member", "You are not part of this world.");
        try
        {
            var result = type switch
            {
                "build.enqueue" => EnqueueBuild(me, Read<BuildPayload>(payload)),
                "ship.enqueue" => EnqueueShips(me, Read<ShipPayload>(payload)),
                "fleet.launch" => Launch(me, Read<LaunchPayload>(payload)),
                "fleet.recall" => Recall(me, Read<RecallPayload>(payload)),
                "rest.set" => SetRest(me, Read<RestPayload>(payload)),
                "seen" => MarkSeen(me, Read<SeenPayload>(payload)),
                "guide" => SetGuide(me, Read<GuidePayload>(payload)),
                _ when type.StartsWith("alliance.", StringComparison.Ordinal) || type.StartsWith("sos.", StringComparison.Ordinal) => AllianceCommand(me, type, payload),
                _ => throw new RuleException("unknown_command", "That order is not recognised."),
            };
            S.Version++;
            return result;
        }
        catch (RuleException e) { return new(false, e.Code, e.Message); }
    }

    public static T Read<T>(JsonElement payload)
    {
        try
        {
            return payload.Deserialize<T>(SimJson.Options) ?? throw new RuleException("bad_payload", "The order was empty.");
        }
        catch (JsonException) { throw new RuleException("bad_payload", "The order could not be read."); }
    }

    private static CommandResult Ok(string message, object? data = null) => new(true, "ok", message, data);

    private CommandResult MarkSeen(Player me, SeenPayload p) { me.SeenMs = Math.Clamp(p.ThroughMs, me.SeenMs, Now); return Ok("Noted."); }
    private CommandResult SetGuide(Player me, GuidePayload p) { me.GuideStep = Math.Clamp(p.Step, 0, 99); return Ok("Noted."); }

    public Site SiteOf(string? id) =>
        id is not null && S.Sites.TryGetValue(id, out var site) ? site : throw new RuleException("no_such_site", "There is no such site.");

    private Site OwnedColony(Player me, string? id)
    {
        var site = SiteOf(id);
        if (site.OwnerId != me.Id || site.Colony is null) throw new RuleException("not_yours", $"{site.Name} is not your colony.");
        if (site.Occupation is not null) throw new RuleException("occupied", $"{site.Name} is occupied. Nothing can be ordered there until the occupation ends.");
        return site;
    }

    internal IEnumerable<Site> ColoniesOf(string playerId) => S.Sites.Values.Where(s => s.OwnerId == playerId);
    internal bool Allied(string? a, string? b) =>
        a is not null && b is not null && a != b && S.Players[a].AllianceId is { } x && x == S.Players[b].AllianceId;
    internal bool Friendly(string? a, string? b) => a is not null && (a == b || Allied(a, b));
    internal string NameOf(string? playerId) => playerId is null ? "Independent" : S.Players[playerId].Name;

    private void Tell(string? playerId, string kind, string text, string? siteId = null, string? reportId = null, string? fleetId = null)
    {
        if (playerId is not null) Out.Notices.Add(new Notice(playerId, Now, kind, text, siteId, reportId, fleetId));
    }

    private void Log(string kind, string text, string? playerId = null, string? siteId = null, string? fleetId = null) =>
        Out.Ledger.Add(new LedgerEntry(Now, kind, playerId, siteId, fleetId, text));

    private string AddReport(string kind, string? siteId, IEnumerable<string?> audience, string title, object body)
    {
        var id = S.MakeId("R");
        Out.Reports.Add(new Report(id, kind, Now, siteId, audience.OfType<string>().Distinct().ToList(), title, body));
        return id;
    }
}

/// <summary>An event threw. The state it was working on is half changed and must be thrown away.</summary>
public sealed class EventFailedException(string key, Exception inner) : Exception($"Event {key} failed: {inner.Message}", inner)
{
    public string Key { get; } = key;
}

public sealed record BuildPayload(string? SiteId, string? Structure);
public sealed record ShipPayload(string? SiteId, string? Ship, int Count);
public sealed record CargoPayload(int Alloy, int Propellant);
public sealed record LaunchPayload(string? OriginId, string? TargetId, Mission Mission, Side Side, Dictionary<string, int>? Ships, CargoPayload? Cargo, string? LaneKey, string? SosId);
public sealed record RecallPayload(string? FleetId);
public sealed record RestPayload(int? StartHourUtc);
public sealed record SeenPayload(long ThroughMs);
public sealed record GuidePayload(int Step);
