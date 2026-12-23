using System.Text;
using System.Text.Json;

namespace Farwake.Sim;

public sealed record AlliancePayload(string? Name, string? Tag, string? PlayerId, string? AllianceId, Role? Role, string? Text, string? SiteId, string? Kind, string? Note,
    string? PingId, long? ArriveByMs);
public sealed record SosPayload(string? SosId, string? SiteId, string? Note, long? EtaMs);

/// <summary>Membership, the channel, map marks and calls for help. CONTRACTS.md section 11.</summary>
public sealed partial class Simulation
{
    public const int MaxText = 400, KeepLines = 200, KeepPings = 30, MaxOpenSos = 20;
    public static readonly string[] PingKinds = ["watch", "defend", "strike", "scout"];
    private const long FarthestPlanMs = 7 * Day;

    private CommandResult AllianceCommand(Player me, string type, JsonElement payload)
    {
        if (type.StartsWith("sos.", StringComparison.Ordinal))
        {
            var s = Read<SosPayload>(payload);
            return type switch
            {
                "sos.raise" => RaiseSos(me, s),
                "sos.pledge" => PledgeSos(me, s),
                "sos.close" => CloseSos(me, s),
                _ => throw new RuleException("unknown_command", "That order is not recognised."),
            };
        }
        var p = Read<AlliancePayload>(payload);
        return type switch
        {
            "alliance.create" => CreateAlliance(me, p),
            "alliance.invite" => InvitePlayer(me, p),
            "alliance.accept" => AcceptInvite(me, p),
            "alliance.decline" => DeclineInvite(me, p),
            "alliance.leave" => LeaveAlliance(me),
            "alliance.kick" => KickMember(me, p),
            "alliance.role" => SetRole(me, p),
            "alliance.say" => Say(me, p),
            "alliance.ping" => PlacePing(me, p),
            "alliance.unping" => RemovePing(me, p),
            "alliance.rally" => SetRally(me, p),
            "alliance.unrally" => ClearRally(me),
            _ => throw new RuleException("unknown_command", "That order is not recognised."),
        };
    }

    // ---- Lookups. Another alliance's things are always "no such thing", so ids cannot be probed. ----

    private Alliance AllianceOf(Player me) => me.AllianceId is { } id ? S.Alliances[id] : throw new RuleException("no_alliance", "You are not in an alliance.");
    private static AllianceMember MemberOf(Alliance a, string? playerId) =>
        a.Members.FirstOrDefault(m => m.PlayerId == playerId) ?? throw new RuleException("not_a_comrade", "That captain is not in your alliance.");
    private static bool Commands(Alliance a, Player me) => MemberOf(a, me.Id).Role != Role.Member;
    private static void RequireOfficer(Alliance a, Player me, string what)
    {
        if (!Commands(a, me)) throw new RuleException("not_allowed", $"Only the leader and officers can {what}.");
    }

    // ---- Text ----

    /// <summary>One plain line: control and text-direction characters go, white space becomes single spaces.</summary>
    internal static string CleanText(string? text)
    {
        var clean = new StringBuilder();
        foreach (var c in text ?? "")
        {
            if (char.IsWhiteSpace(c)) { if (clean.Length > 0 && clean[^1] != ' ') clean.Append(' '); }
            else if (!char.IsControl(c) && c is not ((>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u200B' or '\uFEFF')) clean.Append(c);
        }
        return clean.ToString().TrimEnd();
    }

    private static string Note(string? text)
    {
        var clean = CleanText(text);
        return clean.Length <= MaxText ? clean : throw new RuleException("too_long", $"Keep it to {MaxText} characters. This is {clean.Length}.");
    }

    private void Post(Alliance a, string? byId, string text)
    {
        a.Channel.Add(new ChatLine { Id = S.MakeId("L"), ById = byId, AtMs = Now, Text = text });
        if (a.Channel.Count > KeepLines) a.Channel.RemoveRange(0, a.Channel.Count - KeepLines);
    }

    // ---- Joining ----

    private void RequireFree(Player me)
    {
        if (me.AllianceId is not null) throw new RuleException("in_alliance", "You are already in an alliance. Leave it first.");
        if (me.AllianceBarredUntilMs > Now)
            throw new RuleException("barred", $"You left an alliance recently. You can join or found another in {Span(me.AllianceBarredUntilMs - Now + 59_999)}.");
    }

    private CommandResult CreateAlliance(Player me, AlliancePayload p)
    {
        RequireFree(me);
        string name = CleanText(p.Name), tag = (p.Tag ?? "").Trim().ToUpperInvariant();
        if (name.Length is < 3 or > 24) throw new RuleException("bad_name", "Alliance names are 3 to 24 characters.");
        if (tag.Length is < 2 or > 4 || !tag.All(char.IsAsciiLetterOrDigit)) throw new RuleException("bad_tag", "Tags are 2 to 4 letters or digits.");
        if (S.Alliances.Values.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) throw new RuleException("name_taken", "Another alliance here already has that name.");
        if (S.Alliances.Values.Any(a => a.Tag == tag)) throw new RuleException("tag_taken", "Another alliance here already uses that tag.");

        var made = new Alliance { Id = S.MakeId("A"), Name = name, Tag = tag };
        S.Alliances.Add(made.Id, made);
        Enrol(made, me, Role.Leader);
        Post(made, null, $"{me.Name} founded {name}.");
        Log("alliance", $"{me.Name} founded {name} [{tag}].", me.Id);
        TouchVictory();
        return Ok($"{name} is founded. Invite someone.", new { allianceId = made.Id });
    }

    private void Enrol(Alliance a, Player p, Role role)
    {
        foreach (var other in S.Alliances.Values) other.Invites.RemoveAll(i => i.PlayerId == p.Id);
        a.Members.Add(new AllianceMember { PlayerId = p.Id, Role = role, JoinedMs = Now });
        p.AllianceId = a.Id;
    }

    private void RequireRoom(Alliance a)
    {
        if (a.Members.Count >= B.AllianceMax) throw new RuleException("full", $"{a.Name} is full. An alliance has at most {B.AllianceMax} members.");
    }

    private CommandResult InvitePlayer(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        RequireOfficer(a, me, "invite");
        if (p.PlayerId is null || !S.Players.TryGetValue(p.PlayerId, out var guest)) throw new RuleException("no_such_player", "There is no such captain here.");
        if (guest.AllianceId is not null) throw new RuleException("in_alliance", guest.AllianceId == a.Id ? $"{guest.Name} is already with you." : $"{guest.Name} belongs to another alliance.");
        if (guest.Rival || guest.Vacant) throw new RuleException("nobody_there", $"{guest.Name} has nobody at the helm who could answer.");
        if (a.Invites.Any(i => i.PlayerId == guest.Id)) throw new RuleException("already_invited", $"{guest.Name} already has your invitation.");
        RequireRoom(a);

        a.Invites.Add(new AllianceInvite { PlayerId = guest.Id, ById = me.Id, AtMs = Now });
        Post(a, null, $"{me.Name} invited {guest.Name}.");
        Tell(guest.Id, "invite", $"{me.Name} invites you to join {a.Name} [{a.Tag}].");
        return Ok($"{guest.Name} is invited.");
    }

    private Alliance InvitedBy(Player me, string? allianceId) =>
        allianceId is not null && S.Alliances.TryGetValue(allianceId, out var a) && a.Invites.Any(i => i.PlayerId == me.Id) ? a
            : throw new RuleException("no_such_invite", "That invitation is no longer open.");

    private CommandResult AcceptInvite(Player me, AlliancePayload p)
    {
        var a = InvitedBy(me, p.AllianceId);
        RequireFree(me);
        RequireRoom(a);
        foreach (var site in S.Sites.Values)
        {
            if (site.Occupation is not { } o || site.OwnerId is not { } owner) continue;
            var foe = owner == me.Id ? o.OccupierId : o.OccupierId == me.Id ? owner : null;
            if (foe is not null && S.Players[foe].AllianceId == a.Id)
                throw new RuleException("at_war", $"You and {NameOf(foe)} are fighting over {site.Name}. That occupation has to end before you can be allies.");
        }

        Enrol(a, me, Role.Member);
        Post(a, null, $"{me.Name} joined.");
        TellAllies(me.Id, "joined", $"{me.Name} joined {a.Name}.", null);
        Log("alliance", $"{me.Name} joined {a.Name}.", me.Id);
        TouchVictory();
        return Ok($"You are with {a.Name} now. You see what they see.");
    }

    private CommandResult DeclineInvite(Player me, AlliancePayload p)
    {
        var a = InvitedBy(me, p.AllianceId);
        a.Invites.RemoveAll(i => i.PlayerId == me.Id);
        Post(a, null, $"{me.Name} declined the invitation.");
        return Ok($"You declined {a.Name}.");
    }

    // ---- Parting ----

    private CommandResult LeaveAlliance(Player me)
    {
        var a = AllianceOf(me);
        Part(a, me);
        Post(a, null, $"{me.Name} left.");
        foreach (var m in a.Members) Tell(m.PlayerId, "left", $"{me.Name} left {a.Name}. A truce holds between you for {B.AllianceRejoinHours} hours.");
        Log("alliance", $"{me.Name} left {a.Name}.", me.Id);
        return Ok($"You left {a.Name}. Ships you had lent each other are going home, and a truce holds for {B.AllianceRejoinHours} hours.");
    }

    private CommandResult KickMember(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        RequireOfficer(a, me, "remove members");
        var target = MemberOf(a, p.PlayerId);
        if (target.PlayerId == me.Id) throw new RuleException("yourself", "To go yourself, leave the alliance.");
        if (target.Role != Role.Member && MemberOf(a, me.Id).Role != Role.Leader) throw new RuleException("not_allowed", "Only the leader can remove an officer, and nobody can remove the leader.");
        var gone = S.Players[target.PlayerId];
        Part(a, gone);
        Post(a, null, $"{me.Name} removed {gone.Name}.");
        Tell(gone.Id, "kicked", $"{me.Name} removed you from {a.Name}. A truce holds between you and its members for {B.AllianceRejoinHours} hours.");
        foreach (var m in a.Members) Tell(m.PlayerId, "left", $"{gone.Name} was removed from {a.Name}. A truce holds between you for {B.AllianceRejoinHours} hours.");
        Log("alliance", $"{me.Name} removed {gone.Name} from {a.Name}.", me.Id);
        return Ok($"{gone.Name} is no longer in {a.Name}.");
    }

    internal bool AtTruce(string? a, string? b) => a is not null && b is not null && a != b && S.Players[a].Truces.GetValueOrDefault(b) > Now;

    /// <summary>Everything that ends when two sides stop being allies, in one step: rank, truces, calls for help and every ship lent across the split.</summary>
    private void Part(Alliance a, Player leaver)
    {
        var was = MemberOf(a, leaver.Id).Role;
        a.Members.RemoveAll(m => m.PlayerId == leaver.Id);
        leaver.AllianceId = null;
        var until = leaver.AllianceBarredUntilMs = Now + B.AllianceRejoinHours * 3_600_000L;
        foreach (var m in a.Members) { Truce(leaver, m.PlayerId, until); Truce(S.Players[m.PlayerId], leaver.Id, until); }

        a.Invites.RemoveAll(i => i.ById == leaver.Id);
        a.Pings.RemoveAll(x => x.ById == leaver.Id);
        if (a.Rally?.ById == leaver.Id) a.Rally = null;
        a.Sos.RemoveAll(s => s.ById == leaver.Id);
        foreach (var s in a.Sos) s.Pledges.RemoveAll(x => x.PlayerId == leaver.Id);

        if (a.Members.Count == 0) S.Alliances.Remove(a.Id);
        else if (was == Role.Leader)
        {
            // Members are listed in the order they joined, so the first of the earliest is the longest-serving.
            var heir = a.Members.OrderBy(m => m.Role == Role.Officer ? 0 : 1).ThenBy(m => m.JoinedMs).First();
            heir.Role = Role.Leader;
            Post(a, null, $"{NameOf(heir.PlayerId)} leads {a.Name} now.");
            Tell(heir.PlayerId, "leader", $"You lead {a.Name} now.");
        }

        RecallAcross(leaver.Id, [.. a.Members.Select(m => m.PlayerId)]);
        TouchVictory();
    }

    private void Truce(Player p, string with, long until)
    {
        foreach (var over in p.Truces.Where(t => t.Value <= Now).Select(t => t.Key).ToList()) p.Truces.Remove(over);
        p.Truces[with] = until;
    }

    /// <summary>Sends home every fleet one side had placed, or was sending, at the other's service. Politics can do what a recall cannot: empty a contested orbit.</summary>
    private void RecallAcross(string leaver, HashSet<string> former)
    {
        bool Split(string? x, string? y) => x is not null && y is not null && (x == leaver && former.Contains(y) || y == leaver && former.Contains(x));
        foreach (var f in S.Fleets.Values.ToList())
        {
            var site = S.Sites[f.TargetId];
            string? owner = site.OwnerId, occupier = site.Occupation?.OccupierId;
            switch (f.State)
            {
                case FleetState.Support or FleetState.Relief when Split(f.OwnerId, owner):
                case FleetState.Occupying when Split(f.OwnerId, occupier):
                    TurnedAway(f, "you are no longer allies.");
                    break;
                case FleetState.Outbound when f.Mission switch
                {
                    Mission.Supply => Split(f.OwnerId, owner),
                    Mission.Reinforce => Split(f.OwnerId, f.Side == Side.Owner ? owner : occupier ?? owner),
                    // Launched before they were allies, or at a third party whose orbit the other now holds.
                    Mission.Raid or Mission.Conquest => Split(f.OwnerId, owner) || Split(f.OwnerId, occupier),
                    _ => false,
                }:
                    TurnRound(f);
                    Tell(f.OwnerId, "turned", $"Fleet {f.Id} turned round on its way to {site.Name}: the alliance is over.", site.Id, fleetId: f.Id);
                    Log("turned", $"{f.Id} turned round: alliance ended.", f.OwnerId, site.Id, f.Id);
                    break;
            }
        }
        foreach (var site in S.Sites.Values) EndEmptyContest(site);
    }

    /// <summary>A contest needs somebody left who can fight for the owner. Without them the clock resumes where it stopped.</summary>
    private void EndEmptyContest(Site site)
    {
        if (site.Occupation is not { ContestedUntilMs: not null } || ReliefForces(site).Any(f => StrikeOf(f.Ships) > 0)) return;
        foreach (var f in ReliefForces(site).ToList()) TurnedAway(f, "no warship is left to fight beside.");
        RunClock(site);
        TellOrbit(site, "contest-over", $"The relief of {site.Name} has gone. The orbit is no longer contested and the occupation clock is running again.");
        Log("contest-over", $"No relief left at {site.Name}. The clock resumed.", site.Occupation.OccupierId, site.Id);
    }

    private CommandResult SetRole(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        var mine = MemberOf(a, me.Id);
        if (mine.Role != Role.Leader) throw new RuleException("not_allowed", "Only the leader sets roles.");
        var target = MemberOf(a, p.PlayerId);
        if (p.Role is not { } role || !Enum.IsDefined(role)) throw new RuleException("bad_role", "Roles are leader, officer and member.");
        if (target == mine) throw new RuleException("yourself", "Make somebody else the leader first.");
        if (target.Role == role) return Ok("Nothing to change.");

        target.Role = role;
        if (role == Role.Leader) mine.Role = Role.Officer;
        var what = role switch { Role.Leader => "the leader", Role.Officer => "an officer", _ => "a member" };
        Post(a, null, $"{me.Name} made {NameOf(target.PlayerId)} {what}.");
        Tell(target.PlayerId, "role", $"You are now {what} of {a.Name}.");
        return Ok($"{NameOf(target.PlayerId)} is now {what}.");
    }

    // ---- Channel and marks ----

    private CommandResult Say(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        var text = Note(p.Text);
        if (text.Length == 0) throw new RuleException("empty", "Write something first.");
        Post(a, me.Id, text);
        return Ok("Sent.");
    }

    private CommandResult PlacePing(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        var site = SiteOf(p.SiteId);
        var kind = p.Kind ?? "watch";
        if (!PingKinds.Contains(kind)) throw new RuleException("bad_ping", $"Marks are {string.Join(", ", PingKinds)}.");
        var note = Note(p.Note);
        a.Pings.RemoveAll(x => x.SiteId == site.Id && x.ById == me.Id);
        a.Pings.Add(new MapPing { Id = S.MakeId("P"), ById = me.Id, SiteId = site.Id, Kind = kind, Note = note, AtMs = Now });
        if (a.Pings.Count > KeepPings) a.Pings.RemoveRange(0, a.Pings.Count - KeepPings);
        return Ok($"{site.Name} is marked for your allies.");
    }

    private CommandResult RemovePing(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        var ping = a.Pings.FirstOrDefault(x => x.Id == p.PingId) ?? throw new RuleException("no_such_ping", "That mark is already gone.");
        if (ping.ById != me.Id) RequireOfficer(a, me, "remove other captains' marks");
        a.Pings.Remove(ping);
        return Ok("Mark removed.");
    }

    private CommandResult SetRally(Player me, AlliancePayload p)
    {
        var a = AllianceOf(me);
        RequireOfficer(a, me, "set the rally");
        var site = SiteOf(p.SiteId);
        if (p.ArriveByMs is not { } by || by <= Now || by > Now + FarthestPlanMs) throw new RuleException("bad_time", "Choose an arrival time within the next seven days.");
        var note = Note(p.Note);
        a.Rally = new Rally { ById = me.Id, SiteId = site.Id, ArriveByMs = by, Note = note, AtMs = Now };
        Post(a, null, $"{me.Name} called a rally at {site.Name}.");
        TellAllies(me.Id, "rally", $"{me.Name} calls you to rally at {site.Name} within {Span(by - Now)}.", site.Id);
        return Ok($"Rally set at {site.Name}.");
    }

    private CommandResult ClearRally(Player me)
    {
        var a = AllianceOf(me);
        RequireOfficer(a, me, "clear the rally");
        if (a.Rally is null) throw new RuleException("no_rally", "There is no rally to clear.");
        a.Rally = null;
        return Ok("Rally cleared.");
    }

    // ---- SOS ----

    /// <summary>
    /// Why help is still needed and by when, worked out from the orbit as it is now; null once the cause is over. Nothing is scheduled to close an SOS:
    /// views and the planner ask this, so a stale one is never shown, and the next SOS order drops it from the save.
    /// </summary>
    /// <param name="Before">True when arriving in the same instant is not surely enough: incoming relief would land ahead of the occupier's friends.</param>
    internal sealed record Need(string Cause, long DeadlineMs, bool Before);

    internal Need? NeedOf(string playerId, Side side, Site site)
    {
        var o = site.Occupation;
        if (side == Side.Owner)
        {
            if (site.OwnerId != playerId) return null;
            if (o is not null) return Friendly(o.OccupierId, playerId) ? null : o.ContestedUntilMs is { } c ? new("contested", c, false) : new("occupied", ProjectOccupationEnd(site)!.Value, false);
            var first = S.Fleets.Values.Where(f => f.TargetId == site.Id && f is { State: FleetState.Outbound, Detected: true } && !Friendly(f.OwnerId, playerId)).Min(f => (long?)f.ArriveMs);
            return first is { } t ? new("incoming", t, false) : null;
        }
        if (o?.OccupierId != playerId) return null;
        var decided = o.ContestedUntilMs;
        var seen = S.Fleets.Values.Where(f => f.TargetId == site.Id && f.State == FleetState.Outbound && !Friendly(f.OwnerId, playerId) && f.ArriveMs - Now <= B.OccupierSightMinutes * 60_000L)
            .Min(f => (long?)f.ArriveMs);
        if (decided is { } d && (seen is null || d <= seen)) return new("contested", d, false);
        return seen is { } s ? new("incoming", s, true) : new("holding", ProjectOccupationEnd(site)!.Value, false);
    }

    private Need? NeedOf(Sos s) => NeedOf(s.ById, s.Side, S.Sites[s.SiteId]);

    private void DropClosed(Alliance a) => a.Sos.RemoveAll(s =>
    {
        if (NeedOf(s) is not { } need) return true;
        s.DeadlineMs = need.DeadlineMs;
        return false;
    });

    /// <summary>What members are sent: only calls still open, each with its deadline as things stand now, and no plans whose time has passed.</summary>
    private Alliance AllianceFor(Alliance a) => new()
    {
        Id = a.Id, Name = a.Name, Tag = a.Tag, Members = a.Members, Invites = a.Invites, Channel = a.Channel, Pings = a.Pings,
        Rally = a.Rally?.ArriveByMs > Now ? a.Rally : null,
        Sos = [.. a.Sos.Select(s => (Sos: s, Need: NeedOf(s))).Where(x => x.Need is not null).Select(x => new Sos
        {
            Id = x.Sos.Id, ById = x.Sos.ById, SiteId = x.Sos.SiteId, Side = x.Sos.Side, DeadlineMs = x.Need!.DeadlineMs, Note = x.Sos.Note, AtMs = x.Sos.AtMs,
            Pledges = [.. x.Sos.Pledges.Where(p => p.EtaMs > Now)],
        }).OrderBy(s => s.DeadlineMs)],
    };

    internal Sos? OpenSos(Player me, string? sosId) =>
        me.AllianceId is { } id && S.Alliances[id].Sos.FirstOrDefault(s => s.Id == sosId) is { } sos && NeedOf(sos) is not null ? sos : null;

    private Sos RequireSos(Player me, string? sosId) => OpenSos(me, sosId) ?? throw new RuleException("no_such_sos", "That call for help is over.");

    private CommandResult RaiseSos(Player me, SosPayload p)
    {
        var a = me.AllianceId is null ? throw new RuleException("no_alliance", "You are not in an alliance, so nobody would hear it.") : S.Alliances[me.AllianceId];
        var site = SiteOf(p.SiteId);
        var side = site.OwnerId == me.Id ? Side.Owner : site.Occupation?.OccupierId == me.Id ? Side.Occupier
            : throw new RuleException("not_yours", "You can call for help at your own colonies and at sites you occupy.");
        var need = NeedOf(me.Id, side, site) ?? throw new RuleException("no_threat", $"Nothing threatens {site.Name} that your sensors can see.");
        var note = Note(p.Note);
        DropClosed(a);
        if (a.Sos.FirstOrDefault(s => s.SiteId == site.Id && s.Side == side && s.ById == me.Id) is { } open)
        {
            open.DeadlineMs = need.DeadlineMs;
            if (note.Length > 0) open.Note = note;
            return Ok($"The SOS for {site.Name} is up to date.", new { sosId = open.Id, deadlineMs = open.DeadlineMs });
        }
        if (a.Sos.Count >= MaxOpenSos) throw new RuleException("too_many_sos", $"Your alliance already has {MaxOpenSos} calls open. Close one first.");

        var sos = new Sos { Id = S.MakeId("S"), ById = me.Id, SiteId = site.Id, Side = side, DeadlineMs = need.DeadlineMs, Note = note, AtMs = Now };
        a.Sos.Add(sos);
        var text = $"{me.Name} needs help {(side == Side.Owner ? "defending" : "holding the orbit of")} {site.Name} within {Span(need.DeadlineMs - Now)}.";
        Post(a, null, note.Length > 0 ? $"SOS. {text} \"{note}\"" : $"SOS. {text}");
        TellAllies(me.Id, "sos", text, site.Id);
        Log("sos", text, me.Id, site.Id);
        return Ok($"SOS sent for {site.Name}. Your allies can see it now.", new { sosId = sos.Id, deadlineMs = sos.DeadlineMs });
    }

    /// <summary>An intention, nothing more. Naming no colony takes it back.</summary>
    private CommandResult PledgeSos(Player me, SosPayload p)
    {
        var sos = RequireSos(me, p.SosId);
        if (sos.ById == me.Id) throw new RuleException("own_sos", "This is your own call. Send the ships.");
        if (p.SiteId is null)
        {
            if (sos.Pledges.RemoveAll(x => x.PlayerId == me.Id) == 0) throw new RuleException("no_pledge", "You had promised nothing here.");
            Tell(sos.ById, "pledge", $"{me.Name} can no longer send help to {S.Sites[sos.SiteId].Name}.", sos.SiteId);
            return Ok("You took your promise back.");
        }
        var from = SiteOf(p.SiteId);
        if (from.OwnerId != me.Id) throw new RuleException("not_yours", $"{from.Name} is not your colony.");
        if (p.EtaMs is not { } eta || eta <= Now || eta > Now + FarthestPlanMs) throw new RuleException("bad_time", "Say when they would arrive.");
        sos.Pledges.RemoveAll(x => x.PlayerId == me.Id);
        sos.Pledges.Add(new Pledge { PlayerId = me.Id, SiteId = from.Id, EtaMs = eta, AtMs = Now });
        Tell(sos.ById, "pledge", $"{me.Name} intends to send help to {S.Sites[sos.SiteId].Name} from {from.Name}. Nothing has been launched yet.", sos.SiteId);
        return Ok("Your allies can see that you intend to help. Nothing has been launched.");
    }

    private CommandResult CloseSos(Player me, SosPayload p)
    {
        var sos = RequireSos(me, p.SosId);
        var a = AllianceOf(me);
        if (sos.ById != me.Id) RequireOfficer(a, me, "close another captain's SOS");
        a.Sos.Remove(sos);
        DropClosed(a);
        Post(a, null, $"{me.Name} closed the SOS for {S.Sites[sos.SiteId].Name}.");
        return Ok("SOS closed.");
    }
}
