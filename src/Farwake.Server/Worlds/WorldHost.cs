using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Farwake.Server.Data;
using Farwake.Sim;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Farwake.Server.Worlds;

/// <summary>
/// The single writer for one world. Every read and write takes the gate, settles due events, does its work and commits once.
/// If a commit fails the in-memory state is thrown away and reloaded, so memory can never run ahead of the disk.
/// </summary>
public sealed class WorldHost(string id, IDbContextFactory<Db> dbs, IHubContext<WorldHub> hub, TimeProvider clock, ILogger logger, Action wake, TimeSpan patience)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Simulation? _sim;
    private WorldRow _row = null!;

    public string Id { get; } = id;

    private long WallMs => clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Never earlier than the last settled moment, even if the host's clock is set back.</summary>
    private long WorldNow => Math.Max(_sim!.S.NowMs, _row.Paused || _row.ClosedUtc is not null ? _row.BaseWorldMs : _row.BaseWorldMs + Math.Max(0, WallMs - _row.BaseWallMs) * _row.Speed);

    /// <summary>Wall-clock time of the next due event, or null when paused or idle.</summary>
    public long? NextWakeWallMs { get; private set; }

    public async Task<T> Read<T>(Func<Simulation, WorldRow, T> read, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await Settle(ct);
            return read(_sim!, _row);
        }
        finally { _gate.Release(); }
    }

    public async Task Tick(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { await Settle(ct); }
        finally { _gate.Release(); }
    }

    public async Task<CommandResult> Command(string playerId, string commandId, string type, JsonElement payload, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(type + "\n" + Canonical(payload))));
            await using (var db = await dbs.CreateDbContextAsync(ct))
            {
                var seen = await db.Receipts.FindAsync([Id, playerId, commandId], ct);
                if (seen is not null)
                    return seen.PayloadHash == hash
                        ? JsonSerializer.Deserialize<CommandResult>(seen.ResultJson, SimJson.Options)!
                        : new CommandResult(false, "command_reused", "That order number was already used for something else.");
            }
            await Settle(ct);
            CommandResult result;
            try { result = _sim!.Execute(playerId, type, payload); }
            catch { _sim = null; throw; } // an order that broke half-way leaves nothing behind
            if (result.Ok)
                await Commit(db => db.Receipts.Add(new ReceiptRow
                {
                    WorldId = Id, PlayerId = playerId, CommandId = commandId, PayloadHash = hash,
                    ResultJson = JsonSerializer.Serialize(result, SimJson.Options), AtUtc = clock.GetUtcNow().UtcDateTime,
                }), ct);
            return result;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Host-level changes that are not player orders: seating players and sandbox controls.</summary>
    public async Task<T> Change<T>(Func<Simulation, WorldRow, Db, Task<T>> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await Settle(ct);
            T result = default!;
            await Commit(async db => { db.Attach(_row); result = await change(_sim!, _row, db); }, ct);
            return result;
        }
        catch (RuleException) { _sim = null; throw; }
        finally { _gate.Release(); }
    }

    public void SetClock(WorldRow row, long worldMs) { row.BaseWorldMs = worldMs; row.BaseWallMs = WallMs; }
    public long NowOf() => WorldNow;

    /// <summary>Replaces the state wholesale. Sandboxes only.</summary>
    public void Replace(WorldState state) => _sim = new Simulation(state);

    private long? _gaveWayMs;
    /// <summary>True while this computer cannot run the sandbox at the speed asked of it.</summary>
    public bool Behind => !_row.Paused && WallMs - _gaveWayMs < 15_000;

    /// <summary>
    /// An ordinary world always catches up in full. A sandbox may be asked for more play a second than this computer can work out; the debt would grow with every
    /// settling, and its host could never pause it. So after <c>patience</c> its clock gives way instead. A moment the host skipped to is always reached.
    /// </summary>
    private int Advance(IReadOnlySet<string>? aside)
    {
        if (!_row.Sandbox) return _sim!.AdvanceTo(WorldNow, aside);
        var watch = Stopwatch.StartNew();
        var ran = _row.BaseWorldMs > _sim!.S.NowMs ? _sim.AdvanceTo(_row.BaseWorldMs, aside) : 0;
        watch.Restart();
        var target = WorldNow;
        while (_sim.NextDueMs is { } due && due <= target)
        {
            if (ran > 0 && watch.Elapsed >= patience) { SetClock(_row, _sim.S.NowMs); _gaveWayMs = WallMs; return ran; }
            ran += _sim.AdvanceTo(Math.Max(due, _sim.S.NowMs), aside);
        }
        return ran + _sim.AdvanceTo(target, aside);
    }

    private async Task Settle(CancellationToken ct)
    {
        HashSet<string>? aside = null;
        while (true)
        {
            if (_sim is null) await Load(ct);
            try
            {
                if (Advance(aside) > 0) await Commit(_ => { }, ct);
                else PlanWake();
                return;
            }
            catch (EventFailedException e)
            {
                // Half an event must never be kept. Start again from the last commit and pass over the one that failed.
                _sim = null;
                logger.LogError(e, "An event failed in world {World} and was set aside. Please report this.", Id);
                if ((aside ??= []).Count >= 50 || !aside.Add(e.Key)) throw;
            }
        }
    }

    private async Task Load(CancellationToken ct)
    {
        await using var db = await dbs.CreateDbContextAsync(ct);
        _row = await db.Worlds.AsNoTracking().SingleAsync(w => w.Id == Id, ct);
        _sim = new Simulation(WorldState.Deserialize(_row.StateJson));
        _row.StateJson = "";
    }

    private Task Commit(Action<Db> extra, CancellationToken ct) => Commit(db => { extra(db); return Task.CompletedTask; }, ct);

    private async Task Commit(Func<Db, Task> extra, CancellationToken ct)
    {
        try
        {
            await using var db = await dbs.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await extra(db);
            var sim = _sim!;
            foreach (var r in sim.Out.Reports)
            {
                db.Reports.Add(new ReportRow { WorldId = Id, Id = r.Id, Kind = r.Kind, AtMs = r.AtMs, SiteId = r.SiteId, Title = r.Title, BodyJson = JsonSerializer.Serialize(r.Body, r.Body.GetType(), SimJson.Options) });
                foreach (var p in r.Audience) db.ReportReaders.Add(new ReportReaderRow { WorldId = Id, ReportId = r.Id, PlayerId = p });
            }
            foreach (var n in sim.Out.Notices.Where(n => !sim.S.Players[n.PlayerId].Rival))
                db.Notices.Add(new NoticeRow { WorldId = Id, PlayerId = n.PlayerId, AtMs = n.AtMs, Kind = n.Kind, Text = n.Text, SiteId = n.SiteId, ReportId = n.ReportId, FleetId = n.FleetId });
            foreach (var l in sim.Out.Ledger)
                db.Ledger.Add(new LedgerRow { WorldId = Id, AtMs = l.AtMs, Kind = l.Kind, PlayerId = l.PlayerId, SiteId = l.SiteId, FleetId = l.FleetId, Text = l.Text });
            await db.SaveChangesAsync(ct);
            var json = sim.S.Serialize();
            await db.Worlds.Where(w => w.Id == Id).ExecuteUpdateAsync(u => u
                .SetProperty(w => w.StateJson, json).SetProperty(w => w.Version, sim.S.Version).SetProperty(w => w.BaseWorldMs, _row.BaseWorldMs)
                .SetProperty(w => w.BaseWallMs, _row.BaseWallMs).SetProperty(w => w.Speed, _row.Speed).SetProperty(w => w.Paused, _row.Paused)
                .SetProperty(w => w.ClosedUtc, _row.ClosedUtc), ct);
            if (clock.GetUtcNow() - _tidied > TimeSpan.FromDays(1)) await Tidy(db, ct);
            await tx.CommitAsync(ct);
            sim.TakeOutbox();
        }
        catch
        {
            // Memory may hold changes the disk does not. Forget them; the next caller reloads the last commit.
            _sim = null;
            throw;
        }
        PlanWake();
        try { await hub.Clients.Group(WorldHub.GroupOf(Id)).SendAsync("changed", new { worldId = Id, version = _sim!.S.Version }, CancellationToken.None); }
        catch (Exception e) { logger.LogWarning(e, "Could not notify watchers of {World}. They will catch up on reconnect.", Id); }
    }

    private DateTimeOffset _tidied;

    /// <summary>Once a day: receipts older than any retry, and notices far beyond what anybody is shown. Reports and the ledger are kept.</summary>
    private async Task Tidy(Db db, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var old = now.UtcDateTime.AddDays(-7);
        await db.Receipts.Where(r => r.WorldId == Id && r.AtUtc < old).ExecuteDeleteAsync(ct);
        foreach (var p in _sim!.S.Players.Keys)
        {
            var edge = await db.Notices.Where(n => n.WorldId == Id && n.PlayerId == p).OrderByDescending(n => n.Id).Skip(1000).Select(n => (long?)n.Id).FirstOrDefaultAsync(ct);
            if (edge is not null) await db.Notices.Where(n => n.WorldId == Id && n.PlayerId == p && n.Id <= edge).ExecuteDeleteAsync(ct);
        }
        _tidied = now;
    }

    private void PlanWake()
    {
        var before = NextWakeWallMs;
        NextWakeWallMs = _row.Paused || _row.ClosedUtc is not null || _sim!.NextDueMs is not { } due ? null : _row.BaseWallMs + (due - _row.BaseWorldMs + _row.Speed - 1) / _row.Speed;
        if (NextWakeWallMs is { } next && (before is null || next < before)) wake();
    }

    /// <summary>Key order and spacing must not make a retry look like a different order.</summary>
    private static string Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", e.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.Undefined => "null",
        _ => e.GetRawText(),
    };
}
