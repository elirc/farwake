using System.Collections.Concurrent;
using System.Security.Claims;
using Farwake.Server.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Farwake.Server.Worlds;

/// <summary>One host per world, plus the one timer that wakes whichever world has something due next.</summary>
public sealed class WorldRegistry(IDbContextFactory<Db> dbs, IHubContext<WorldHub> hub, TimeProvider clock, ILogger<WorldRegistry> logger, IConfiguration config) : BackgroundService
{
    private readonly ConcurrentDictionary<string, WorldHost> _hosts = new();
    private readonly TimeSpan _patience = TimeSpan.FromMilliseconds(config.GetValue("Farwake:SandboxPatienceMs", 1000));
    private readonly SemaphoreSlim _wake = new(0, 1);

    public WorldHost Get(string id) => _hosts.GetOrAdd(id, x => new WorldHost(x, dbs, hub, clock, logger, Wake, _patience));

    private void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await using (var db = await dbs.CreateDbContextAsync(stop))
            foreach (var id in await db.Worlds.Where(w => w.ClosedUtc == null).Select(w => w.Id).ToListAsync(stop)) await TryTick(Get(id), stop);

        while (!stop.IsCancellationRequested)
        {
            var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            foreach (var host in _hosts.Values.Where(h => h.NextWakeWallMs <= now)) await TryTick(host, stop);
            now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var next = _hosts.Values.Min(h => h.NextWakeWallMs);
            var delay = next is { } n ? Math.Clamp(n - now, 5, 3_600_000) : 3_600_000;
            await _wake.WaitAsync(TimeSpan.FromMilliseconds(delay), stop);
        }
    }

    private async Task TryTick(WorldHost host, CancellationToken stop)
    {
        try { await host.Tick(stop); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            logger.LogError(e, "World {World} could not settle. It will be retried.", host.Id);
            await Task.Delay(1000, stop);
        }
    }
}

/// <summary>Says only that something changed. Each browser then fetches the snapshot it is allowed to see.</summary>
[Authorize]
public sealed class WorldHub(IDbContextFactory<Db> dbs) : Hub
{
    public static string GroupOf(string worldId) => "world:" + worldId;

    public async Task Watch(string worldId)
    {
        var user = Context.User!.FindFirstValue(ClaimTypes.NameIdentifier);
        await using var db = await dbs.CreateDbContextAsync();
        if (!await db.Members.AnyAsync(m => m.WorldId == worldId && m.UserId == user)) throw new HubException("You are not part of that world.");
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupOf(worldId));
    }
}
