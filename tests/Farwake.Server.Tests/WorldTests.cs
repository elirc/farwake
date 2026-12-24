using System.Text.Json;
using System.Text.Json.Nodes;
using Farwake.Server.Data;
using Farwake.Sim;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace Farwake.Server.Tests;

public class WorldTests
{
    private static async Task<(Person Ada, Person Ben)> TwoInAWorld(Host host)
    {
        var ada = await host.Register("ada");
        var ben = await host.Register("ben");
        ada.World = (await ada.Post("/api/worlds", new { name = "Test", seats = 4, rivals = 0, callSign = "Ada" })).GetProperty("worldId").GetString()!;
        var token = (await ada.Post($"/api/worlds/{ada.World}/invites", new { maxUses = 1, hours = 1 })).GetProperty("token").GetString();
        ben.World = (await ben.Post($"/api/invites/{token}/accept", new { callSign = "Ben" })).GetProperty("worldId").GetString()!;
        Assert.Equal(ada.World, ben.World);
        return (ada, ben);
    }

    private static double Alloy(JsonElement site) => site.GetProperty("colony").GetProperty("alloy").GetDouble();

    [Fact]
    public async Task Two_accounts_share_one_world_and_see_only_their_own_secrets()
    {
        using var host = new Host();
        var (ada, ben) = await TwoInAWorld(host);
        var home = await ada.Home();
        Assert.Equal("own", (await ada.Site(home)).GetProperty("access").GetString());
        var seen = await ben.Site(home);
        Assert.Equal("none", seen.GetProperty("access").GetString());
        Assert.False(seen.TryGetProperty("colony", out _));
        Assert.Equal(422, (await ben.Order("build.enqueue", new { siteId = home, structure = "mine" })).Status);

        await ada.Order("ship.enqueue", new { siteId = home, ship = "anchor", count = 1 });
        host.Clock.Advance(TimeSpan.FromMinutes(49));
        var claim = home[..1] + ((int.Parse(home[1..]) + 1) % 20).ToString("00");
        var key = (await ada.View()).GetProperty("orbit").GetProperty("laneKey").GetString();
        Assert.Equal(200, (await ada.Order("fleet.launch", new { originId = home, targetId = claim, mission = "conquest", ships = new { anchor = 1 }, laneKey = key })).Status);
        Assert.Empty((await ben.View()).GetProperty("fleets").EnumerateArray());
        host.Clock.Advance(TimeSpan.FromMinutes(46));
        Assert.Equal((await ada.View()).GetProperty("me").GetProperty("id").GetString(), (await ben.Site(claim)).GetProperty("ownerId").GetString());
    }

    [Fact]
    public async Task Strangers_spent_invites_and_missing_tokens_get_nothing()
    {
        using var host = new Host();
        var (ada, _) = await TwoInAWorld(host);
        var eve = await host.Register("eve");
        foreach (var path in new[] { "snapshot", "rules", "reports", "notices", "history", "invites", "relief", $"forecast?from=O00&to=O01&perHop=5" })
            Assert.Equal(404, (await eve.Send(HttpMethod.Get, $"/api/worlds/{ada.World}/{path}")).Status);
        eve.World = ada.World;
        Assert.Equal(404, (await eve.Order("seen", new { throughMs = 1 })).Status);
        Assert.Equal(400, (await eve.Send(HttpMethod.Get, "/api/invites/not-a-token")).Status);

        var made = await ada.Post($"/api/worlds/{ada.World}/invites", new { maxUses = 1, hours = 1 });
        await ada.Send(HttpMethod.Delete, $"/api/worlds/{ada.World}/invites/{made.GetProperty("id").GetString()}");
        Assert.Equal(400, (await eve.Send(HttpMethod.Post, $"/api/invites/{made.GetProperty("token").GetString()}/accept", new { callSign = "Eve" })).Status);

        eve.Http.DefaultRequestHeaders.Remove("X-Farwake-Csrf");
        Assert.Equal("csrf", (await eve.Send(HttpMethod.Post, "/api/logout")).Body.GetProperty("code").GetString());
        Assert.Equal(401, (int)(await host.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/api/worlds")).StatusCode);
    }

    [Fact]
    public async Task Only_the_host_of_a_sandbox_controls_time_and_never_in_an_ordinary_world()
    {
        using var host = new Host();
        var (ada, ben) = await TwoInAWorld(host);
        Assert.Equal("not_a_sandbox", (await ada.Send(HttpMethod.Post, $"/api/worlds/{ada.World}/clock", new { action = "skip", ms = 1000 })).Body.GetProperty("code").GetString());
        Assert.Equal("host_only", (await ben.Send(HttpMethod.Post, $"/api/worlds/{ada.World}/clock", new { action = "skip", ms = 1000 })).Body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_retry_returns_the_first_receipt_and_never_spends_twice()
    {
        using var host = new Host();
        var (ada, _) = await TwoInAWorld(host);
        var home = await ada.Home();
        var before = Alloy(await ada.Site(home));
        var id = Guid.NewGuid().ToString();
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ada.Order("ship.enqueue", new { siteId = home, ship = "scout", count = 2 }, id)));
        Assert.All(replies, r => Assert.Equal(200, r.Status));
        Assert.Single(replies.Select(r => r.Body.ToString()).Distinct());
        Assert.Equal(before - 80, Alloy(await ada.Site(home)), 3);
        Assert.Equal(409, (await ada.Order("ship.enqueue", new { siteId = home, ship = "scout", count = 3 }, id)).Status);
    }

    [Fact]
    public async Task A_double_click_launches_once_and_a_route_from_before_the_turn_is_refused()
    {
        using var host = new Host();
        var (ada, _) = await TwoInAWorld(host);
        var home = await ada.Home();
        var next = home[..1] + ((int.Parse(home[1..]) + 1) % 20).ToString("00");
        var orbit = (await ada.View()).GetProperty("orbit");
        var key = orbit.GetProperty("laneKey").GetString();
        object Trip(string? lane) => new { originId = home, targetId = next, mission = "scout", ships = new { scout = 1 }, laneKey = lane };
        var id = Guid.NewGuid().ToString();
        var replies = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ada.Order("fleet.launch", Trip(key), id)));
        Assert.All(replies, r => Assert.Equal(200, r.Status));
        Assert.Single(replies.Select(r => r.Body.GetProperty("data").GetProperty("fleetId").GetString()).Distinct());
        Assert.Single((await ada.View()).GetProperty("fleets").EnumerateArray());

        var wait = orbit.GetProperty("nextTurnMs").GetInt64() - (await ada.View()).GetProperty("nowMs").GetInt64();
        host.Clock.Advance(TimeSpan.FromMilliseconds(wait + 1));
        var (status, body) = await ada.Order("fleet.launch", Trip(key));
        Assert.Equal((422, "lanes_changed"), (status, body.GetProperty("code").GetString()));
        Assert.Empty((await ada.View()).GetProperty("fleets").EnumerateArray());
        Assert.Equal(200, (await ada.Order("fleet.launch", Trip((await ada.View()).GetProperty("orbit").GetProperty("laneKey").GetString()))).Status);
    }

    [Fact]
    public async Task One_broken_event_is_set_aside_and_the_world_goes_on()
    {
        using var host = new Host();
        var ada = await host.Register("ada");
        ada.World = (await ada.Post("/api/worlds", new { name = "Test", seats = 4, rivals = 0, callSign = "Ada" })).GetProperty("worldId").GetString()!;
        // Plant two faults before anybody has opened the world: an occupation nowhere, and a fleet bound for nowhere.
        var home = "";
        await host.Db(async db =>
        {
            var row = await db.Worlds.SingleAsync(w => w.Id == ada.World);
            var s = JsonNode.Parse(row.StateJson)!;
            var me = s["players"]!.AsObject().Single();
            home = me.Value!["homeId"]!.GetValue<string>();
            s["fleets"]!["F900"] = JsonNode.Parse($$"""{"id":"F900","ownerId":"{{me.Key}}","originId":"{{home}}","targetId":"nowhere","mission":"raid","side":"owner","state":"outbound","ships":{"raider":3},"path":["{{home}}","{{home}}"],"departMs":0,"arriveMs":2000,"wakeMs":60000}""");
            s["events"]!.AsArray().Add(JsonNode.Parse("""{"kind":"occupationDone","dueMs":1000,"priority":60,"seq":90001,"ref":"nowhere","token":"O1"}"""));
            s["events"]!.AsArray().Add(JsonNode.Parse("""{"kind":"arrival","dueMs":2000,"priority":40,"seq":90002,"ref":"F900","token":"Outbound"}"""));
            row.StateJson = s.ToJsonString();
            return await db.SaveChangesAsync();
        });
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        var c = (await ada.Site(home)).GetProperty("colony");
        Assert.Equal(3, c.GetProperty("garrison").GetProperty("raider").GetInt32());
        Assert.Equal(2, await host.Db(db => db.Ledger.CountAsync(l => l.Kind == "event-failed")));
        Assert.Equal(200, (await ada.Order("build.enqueue", new { siteId = home, structure = "mine" })).Status);
        host.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(4, (await ada.Site(home)).GetProperty("colony").GetProperty("levels").GetProperty("mine").GetInt32());
        Assert.Equal(2, await host.Db(db => db.Ledger.CountAsync(l => l.Kind == "event-failed")));
    }

    [Fact]
    public async Task The_host_can_empty_a_seat_and_close_and_reopen_a_world_and_nothing_is_lost()
    {
        using var host = new Host();
        var (ada, ben) = await TwoInAWorld(host);
        var benHome = await ben.Home();
        var benId = (await ben.View()).GetProperty("me").GetProperty("id").GetString()!;
        var adaId = (await ada.View()).GetProperty("me").GetProperty("id").GetString()!;
        await ben.Order("build.enqueue", new { siteId = benHome, structure = "mine" });
        Assert.Equal(400, (await ben.Send(HttpMethod.Delete, $"/api/worlds/{ada.World}/members/{adaId}")).Status);
        Assert.Equal(400, (await ben.Send(HttpMethod.Post, $"/api/worlds/{ada.World}/close", new { })).Status);
        Assert.Equal(400, (await ada.Send(HttpMethod.Delete, $"/api/worlds/{ada.World}/members/{adaId}")).Status);

        Assert.Equal(200, (await ada.Send(HttpMethod.Delete, $"/api/worlds/{ada.World}/members/{benId}")).Status);
        Assert.Equal(404, (await ben.Send(HttpMethod.Get, $"/api/worlds/{ada.World}/snapshot")).Status);
        Assert.Equal(404, (await ben.Order("build.enqueue", new { siteId = benHome, structure = "depot" })).Status);
        var token = (await ada.Post($"/api/worlds/{ada.World}/invites", new { seatId = benId, maxUses = 1, hours = 1 })).GetProperty("token").GetString();
        var cy = await host.Register("cy");
        cy.World = (await cy.Post($"/api/invites/{token}/accept", new { callSign = "Cy" })).GetProperty("worldId").GetString()!;
        Assert.Equal(benHome, await cy.Home());
        Assert.Single((await cy.Site(benHome)).GetProperty("colony").GetProperty("builds").EnumerateArray());

        await ada.Post($"/api/worlds/{ada.World}/close");
        var stopped = await host.Db(db => db.Worlds.Where(w => w.Id == ada.World).Select(w => w.BaseWorldMs).SingleAsync());
        Assert.Equal(404, (await ada.Send(HttpMethod.Get, $"/api/worlds/{ada.World}/snapshot")).Status);
        Assert.Equal(404, (await cy.Order("build.enqueue", new { siteId = benHome, structure = "depot" })).Status);
        host.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(400, (await cy.Send(HttpMethod.Post, $"/api/worlds/{ada.World}/reopen", new { })).Status);
        await ada.Post($"/api/worlds/{ada.World}/reopen");
        Assert.Equal(stopped, (await cy.View()).GetProperty("nowMs").GetInt64());
        Assert.Single((await cy.Site(benHome)).GetProperty("colony").GetProperty("builds").EnumerateArray());
    }

    [Fact]
    public async Task Only_those_who_were_there_can_open_a_report()
    {
        using var host = new Host();
        var (ada, ben) = await TwoInAWorld(host);
        var home = await ada.Home();
        var next = home[..1] + ((int.Parse(home[1..]) + 1) % 20).ToString("00");
        Assert.Equal(200, (await ada.Order("fleet.launch", new { originId = home, targetId = next, mission = "scout", ships = new { scout = 1 }, laneKey = (await ada.View()).GetProperty("orbit").GetProperty("laneKey").GetString() })).Status);
        host.Clock.Advance(TimeSpan.FromMinutes(6));
        await ada.View();
        var report = (await ada.Get($"/api/worlds/{ada.World}/reports")).EnumerateArray().Single().GetProperty("id").GetString();
        Assert.Equal(200, (await ada.Send(HttpMethod.Get, $"/api/worlds/{ada.World}/reports/{report}")).Status);
        Assert.NotEqual(200, (await ben.Send(HttpMethod.Get, $"/api/worlds/{ada.World}/reports/{report}")).Status);
        Assert.Empty((await ben.Get($"/api/worlds/{ada.World}/reports")).EnumerateArray());
    }

    [Fact]
    public async Task Limits_really_bite_and_a_registration_code_keeps_strangers_out()
    {
        using var host = new Host(settings: new() { ["Farwake:RateLimitFactor"] = "1", ["Farwake:RegistrationCode"] = "lantern" });
        var eve = new Person(host.CreateClient());
        await eve.Session();
        var (status, body) = await eve.Send(HttpMethod.Post, "/api/register", new { name = "eve", password = "a long test phrase" });
        Assert.Equal((403, "code"), (status, body.GetProperty("code").GetString()));
        Assert.Equal(200, (await eve.Send(HttpMethod.Post, "/api/register", new { name = "eve", password = "a long test phrase", code = "lantern" })).Status);
        await eve.Session();
        eve.World = (await eve.Post("/api/worlds", new { name = "Test", seats = 4, rivals = 0, callSign = "Eve" })).GetProperty("worldId").GetString()!;
        var codes = new List<int>();
        for (var i = 0; i < 125; i++) codes.Add((await eve.Order("seen", new { throughMs = 0 })).Status);
        Assert.Equal((120, 5), (codes.Count(c => c == 200), codes.Count(c => c == 429)));
        for (var i = 0; i < 11; i++) Assert.Equal(200, (await eve.Send(HttpMethod.Post, "/api/sandboxes", new { fixture = "cinder-crossing", callSign = "Eve" })).Status);
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        var again = await eve.Send(HttpMethod.Post, "/api/sandboxes", new { fixture = "cinder-crossing", callSign = "Eve" });
        Assert.True(again.Status == 429 || again.Body.GetProperty("code").GetString() == "too_many_worlds");
    }

    [Fact]
    public async Task Racing_orders_cannot_overspend()
    {
        using var host = new Host();
        var (ada, _) = await TwoInAWorld(host);
        var home = await ada.Home();
        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ada.Order("ship.enqueue", new { siteId = home, ship = "interceptor", count = 4 })));
        Assert.Equal(2, replies.Count(r => r.Status == 200)); // 900 alloy buys two lots of 360
        Assert.Equal(180, Alloy(await ada.Site(home)), 3);
    }

    [Fact]
    public async Task A_restart_recovers_overdue_work_in_order_and_exactly_once()
    {
        var clock = new ManualClock();
        string dir, world, home;
        using (var first = new Host(clock: clock, keep: true))
        {
            var (ada, _) = await TwoInAWorld(first);
            (dir, world, home) = (first.Dir, ada.World, await ada.Home());
            await ada.Order("build.enqueue", new { siteId = home, structure = "mine" });
            await ada.Order("build.enqueue", new { siteId = home, structure = "depot" });
            await ada.Order("ship.enqueue", new { siteId = home, ship = "scout", count = 3 });
        }
        clock.Advance(TimeSpan.FromHours(30));
        for (var i = 0; i < 2; i++)
        {
            using var again = new Host(dir, clock, keep: i == 0);
            var ada = new Person(again.CreateClient());
            await ada.Session();
            await ada.Post("/api/login", new { name = "ada", password = "a long test phrase" });
            await ada.Session();
            ada.World = world;
            var c = (await ada.Site(home)).GetProperty("colony");
            Assert.Equal(4, c.GetProperty("levels").GetProperty("mine").GetInt32());
            Assert.Equal(3, c.GetProperty("levels").GetProperty("depot").GetInt32());
            Assert.Equal(4, c.GetProperty("garrison").GetProperty("scout").GetInt32());
            Assert.Equal(1, await again.Db(db => db.Notices.CountAsync(n => n.WorldId == world && n.Kind == "ships")));
        }
    }

    [Fact]
    public async Task A_failed_commit_leaves_no_trace_in_memory_or_on_disk()
    {
        using var host = new Host();
        var (ada, _) = await TwoInAWorld(host);
        var home = await ada.Home();
        var before = Alloy(await ada.Site(home));
        await host.Db(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER boom BEFORE INSERT ON Receipts BEGIN SELECT RAISE(ABORT, 'disk trouble'); END;"));
        await Assert.ThrowsAnyAsync<Exception>(async () => { var r = await ada.Order("ship.enqueue", new { siteId = home, ship = "scout", count = 1 }); if (r.Status >= 500) throw new Exception("500"); });
        await host.Db(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER boom;"));
        Assert.Equal(before, Alloy(await ada.Site(home)), 3);
        Assert.Equal(200, (await ada.Order("ship.enqueue", new { siteId = home, ship = "scout", count = 1 })).Status);
    }

    [Fact]
    public async Task Watchers_hear_only_that_something_changed_and_strangers_cannot_watch()
    {
        using var host = new Host();
        var (ada, ben) = await TwoInAWorld(host);
        var heard = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = Connect(host, await Cookie(host, "ben"));
        hub.On<JsonElement>("changed", m => heard.TrySetResult(m));
        await hub.StartAsync();
        await hub.InvokeAsync("Watch", ben.World);
        await ada.Order("ship.enqueue", new { siteId = await ada.Home(), ship = "scout", count = 1 });
        var message = await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["version", "worldId"], message.EnumerateObject().Select(p => p.Name).Order());

        await host.Register("eve");
        await using var spy = Connect(host, await Cookie(host, "eve"));
        await spy.StartAsync();
        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => spy.InvokeAsync("Watch", ben.World));
    }

    private static HubConnection Connect(Host host, string cookie) => new HubConnectionBuilder().WithUrl(new Uri(host.Server.BaseAddress, "/hub"), o =>
    {
        o.Transports = HttpTransportType.LongPolling;
        o.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
        o.Headers.Add("Cookie", cookie);
    }).Build();

    private static async Task<string> Cookie(Host host, string name)
    {
        var http = host.CreateClient(new() { HandleCookies = false });
        var s = await http.GetAsync("/api/session");
        var csrf = JsonSerializer.Deserialize<JsonElement>(await s.Content.ReadAsStringAsync()).GetProperty("csrf").GetString();
        var jar = string.Join("; ", s.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/login") { Content = System.Net.Http.Json.JsonContent.Create(new { name, password = "a long test phrase" }) };
        req.Headers.Add("Cookie", jar);
        req.Headers.Add("X-Farwake-Csrf", csrf);
        var r = await http.SendAsync(req);
        r.EnsureSuccessStatusCode();
        return string.Join("; ", r.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }
}
