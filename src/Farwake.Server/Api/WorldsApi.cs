using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Farwake.Server.Data;
using Farwake.Server.Worlds;
using Farwake.Sim;
using Microsoft.EntityFrameworkCore;

namespace Farwake.Server.Api;

public sealed record CreateWorld(string? Name, int Seats, int Rivals, string? CallSign, int? RestStartHourUtc);
public sealed record CreateSandbox(string? Fixture, string? CallSign, int? Bots);
public sealed record CreateInvite(string? SeatId, int MaxUses, int Hours);
public sealed record AcceptInvite(string? CallSign, int? RestStartHourUtc);
public sealed record CommandBody(string? CommandId, string? Type, JsonElement Payload);
public sealed record ClockBody(string? Action, int? Speed, long? Ms);

public sealed record SpawnBots(int Count, string? Name, BotStyle? Style, BotStrength Strength, int EveryMinutes, bool Social, string? SeatId);
public sealed record BotSettings(BotStyle? Style, int? EveryMinutes, bool? Autopilot, bool? Social, int? BuildSpeed, Dictionary<string, Wish>? Wishes);
public sealed record BotOrder(string? Action, string? SiteId, string? Text, int? Count);
public sealed record LevelsBody(string? SiteId, Dictionary<string, int>? Levels);
public sealed record GrantBody(string? SiteId, Dictionary<string, int>? Ships, int Alloy, int Propellant);

public static partial class WorldsApi
{
    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N} '\-\.]{0,22}[\p{L}\p{N}\.]$")] private static partial Regex CallSign();
    [GeneratedRegex(@"^[A-Za-z0-9\-]{8,64}$")] private static partial Regex CommandId();

    private static IResult Json(object? value) => Results.Json(value, SimJson.Options);
    private static string NewId(int bytes = 9) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));
    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static string CleanCallSign(string? s) => s?.Trim() is { } t && CallSign().IsMatch(t) ? t
        : throw new RuleException("bad_name", "Call signs are 2 to 24 letters, digits, spaces, dots, hyphens or apostrophes.");

    public static void MapWorlds(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (RuleException e) { return Accounts.Fail(400, e.Code, e.Message); }
        });

        api.MapGet("/worlds", async (HttpContext http, Db db) =>
        {
            var me = http.User.UserId();
            return Json(await db.Members.Where(m => m.UserId == me).Join(db.Worlds, m => m.WorldId, w => w.Id, (m, w) => new
            {
                w.Id, w.Name, w.Sandbox, w.Fixture, host = w.HostUserId == me, w.CreatedUtc, closed = w.ClosedUtc != null, players = db.Members.Count(x => x.WorldId == w.Id),
            }).OrderByDescending(w => w.CreatedUtc).ToListAsync());
        });

        api.MapPost("/worlds", async (CreateWorld c, HttpContext http, Db db, TimeProvider clock) =>
        {
            var name = CleanCallSign(c.Name);
            var callSign = CleanCallSign(c.CallSign);
            if (c.Seats is < 3 or > 20) throw new RuleException("bad_seats", "A world seats 3 to 20 captains.");
            if (c.Rivals < 0 || c.Rivals > Math.Min(8, c.Seats - 1)) throw new RuleException("bad_rivals", "Leave room for yourself: rivals must be fewer than seats, and at most 8.");
            var now = clock.GetUtcNow();
            await RoomForAnother(db, http);
            var state = Generation.Create(new WorldOptions(name, BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)), c.Seats, c.Rivals,
                UtcMidnightOffsetMs: (long)now.UtcDateTime.TimeOfDay.TotalMilliseconds));
            var player = new Simulation(state).AddPlayer("p-" + NewId(5), callSign, restStartHour: Hour(c.RestStartHourUtc));
            return Json(await Save(db, http, state, player.Id, null, 1, now));
        }).RequireRateLimiting("create");

        api.MapPost("/sandboxes", async (CreateSandbox c, HttpContext http, Db db, TimeProvider clock) =>
        {
            await RoomForAnother(db, http);
            var (state, seat) = Fixtures.Create(c.Fixture ?? "");
            if (c.Bots is < 0 or > MaxSpawn) throw new RuleException("bad_bot", $"Start with 0 to {MaxSpawn} bots.");
            var sim = new Simulation(state);
            var player = sim.TakeSeat(seat, CleanCallSign(c.CallSign));
            for (var i = 0; i < (c.Bots ?? 0); i++) sim.SpawnBot(new BotSpec(Style: Mixed(i), Strength: BotStrength.Settled));
            return Json(await Save(db, http, state, player.Id, c.Fixture, 60, clock.GetUtcNow()));
        }).RequireRateLimiting("create");

        // ---- Invitations ----

        api.MapGet("/invites/{token}", async (string token, Db db, TimeProvider clock, HttpContext http) =>
        {
            var (invite, world) = await FindInvite(db, token, clock);
            var member = await db.Members.AnyAsync(m => m.WorldId == world.Id && m.UserId == http.User.UserId());
            return Json(new { worldId = world.Id, world.Name, world.Sandbox, seat = invite.SeatId, member });
        }).RequireRateLimiting("invite");

        api.MapPost("/invites/{token}/accept", async (string token, AcceptInvite body, HttpContext http, Db db, WorldRegistry worlds, TimeProvider clock, CancellationToken ct) =>
        {
            var (invite, world) = await FindInvite(db, token, clock);
            var me = http.User.UserId();
            if (await db.Members.AnyAsync(m => m.WorldId == world.Id && m.UserId == me, ct)) return Json(new { worldId = world.Id });
            var callSign = CleanCallSign(body.CallSign);
            await worlds.Get(world.Id).Change(async (sim, _, tx) =>
            {
                // Counted inside the world's own gate, so two people cannot spend the last use.
                var used = await tx.Invites.Where(i => i.Id == invite.Id && i.RevokedUtc == null && i.Uses < i.MaxUses).ExecuteUpdateAsync(u => u.SetProperty(i => i.Uses, i => i.Uses + 1), ct);
                if (used == 0) throw new RuleException("invite", "That invitation has been used up or withdrawn.");
                if (await tx.Members.AnyAsync(m => m.WorldId == world.Id && m.UserId == me, ct)) throw new RuleException("already_joined", "You are already part of this world.");
                var player = invite.SeatId is { } seat ? sim.TakeSeat(seat, callSign) : sim.AddPlayer("p-" + NewId(5), callSign, restStartHour: Hour(body.RestStartHourUtc));
                tx.Members.Add(new MemberRow { WorldId = world.Id, UserId = me, PlayerId = player.Id, JoinedUtc = clock.GetUtcNow().UtcDateTime });
                return true;
            }, ct);
            return Json(new { worldId = world.Id });
        }).RequireRateLimiting("invite");

        // ---- One world ----

        var world = api.MapGroup("/worlds/{id}").RequireRateLimiting("read").AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var id = (string)http.Request.RouteValues["id"]!;
            var me = http.User.UserId();
            var db = http.RequestServices.GetRequiredService<Db>();
            var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.WorldId == id && m.UserId == me && db.Worlds.Any(w => w.Id == id && w.ClosedUtc == null));
            if (member is null) return Accounts.Fail(404, "no_such_world", "There is no such world, or you are not part of it.");
            http.Items["seat"] = http.Items["player"] = member.PlayerId;
            // A host may sit in a bot's chair. Everything below then answers as it would to a person in that seat.
            if (http.Request.Query["as"].ToString() is { Length: > 0 } bot)
            {
                await RequireHost(db, id, http);
                if (!await http.RequestServices.GetRequiredService<WorldRegistry>().Get(id).Read((s, _) => s.S.Sandbox && s.IsBot(bot), http.RequestAborted))
                    throw new RuleException("not_a_bot", "You can only play for a bot, in a sandbox.");
                http.Items["player"] = bot;
            }
            return await next(ctx);
        });

        world.MapGet("/rules", async (string id, WorldRegistry w, CancellationToken ct) => Json(await w.Get(id).Read((s, _) => s.S.Balance, ct)));

        world.MapGet("/snapshot", async (string id, HttpContext http, WorldRegistry w, TimeProvider clock, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var me = http.User.UserId();
            var at = w.Get(id);
            return await at.Read((s, row) => Results.Text(JsonSerializer.Serialize(new
            {
                worldId = id, speed = row.Speed, paused = row.Paused, behind = at.Behind, host = row.HostUserId == me, seat = SeatOf(http), fixture = row.Fixture,
                serverMs = clock.GetUtcNow().ToUnixTimeMilliseconds(), view = s.ViewFor(PlayerOf(http)),
            }, SimJson.Options), "application/json"), ct);
        });

        world.MapPost("/quote", async (string id, JsonElement body, HttpContext http, WorldRegistry w, CancellationToken ct) =>
            Json(await w.Get(id).Read((s, _) => s.QuoteLaunch(s.S.Players[PlayerOf(http)], Simulation.Read<LaunchPayload>(body)), ct)));

        world.MapGet("/forecast", async (string id, string from, string to, int perHop, WorldRegistry w, CancellationToken ct) =>
        {
            if (perHop is < 1 or > 120) throw new RuleException("bad_speed", "Unknown fleet speed.");
            return Json(await w.Get(id).Read((s, _) => { s.SiteOf(from); s.SiteOf(to); return Orbits.Forecast(s.S, from, to, perHop, s.S.NowMs); }, ct));
        });

        world.MapGet("/relief", async (string id, string? sosId, HttpContext http, WorldRegistry w, CancellationToken ct) =>
            Json(await w.Get(id).Read((s, _) => s.PlanRelief(PlayerOf(http), sosId), ct)));

        world.MapPost("/commands", async (string id, CommandBody c, HttpContext http, WorldRegistry w, CancellationToken ct) =>
        {
            if (c.CommandId is null || !CommandId().IsMatch(c.CommandId) || c.Type is null || c.Type.Length > 40) throw new RuleException("bad_command", "Malformed order.");
            var payload = c.Payload.ValueKind == JsonValueKind.Undefined ? JsonSerializer.SerializeToElement(new { }) : c.Payload;
            var r = await w.Get(id).Command(PlayerOf(http), c.CommandId, c.Type, payload, ct);
            return Results.Json(r, SimJson.Options, statusCode: r.Ok ? 200 : r.Code == "command_reused" ? 409 : 422);
        }).RequireRateLimiting("command");

        world.MapGet("/reports", async (string id, long? before, HttpContext http, Db db) =>
        {
            var me = PlayerOf(http);
            var list = await db.ReportReaders.Where(r => r.WorldId == id && r.PlayerId == me).Join(db.Reports, r => new { r.WorldId, Id = r.ReportId }, r => new { r.WorldId, r.Id }, (_, r) => r)
                .Where(r => before == null || r.AtMs < before).OrderByDescending(r => r.AtMs).Take(60).Select(r => new { r.Id, r.Kind, r.AtMs, r.SiteId, r.Title }).ToListAsync();
            return Json(list);
        });

        world.MapGet("/reports/{reportId}", async (string id, string reportId, HttpContext http, Db db) =>
        {
            var me = PlayerOf(http);
            if (!await db.ReportReaders.AnyAsync(r => r.WorldId == id && r.PlayerId == me && r.ReportId == reportId)) return Accounts.Fail(404, "no_such_report", "There is no such report.");
            var r = await db.Reports.AsNoTracking().SingleAsync(r => r.WorldId == id && r.Id == reportId);
            return Json(new { r.Id, r.Kind, r.AtMs, r.SiteId, r.Title, body = JsonSerializer.Deserialize<JsonElement>(r.BodyJson) });
        });

        world.MapGet("/notices", async (string id, HttpContext http, Db db) =>
        {
            var me = PlayerOf(http);
            return Json(await db.Notices.Where(n => n.WorldId == id && n.PlayerId == me).OrderByDescending(n => n.Id).Take(150)
                .Select(n => new { n.Id, n.AtMs, n.Kind, n.Text, n.SiteId, n.ReportId, n.FleetId }).ToListAsync());
        });

        // Public turning points only: who took what, and who won.
        world.MapGet("/history", async (string id, Db db) =>
        {
            // A restored sandbox starts its story again. The earlier rows stay in the ledger for audit.
            var since = await db.Ledger.Where(l => l.WorldId == id && l.Kind == "restored").MaxAsync(l => (long?)l.Id) ?? 0;
            return Json(await db.Ledger.Where(l => l.WorldId == id && l.Id > since && (l.Kind == "transfer" || l.Kind == "victory" || l.Kind == "join"))
                .OrderByDescending(l => l.Id).Take(200).Select(l => new { l.Id, l.AtMs, l.Kind, l.SiteId, l.Text }).ToListAsync());
        });

        // ---- The host's own controls ----

        world.MapGet("/invites", async (string id, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            var seats = await w.Get(id).Read((s, _) => new { free = s.FreeBerths, vacant = s.S.Players.Values.Where(p => p.Vacant).Select(p => new { p.Id, p.Name }).ToList() }, ct);
            var invites = await db.Invites.Where(i => i.WorldId == id).OrderByDescending(i => i.CreatedUtc).Select(i => new { i.Id, i.SeatId, i.CreatedUtc, i.ExpiresUtc, i.RevokedUtc, i.MaxUses, i.Uses }).ToListAsync(ct);
            return Json(new { seats.free, seats.vacant, invites });
        });

        world.MapPost("/invites", async (string id, CreateInvite c, HttpContext http, Db db, WorldRegistry w, TimeProvider clock, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            if (c.SeatId is not null && !await w.Get(id).Read((s, _) => s.S.Players.TryGetValue(c.SeatId, out var p) && p.Vacant, ct)) throw new RuleException("seat_taken", "That seat is not free.");
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_');
            var now = clock.GetUtcNow().UtcDateTime;
            var row = new InviteRow { Id = NewId(6), WorldId = id, TokenHash = HashToken(token), SeatId = c.SeatId, CreatedUtc = now, ExpiresUtc = now.AddHours(Math.Clamp(c.Hours, 1, 24 * 30)), MaxUses = c.SeatId is null ? Math.Clamp(c.MaxUses, 1, 20) : 1 };
            db.Invites.Add(row);
            await db.SaveChangesAsync(ct);
            return Json(new { row.Id, token, path = "/join/" + token });
        }).RequireRateLimiting("create");

        world.MapDelete("/invites/{inviteId}", async (string id, string inviteId, HttpContext http, Db db, TimeProvider clock) =>
        {
            await RequireHost(db, id, http);
            await db.Invites.Where(i => i.WorldId == id && i.Id == inviteId && i.RevokedUtc == null).ExecuteUpdateAsync(u => u.SetProperty(i => i.RevokedUtc, clock.GetUtcNow().UtcDateTime));
            return Json(new { ok = true });
        });

        // The captain's colonies stay. The seat can be given to somebody else with a new invitation.
        world.MapDelete("/members/{playerId}", async (string id, string playerId, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            if (playerId == SeatOf(http)) throw new RuleException("own_seat", "You host this world. Close it instead.");
            await w.Get(id).Change(async (sim, _, tx) =>
            {
                sim.VacateSeat(playerId);
                await tx.Members.Where(m => m.WorldId == id && m.PlayerId == playerId).ExecuteDeleteAsync(ct);
                return true;
            }, ct);
            return Json(new { ok = true });
        });

        world.MapPost("/close", async (string id, HttpContext http, Db db, WorldRegistry w, TimeProvider clock, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            var host = w.Get(id);
            await host.Change((_, row, _) => { host.SetClock(row, host.NowOf()); row.ClosedUtc = clock.GetUtcNow().UtcDateTime; return Task.FromResult(true); }, ct);
            return Json(new { ok = true });
        });

        // Outside the members' group, because a closed world is hidden from it. Time that passed while it was closed never happened.
        api.MapPost("/worlds/{id}/reopen", async (string id, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            await RoomForAnother(db, http);
            var host = w.Get(id);
            await host.Change((_, row, _) => { host.SetClock(row, host.NowOf()); row.ClosedUtc = null; return Task.FromResult(true); }, ct);
            return Json(new { ok = true });
        });

        world.MapPost("/clock", async (string id, ClockBody c, HttpContext http, Db db, WorldRegistry w, TimeProvider clock, CancellationToken ct) =>
        {
            await RequireHost(db, id, http);
            var host = w.Get(id);
            await host.Change(async (sim, row, tx) =>
            {
                if (!row.Sandbox) throw new RuleException("not_a_sandbox", "Time cannot be changed in an ordinary world.");
                var now = host.NowOf();
                switch (c.Action)
                {
                    case "speed": host.SetClock(row, now); row.Speed = Math.Clamp(c.Speed ?? 60, 1, 3600); break;
                    case "pause": host.SetClock(row, now); row.Paused = true; break;
                    case "resume": host.SetClock(row, now); row.Paused = false; break;
                    // Only the clock is moved here. The world then catches up as it would after any absence.
                    case "next": host.SetClock(row, Math.Max(now, sim.NextDueMs ?? now)); break;
                    case "skip": host.SetClock(row, now + Math.Clamp(c.Ms ?? 0, 0, 7 * 24 * 3_600_000L)); break;
                    case "restore":
                        if (row.Fixture is null) throw new RuleException("no_fixture", "This sandbox has no opening position to return to.");
                        tx.Archives.Add(new ArchiveRow { WorldId = id, AtUtc = clock.GetUtcNow().UtcDateTime, StateJson = sim.S.Serialize() });
                        var (fresh, _) = Fixtures.Create(row.Fixture);
                        new Simulation(fresh).BringBack(sim.S);
                        // Versions only ever rise, so open browsers accept the restored position. Old reports keep their ids.
                        (fresh.Version, fresh.NextId) = (sim.S.Version + 1, Math.Max(fresh.NextId, sim.S.NextId));
                        host.Replace(fresh);
                        tx.Ledger.Add(new LedgerRow { WorldId = id, AtMs = fresh.NowMs, Kind = "restored", Text = "The sandbox was returned to its opening position." });
                        host.SetClock(row, fresh.NowMs);
                        await tx.Notices.Where(n => n.WorldId == id).ExecuteDeleteAsync(ct);
                        await tx.ReportReaders.Where(n => n.WorldId == id).ExecuteDeleteAsync(ct);
                        break;
                    default: throw new RuleException("bad_action", "Unknown clock control.");
                }
                return true;
            }, ct);
            return Json(await host.Read((s, _) => new { ok = true, nowMs = s.S.NowMs }, ct));
        });

        // ---- Bots: stand-ins for people, for the host of a sandbox. The rules refuse all of it anywhere else. ----

        world.MapGet("/bots", async (string id, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            return Json(await w.Get(id).Read((s, _) => new
            {
                bots = s.Bots(), max = Simulation.MaxCaptains, captains = s.S.Players.Count, vacant = s.S.Players.Values.Where(p => p.Vacant).Select(p => new { p.Id, p.Name }).ToList(),
            }, ct));
        });

        world.MapPost("/bots", async (string id, SpawnBots c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            if (c.Count is < 1 or > MaxSpawn) throw new RuleException("bad_bot", $"Add 1 to {MaxSpawn} bots at a time.");
            if (c.Count > 1 && (c.Name is not null || c.SeatId is not null)) throw new RuleException("bad_bot", "A name or a seat is for one bot.");
            var name = string.IsNullOrWhiteSpace(c.Name) ? null : CleanCallSign(c.Name);
            return Json(await w.Get(id).Change(async (sim, _, tx) =>
            {
                var already = sim.Bots().Count;
                var made = Enumerable.Range(0, c.Count).Select(i => sim.SpawnBot(new BotSpec(name, c.Style ?? Mixed(already + i), c.EveryMinutes, c.Strength, c.Social, c.SeatId))).ToList();
                // Reports and notices of whoever sat here before are not the bot's, nor for the host to read through it.
                await tx.ReportReaders.Where(r => r.WorldId == id && r.PlayerId == c.SeatId).ExecuteDeleteAsync(ct);
                await tx.Notices.Where(n => n.WorldId == id && n.PlayerId == c.SeatId).ExecuteDeleteAsync(ct);
                return new { ids = made.Select(p => p.Id), message = made.Count == 1 ? $"{made[0].Name} is in the game." : $"{made.Count} bots are in the game." };
            }, ct));
        }).RequireRateLimiting("command");

        // "all" stands for every bot in the two routes below. No captain can have that id.
        world.MapPost("/bots/{botId}/settings", async (string id, string botId, BotSettings c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            await w.Get(id).Change((sim, _, _) =>
            {
                foreach (var b in botId == "all" ? sim.Bots().Select(x => x.Id) : [botId]) sim.SetBot(b, c.Style, c.EveryMinutes, c.Autopilot, c.Social, c.BuildSpeed, c.Wishes);
                return Task.FromResult(true);
            }, ct);
            return Json(new { ok = true });
        }).RequireRateLimiting("command");

        world.MapPost("/bots/{botId}/orders", async (string id, string botId, BotOrder c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            return Json(new { message = await w.Get(id).Change((sim, _, _) => Task.FromResult(c.Action == "ally" ? sim.AllyBot(SeatOf(http), botId)
                : botId == "all" ? sim.DirectAllBots(c.Action, c.SiteId, c.Text) : sim.DirectBot(botId, c.Action, c.SiteId, c.Text, c.Count ?? 1)), ct) });
        }).RequireRateLimiting("command");

        world.MapPost("/levels", async (string id, LevelsBody c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            return Json(new { message = await w.Get(id).Change((sim, _, _) => Task.FromResult(sim.SetLevels(SeatOf(http), c.SiteId, c.Levels)), ct) });
        }).RequireRateLimiting("command");

        // The numbers this world began with, for showing what is normal beside what is set. What is set is in everybody's snapshot.
        world.MapGet("/tuning", async (string id, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            return Json(await w.Get(id).Read((s, _) => s.S.BaseBalance ?? s.S.Balance, ct));
        });

        world.MapPost("/tuning", async (string id, Tuning c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            await w.Get(id).Change((sim, _, _) => { sim.Tune(c); return Task.FromResult(true); }, ct);
            return Json(new { ok = true });
        }).RequireRateLimiting("command");

        world.MapPost("/grants", async (string id, GrantBody c, HttpContext http, Db db, WorldRegistry w, CancellationToken ct) =>
        {
            await RequireSandboxHost(db, id, http);
            return Json(new { message = await w.Get(id).Change((sim, _, _) => Task.FromResult(sim.Grant(SeatOf(http), c.SiteId, c.Ships, c.Alloy, c.Propellant)), ct) });
        }).RequireRateLimiting("command");
    }

    /// <summary>Whom this request plays for. The caller's own seat, unless a host is sitting in for a bot.</summary>
    private static string PlayerOf(HttpContext http) => (string)http.Items["player"]!;
    private static string SeatOf(HttpContext http) => (string)http.Items["seat"]!;
    private const int MaxSpawn = 10;
    private static BotStyle Mixed(int i) => (BotStyle)(i % 3);
    private static int? Hour(int? h) => h is null or (>= 0 and <= 23) ? h : throw new RuleException("bad_hour", "Choose an hour from 0 to 23.");

    private const int MaxOpenWorlds = 12;
    private static async Task RoomForAnother(Db db, HttpContext http)
    {
        var me = http.User.UserId();
        if (await db.Worlds.CountAsync(w => w.HostUserId == me && w.ClosedUtc == null) >= MaxOpenWorlds)
            throw new RuleException("too_many_worlds", $"You already host {MaxOpenWorlds} open worlds. Close one first; closing keeps it.");
    }

    private static async Task RequireHost(Db db, string id, HttpContext http)
    {
        var me = http.User.UserId();
        if (!await db.Worlds.AnyAsync(w => w.Id == id && w.HostUserId == me)) throw new RuleException("host_only", "Only the host of this world can do that.");
    }

    /// <summary>Asked before the world is touched: a refusal inside a change makes the world load again.</summary>
    private static async Task RequireSandboxHost(Db db, string id, HttpContext http)
    {
        await RequireHost(db, id, http);
        if (!await db.Worlds.AnyAsync(w => w.Id == id && w.Sandbox)) throw new RuleException("not_a_sandbox", "Bots and other test controls exist only in sandboxes.");
    }

    private static async Task<(InviteRow, WorldRow)> FindInvite(Db db, string token, TimeProvider clock)
    {
        var hash = HashToken(token);
        var now = clock.GetUtcNow().UtcDateTime;
        var invite = await db.Invites.AsNoTracking().SingleOrDefaultAsync(i => i.TokenHash == hash);
        if (invite is null || invite.RevokedUtc is not null || invite.ExpiresUtc <= now || invite.Uses >= invite.MaxUses)
            throw new RuleException("invite", "That invitation is not valid. It may have expired, been used up or been withdrawn.");
        return (invite, await db.Worlds.AsNoTracking().Where(w => w.Id == invite.WorldId && w.ClosedUtc == null).Select(w => new WorldRow { Id = w.Id, Name = w.Name, HostUserId = w.HostUserId, Sandbox = w.Sandbox, StateJson = "" }).SingleOrDefaultAsync()
            ?? throw new RuleException("invite", "That world is closed."));
    }

    private static async Task<object> Save(Db db, HttpContext http, WorldState state, string playerId, string? fixture, int speed, DateTimeOffset now)
    {
        var id = NewId();
        db.Worlds.Add(new WorldRow { Id = id, Name = state.Name, HostUserId = http.User.UserId(), Sandbox = state.Sandbox, Fixture = fixture, CreatedUtc = now.UtcDateTime,
            BaseWorldMs = state.NowMs, BaseWallMs = now.ToUnixTimeMilliseconds(), Speed = speed, Version = state.Version, StateJson = state.Serialize() });
        db.Members.Add(new MemberRow { WorldId = id, UserId = http.User.UserId(), PlayerId = playerId, JoinedUtc = now.UtcDateTime });
        await db.SaveChangesAsync();
        return new { worldId = id };
    }
}
