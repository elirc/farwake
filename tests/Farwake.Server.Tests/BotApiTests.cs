using System.Text.Json;
using Farwake.Sim;

namespace Farwake.Server.Tests;

public class BotApiTests
{
    private static async Task<Person> Ground(Host host, string name = "ada", int bots = 0)
    {
        var p = await host.Register(name);
        p.World = (await p.Post("/api/sandboxes", new { fixture = "proving-ground", callSign = name, bots })).GetProperty("worldId").GetString()!;
        await p.Post($"/api/worlds/{p.World}/clock", new { action = "pause" });
        return p;
    }
    private static object Spawn(object? seatId = null, string? name = null, int count = 1) => new { count, name, style = "balanced", strength = "settled", everyMinutes = 10, social = true, seatId };
    private static string Id(JsonElement spawned, int i = 0) => spawned.GetProperty("ids")[i].GetString()!;

    [Fact]
    public async Task Only_the_host_of_a_sandbox_has_bots()
    {
        using var host = new Host();
        var ada = await Ground(host);
        var at = $"/api/worlds/{ada.World}";
        var bot = Id(await ada.Post($"{at}/bots", Spawn()));
        var home = (await ada.Get($"{at}/bots")).GetProperty("bots")[0].GetProperty("homeId").GetString();

        var token = (await ada.Post($"{at}/invites", new { maxUses = 1, hours = 1 })).GetProperty("token").GetString();
        var ben = await host.Register("ben");
        await ben.Post($"/api/invites/{token}/accept", new { callSign = "Ben" });
        ben.World = ada.World;
        var benId = (await ben.View()).GetProperty("me").GetProperty("id").GetString();
        var eve = await host.Register("eve");
        (HttpMethod, string, object?)[] all =
        [
            (HttpMethod.Get, "bots", null), (HttpMethod.Post, "bots", Spawn()), (HttpMethod.Post, $"bots/{bot}/settings", new { autopilot = false }),
            (HttpMethod.Post, $"bots/{bot}/orders", new { action = "recall" }), (HttpMethod.Post, "bots/all/orders", new { action = "look" }), (HttpMethod.Post, "grants", new { siteId = home, alloy = 5 }),
            (HttpMethod.Get, $"snapshot?as={bot}", null), (HttpMethod.Get, $"notices?as={bot}", null), (HttpMethod.Get, $"reports?as={bot}", null),
            (HttpMethod.Post, $"commands?as={bot}", new { commandId = "abcdefgh-1", type = "seen", payload = new { throughMs = 1 } }),
        ];
        foreach (var (method, path, body) in all)
        {
            var (status, answer) = await ben.Send(method, $"{at}/{path}", body);
            Assert.True(status == 400 && answer.GetProperty("code").GetString() == "host_only", $"{path}: {status} {answer}");
            Assert.Equal(404, (await eve.Send(method, $"{at}/{path}", body)).Status);
        }
        // A person's seat is closed to the host too, and so are their colonies.
        Assert.Equal("not_a_bot", (await ada.Send(HttpMethod.Get, $"{at}/snapshot?as={benId}")).Body.GetProperty("code").GetString());
        Assert.Equal("not_a_bot", (await ada.Send(HttpMethod.Post, $"{at}/bots/{benId}/orders", new { action = "recall" })).Body.GetProperty("code").GetString());
        Assert.Equal("not_yours", (await ada.Send(HttpMethod.Post, $"{at}/grants", new { siteId = await ben.Home(), alloy = 5 })).Body.GetProperty("code").GetString());

        // Nor does any of it exist in an ordinary world, even for its host.
        var plain = (await ada.Post("/api/worlds", new { name = "Plain", seats = 4, rivals = 1, callSign = "Ada" })).GetProperty("worldId").GetString();
        foreach (var (path, body) in new (string, object)[] { ("bots", Spawn()), ("bots/all/orders", new { action = "look" }), ("bots/x/settings", new { autopilot = true }), ("grants", new { siteId = "O01", alloy = 5 }) })
            Assert.Equal("not_a_sandbox", (await ada.Send(HttpMethod.Post, $"/api/worlds/{plain}/{path}", body)).Body.GetProperty("code").GetString());
        Assert.Equal("not_a_sandbox", (await ada.Send(HttpMethod.Get, $"/api/worlds/{plain}/bots")).Body.GetProperty("code").GetString());
        Assert.Equal("not_a_bot", (await ada.Send(HttpMethod.Get, $"/api/worlds/{plain}/snapshot?as=rival-1")).Body.GetProperty("code").GetString());

        // The write is refused without the anti-forgery header.
        ada.Http.DefaultRequestHeaders.Remove("X-Farwake-Csrf");
        Assert.Equal(400, (await ada.Send(HttpMethod.Post, $"{at}/bots", Spawn())).Status);
    }

    [Fact]
    public async Task A_host_plays_a_bots_seat_and_sees_only_what_it_shows()
    {
        using var host = new Host();
        var ada = await Ground(host);
        var at = $"/api/worlds/{ada.World}";
        var bot = Id(await ada.Post($"{at}/bots", Spawn(name: "Stand-in")));
        await ada.Post($"{at}/bots/{bot}/settings", new { autopilot = false });
        var mine = await ada.Get($"{at}/snapshot");
        var theirs = await ada.Get($"{at}/snapshot?as={bot}");
        var me = mine.GetProperty("seat").GetString();
        Assert.Equal(me, theirs.GetProperty("seat").GetString());
        var view = theirs.GetProperty("view");
        Assert.Equal(bot, view.GetProperty("me").GetProperty("id").GetString());
        Assert.All(view.GetProperty("sites").EnumerateArray().Where(s => s.TryGetProperty("ownerId", out var o) && o.GetString() == me), s => Assert.False(s.TryGetProperty("colony", out _)));

        var home = view.GetProperty("me").GetProperty("homeId").GetString();
        var order = new { commandId = "abcdefgh-2", type = "build.enqueue", payload = new { siteId = home, structure = "mine" } };
        Assert.Equal(422, (await ada.Send(HttpMethod.Post, $"{at}/commands", order)).Status); // not from one's own seat
        Assert.Equal(200, (await ada.Send(HttpMethod.Post, $"{at}/commands?as={bot}", order)).Status);
        // Reports reach the bot's chair, not the host's.
        var target = (await ada.Home());
        await ada.Post($"{at}/bots/{bot}/orders", new { action = "scout", siteId = target });
        await ada.Post($"{at}/clock", new { action = "skip", ms = 12 * 3_600_000 });
        Assert.Contains((await ada.Get($"{at}/reports?as={bot}")).EnumerateArray(), r => r.GetProperty("siteId").GetString() == target);
        // The host cannot be shown the door while sitting elsewhere, and a bot sent away closes its chair.
        Assert.Equal("own_seat", (await ada.Send(HttpMethod.Delete, $"{at}/members/{me}?as={bot}")).Body.GetProperty("code").GetString());
        await ada.Send(HttpMethod.Delete, $"{at}/members/{bot}");
        Assert.Equal("not_a_bot", (await ada.Send(HttpMethod.Get, $"{at}/snapshot?as={bot}")).Body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task What_a_removed_person_knew_does_not_pass_to_a_bot()
    {
        using var host = new Host();
        var ada = await Ground(host);
        var at = $"/api/worlds/{ada.World}";
        async Task<Person> Friend(string name)
        {
            var token = (await ada.Post($"{at}/invites", new { maxUses = 1, hours = 1 })).GetProperty("token").GetString();
            var p = await host.Register(name);
            await p.Post($"/api/invites/{token}/accept", new { callSign = name });
            p.World = ada.World;
            return p;
        }
        var ben = await Friend("ben");
        var cat = await Friend("cat");
        Assert.Equal(200, (await cat.Order("alliance.create", new { name = "Quiet Pact", tag = "QP" })).Status);
        var benId = (await ben.View()).GetProperty("me").GetProperty("id").GetString()!;
        Assert.Equal(200, (await cat.Order("alliance.invite", new { playerId = benId })).Status);
        var pact = (await cat.View()).GetProperty("alliance").GetProperty("id").GetString();
        Assert.Equal(200, (await ben.Order("alliance.accept", new { allianceId = pact })).Status);
        var home = await ben.Home();
        var key = (await ben.View()).GetProperty("orbit").GetProperty("laneKey").GetString();
        Assert.Equal(200, (await ben.Order("fleet.launch", new { originId = home, targetId = await ada.Home(), mission = "scout", ships = new { scout = 1 }, laneKey = key })).Status);
        await ada.Post($"{at}/clock", new { action = "skip", ms = 12 * 3_600_000 });
        Assert.NotEmpty((await ben.Get($"{at}/reports")).EnumerateArray());

        await ada.Send(HttpMethod.Delete, $"{at}/members/{benId}");
        Assert.Equal(benId, Id(await ada.Post($"{at}/bots", Spawn(seatId: benId))));
        Assert.Empty((await ada.Get($"{at}/reports?as={benId}")).EnumerateArray());
        Assert.DoesNotContain((await ada.Get($"{at}/notices?as={benId}")).EnumerateArray(), n => n.GetProperty("kind").GetString() is "invite" or "scout");
        var view = (await ada.Get($"{at}/snapshot?as={benId}")).GetProperty("view");
        Assert.False(view.TryGetProperty("alliance", out _));
        Assert.All(view.GetProperty("sites").EnumerateArray(), s => Assert.False(s.TryGetProperty("intel", out _)));
    }

    [Fact]
    public async Task Bots_are_checked_kept_and_restored()
    {
        using var host = new Host();
        var ada = await Ground(host, bots: 3);
        var at = $"/api/worlds/{ada.World}";
        foreach (var bad in new object[]
        {
            Spawn(count: 0), Spawn(count: 11), Spawn(name: "<b>x</b>"), Spawn(name: "Two", count: 2), Spawn(seatId: "nobody"), Spawn(seatId: "seat-a"),
            new { count = 1, strength = "settled", everyMinutes = 0 }, new { count = 1, strength = "godlike", everyMinutes = 10 }, new { count = 1, strength = 2, everyMinutes = 10 },
        })
            Assert.Equal(400, (await ada.Send(HttpMethod.Post, $"{at}/bots", bad)).Status);
        Assert.Equal(3, (await ada.Get($"{at}/bots")).GetProperty("bots").GetArrayLength()); // a refusal leaves nothing half done
        Assert.Equal(400, (await ada.Send(HttpMethod.Post, "/api/sandboxes", new { fixture = "proving-ground", callSign = "Ada", bots = 11 })).Status);

        await ada.Post("/api/worlds/" + ada.World + "/clock", new { action = "skip", ms = 6 * 3_600_000 });
        Assert.Contains((await ada.Get($"{at}/bots")).GetProperty("bots").EnumerateArray(), b => b.GetProperty("recent").GetArrayLength() > 0);
        var names = (await ada.Get($"{at}/bots")).GetProperty("bots").EnumerateArray().Select(b => b.GetProperty("name").GetString()).Order().ToList();
        await ada.Post($"{at}/clock", new { action = "restore" });
        var after = (await ada.Get($"{at}/bots")).GetProperty("bots").EnumerateArray().ToList();
        Assert.Equal(names, after.Select(b => b.GetProperty("name").GetString()).Order());
        Assert.All(after, b => Assert.Equal(1, b.GetProperty("colonies").GetInt32()));
    }
}
