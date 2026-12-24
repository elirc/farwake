using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Farwake.Sim;

public static class SimJson
{
    /// <summary>Compact, camelCase, stable member order. The same state always serialises to the same bytes.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };
}

public static class Structure
{
    public const string Mine = "mine", Refinery = "refinery", Depot = "depot", Shipyard = "shipyard", Sensor = "sensor", Spire = "spire";
    public static readonly string[] All = [Mine, Refinery, Depot, Shipyard, Sensor, Spire];
}

public static class Ship
{
    public const string Scout = "scout", Interceptor = "interceptor", Raider = "raider", Hauler = "hauler", Anchor = "anchor";
    public static readonly string[] All = [Scout, Interceptor, Raider, Hauler, Anchor];
}

/// <summary>Fixed point: one unit is 3,600,000 so a per-hour rate times milliseconds is exact.</summary>
public static class Fx
{
    public const long One = 3_600_000;
    public static long Of(long units) => units * One;
    public static int Floor(long fx) => (int)(fx / One);
}

public enum SiteKind { Outpost, Settlement, Berth, Player }
public enum Mission { Scout, Raid, Conquest, Reinforce, Supply }
public enum Side { Owner, Occupier }
public enum FleetState { Outbound, Returning, Support, Occupying, Relief, Adrift }
public enum EventKind { RingStep, Detection, UnrestEnd, StructureDone, ShipDone, Arrival, ContestDecided, OccupationDone, VictoryCheck, RivalThink }

public sealed class WorldState
{
    public int Schema { get; set; } = 1;
    public string Name { get; set; } = "";
    public ulong Seed { get; set; }
    public bool Sandbox { get; set; }
    /// <summary>Whether owners' daily rest windows apply. Off in sandboxes.</summary>
    public bool RestWindows { get; set; } = true;
    /// <summary>Offset of world time zero from UTC midnight, used only for rest windows.</summary>
    public long UtcMidnightOffsetMs { get; set; }
    public long NowMs { get; set; }
    public long NextSeq { get; set; } = 1;
    public long NextId { get; set; } = 1;
    public long Version { get; set; } = 1;
    public Balance Balance { get; set; } = Balance.Default;
    /// <summary>What the world began with, once a host has changed something. Null until then.</summary>
    public Balance? BaseBalance { get; set; }
    public Tuning? Tuning { get; set; }
    /// <summary>Rises with every change of the numbers, so that browsers know to fetch them again.</summary>
    public int RulesRevision { get; set; }
    public int[] RingOffsets { get; set; } = [0, 0, 0];
    public SortedDictionary<string, Site> Sites { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, Player> Players { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, Fleet> Fleets { get; set; } = new(IdOrder.Instance);
    public SortedDictionary<string, Alliance> Alliances { get; set; } = new(IdOrder.Instance);
    public List<ScheduledEvent> Events { get; set; } = [];
    public VictoryState Victory { get; set; } = new();
    /// <summary>Ship accounting for invariant checks: created, lost and anchors consumed.</summary>
    public SortedDictionary<string, long> ShipsCreated { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, long> ShipsLost { get; set; } = new(StringComparer.Ordinal);

    public string MakeId(string prefix) => prefix + NextId++;
    public string Serialize() => JsonSerializer.Serialize(this, SimJson.Options);

    public static WorldState Deserialize(string json)
    {
        var state = JsonSerializer.Deserialize<WorldState>(json, SimJson.Options)!;
        if (state.Schema != 1) throw new InvalidOperationException($"Save schema {state.Schema} is not supported by this build.");
        // JSON deserialisation builds default-ordered dictionaries, so restore the orderings the rules rely on.
        state.Sites = new(state.Sites, StringComparer.Ordinal);
        state.Players = new(state.Players, StringComparer.Ordinal);
        state.Fleets = new(state.Fleets, IdOrder.Instance);
        state.Alliances = new(state.Alliances, IdOrder.Instance);
        return state;
    }
}

/// <summary>F2 before F10.</summary>
public sealed class IdOrder : IComparer<string>
{
    public static readonly IdOrder Instance = new();
    public int Compare(string? a, string? b)
    {
        if (a is null || b is null) return string.CompareOrdinal(a, b);
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }
}

public sealed class Site
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Ring { get; set; }
    public int Index { get; set; }
    public string Trait { get; set; } = "plain";
    public bool Relay { get; set; }
    public SiteKind Kind { get; set; }
    public string? OwnerId { get; set; }
    /// <summary>Null on an outpost: nothing is built there yet.</summary>
    public Colony? Colony { get; set; }
    public Occupation? Occupation { get; set; }
    /// <summary>Captains who gave up an occupation here, and until when they and their allies may not begin another.</summary>
    public SortedDictionary<string, long>? Withdrew { get; set; }
}

public sealed class Colony
{
    public long SettledMs { get; set; }
    public long AlloyFx { get; set; }
    public long PropellantFx { get; set; }
    public SortedDictionary<string, int> Levels { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Garrison { get; set; } = new(StringComparer.Ordinal);
    public List<BuildItem> Builds { get; set; } = [];
    public List<ShipItem> Yard { get; set; } = [];
    public long? UnrestUntilMs { get; set; }
    public long? GraceUntilMs { get; set; }
    public long AcquiredMs { get; set; }

    public int Level(string structure) => Levels.GetValueOrDefault(structure);
}

/// <summary>Only the head of a queue runs. DueMs is null while it waits or is suspended; RemainingMs is then authoritative.</summary>
public sealed class BuildItem
{
    public string Id { get; set; } = "";
    public string Structure { get; set; } = "";
    public int ToLevel { get; set; }
    public long RemainingMs { get; set; }
    public long? DueMs { get; set; }
}

/// <summary>Ships leave the yard one at a time. RemainingMs is for the ship on the slip.</summary>
public sealed class ShipItem
{
    public string Id { get; set; } = "";
    public string Ship { get; set; } = "";
    public int Count { get; set; }
    public long RemainingMs { get; set; }
    public long? DueMs { get; set; }
}

public sealed class Occupation
{
    public string Id { get; set; } = "";
    public string OccupierId { get; set; } = "";
    public long StartedMs { get; set; }
    public long RequiredMs { get; set; }
    public long ElapsedMs { get; set; }
    /// <summary>Set unless contested. Rest hours after this moment do not count.</summary>
    public long? RunningSinceMs { get; set; }
    public long? ContestedUntilMs { get; set; }
    /// <summary>Taken once at the start so equal-time completions resolve in the order the occupations began.</summary>
    public long Seq { get; set; }
    /// <summary>The owner's rest window copied at the start; null when none applies.</summary>
    public int? RestStartHour { get; set; }
}

public sealed class Fleet
{
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string OriginId { get; set; } = "";
    public string TargetId { get; set; } = "";
    public Mission Mission { get; set; }
    public Side Side { get; set; } = Side.Owner;
    public FleetState State { get; set; }
    public SortedDictionary<string, int> Ships { get; set; } = new(StringComparer.Ordinal);
    public int Alloy { get; set; }
    public int Propellant { get; set; }
    public List<string> Path { get; set; } = [];
    public long DepartMs { get; set; }
    public long ArriveMs { get; set; }
    /// <summary>Time the outward trip took; the wake home takes exactly this long.</summary>
    public long WakeMs { get; set; }
    /// <summary>Where on Path a homeward leg starts, in thousandths. Only affects drawing.</summary>
    public int FromPermille { get; set; }
    public bool Detected { get; set; }
    /// <summary>Whether whoever occupies the target has been told this fleet is coming.</summary>
    public bool Sighted { get; set; }
    public string? SosId { get; set; }
}

public sealed class Player
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Colour { get; set; }
    public bool Rival { get; set; }
    /// <summary>A named seat waiting for a person. It holds its colonies but gives no orders.</summary>
    public bool Vacant { get; set; }
    /// <summary>Present while a bot stands in for a person. See Bots.cs.</summary>
    public BotPlan? Bot { get; set; }
    /// <summary>A person has played this seat. What they and their allies knew must not pass to a bot, through which the host can look.</summary>
    public bool HeldByPerson { get; set; }
    public string HomeId { get; set; } = "";
    public long JoinedMs { get; set; }
    public long ProtectedUntilMs { get; set; }
    public int? RestStartHour { get; set; }
    public int? PendingRestStartHour { get; set; }
    public long? PendingRestFromMs { get; set; }
    public string? AllianceId { get; set; }
    public long AllianceBarredUntilMs { get; set; }
    /// <summary>Former allies and when the truce with each ends.</summary>
    public SortedDictionary<string, long> Truces { get; set; } = new(StringComparer.Ordinal);
    public long SeenMs { get; set; }
    public int GuideStep { get; set; }
    public SortedDictionary<string, Intel> Intel { get; set; } = new(StringComparer.Ordinal);
}

public sealed class Intel
{
    public long AtMs { get; set; }
    public string? OwnerId { get; set; }
    public SortedDictionary<string, int> Ships { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Levels { get; set; } = new(StringComparer.Ordinal);
    public int Alloy { get; set; }
    public int Propellant { get; set; }
    /// <summary>Total guard then, bonuses included.</summary>
    public int Guard { get; set; }
}

public enum Role { Leader, Officer, Member }

public sealed class Alliance
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tag { get; set; } = "";
    public List<AllianceMember> Members { get; set; } = [];
    public List<AllianceInvite> Invites { get; set; } = [];
    public List<ChatLine> Channel { get; set; } = [];
    public List<MapPing> Pings { get; set; } = [];
    public Rally? Rally { get; set; }
    public List<Sos> Sos { get; set; } = [];
}

public sealed class AllianceMember
{
    public string PlayerId { get; set; } = "";
    public Role Role { get; set; }
    public long JoinedMs { get; set; }
}

public sealed class AllianceInvite { public string PlayerId { get; set; } = ""; public string ById { get; set; } = ""; public long AtMs { get; set; } }
public sealed class ChatLine { public string Id { get; set; } = ""; public string? ById { get; set; } public long AtMs { get; set; } public string Text { get; set; } = ""; }
public sealed class MapPing { public string Id { get; set; } = ""; public string ById { get; set; } = ""; public string SiteId { get; set; } = ""; public string Kind { get; set; } = "watch"; public string Note { get; set; } = ""; public long AtMs { get; set; } }
public sealed class Rally { public string ById { get; set; } = ""; public string SiteId { get; set; } = ""; public long ArriveByMs { get; set; } public string Note { get; set; } = ""; public long AtMs { get; set; } }

public sealed class Sos
{
    public string Id { get; set; } = "";
    public string ById { get; set; } = "";
    public string SiteId { get; set; } = "";
    public Side Side { get; set; }
    public long DeadlineMs { get; set; }
    public string Note { get; set; } = "";
    public long AtMs { get; set; }
    public List<Pledge> Pledges { get; set; } = [];
}

public sealed class Pledge { public string PlayerId { get; set; } = ""; public string SiteId { get; set; } = ""; public long EtaMs { get; set; } public long AtMs { get; set; } }

public sealed class VictoryState
{
    /// <summary>"a:A1" for an alliance or "p:id" for a lone player holding every relay.</summary>
    public string? Holder { get; set; }
    public long ElapsedMs { get; set; }
    public long? RunningSinceMs { get; set; }
    public string? Winner { get; set; }
    public string? WinnerName { get; set; }
    public long? WonMs { get; set; }
}

public sealed class ScheduledEvent
{
    public long DueMs { get; set; }
    public int Priority { get; set; }
    public long Seq { get; set; }
    public EventKind Kind { get; set; }
    /// <summary>The site, fleet or player concerned.</summary>
    public string Ref { get; set; } = "";
    /// <summary>The queue item or occupation this was scheduled for. A mismatch means the event is stale.</summary>
    public string? Token { get; set; }
}
