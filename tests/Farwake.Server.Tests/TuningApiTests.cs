using System.Text.Json;

namespace Farwake.Server.Tests;

public class TuningApiTests
{
    private static async Task<Person> Ground(Host host, int bots = 0)
    {
        var p = await host.Register("ada");
        p.World = (await p.Post("/api/sandboxes", new { fixture = "proving-ground", callSign = "ada", bots })).GetProperty("worldId").GetString()!;
        await p.Post($"/api/worlds/{p.World}/clock", new { action = "pause" });
        return p;
    }

    /// <summary>The helper leaves nulls out of what it sends, so a null that matters is written by hand.</summary>
    private static JsonElement Raw(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    [Fact]
    public async Task Only_the_host_of_a_sandbox_changes_numbers()
    {
        using var host = new Host();
        var ada = await Ground(host);
        var at = $"/api/worlds/{ada.World}";
        var token = (await ada.Post($"{at}/invites", new { maxUses = 1, hours = 1 })).GetProperty("token").GetString();
        var ben = await host.Register("ben");
        await ben.Post($"/api/invites/{token}/accept", new { callSign = "Ben" });
        ben.World = ada.World;
        var eve = await host.Register("eve");
        (HttpMethod, string, object?)[] all =
        [
            (HttpMethod.Get, "tuning", null), (HttpMethod.Post, "tuning", new { production = 200 }), (HttpMethod.Post, "levels", new { siteId = await ben.Home(), levels = new { mine = 9 } }),
        ];
        foreach (var (method, path, body) in all)
        {
            var (status, answer) = await ben.Send(method, $"{at}/{path}", body);
            Assert.True(status == 400 && answer.GetProperty("code").GetString() == "host_only", $"{path}: {status} {answer}");
            Assert.Equal(404, (await eve.Send(method, $"{at}/{path}", body)).Status);
        }
        // Not even the host reaches into a person's colony.
        Assert.Equal("not_yours", (await ada.Send(HttpMethod.Post, $"{at}/levels", new { siteId = await ben.Home(), levels = new { mine = 9 } })).Body.GetProperty("code").GetString());

        var plain = (await ada.Post("/api/worlds", new { name = "Plain", seats = 4, rivals = 1, callSign = "Ada" })).GetProperty("worldId").GetString();
        foreach (var (method, path, body) in all) Assert.Equal("not_a_sandbox", (await ada.Send(method, $"/api/worlds/{plain}/{path}", body)).Body.GetProperty("code").GetString());

        ada.Http.DefaultRequestHeaders.Remove("X-Farwake-Csrf");
        Assert.Equal(400, (await ada.Send(HttpMethod.Post, $"{at}/tuning", new { production = 200 })).Status);
        Assert.Equal(0, (await ada.View()).GetProperty("rulesRevision").GetInt32());
    }

    [Fact]
    public async Task An_overloaded_sandbox_slows_down_and_can_still_be_paused()
    {
        // No patience at all: every settling runs one event and then gives way, as on a computer that is far too slow.
        using var host = new Host(settings: new() { ["Farwake:SandboxPatienceMs"] = "0" });
        var ada = await Ground(host, bots: 3);
        var at = $"/api/worlds/{ada.World}";
        async Task<(long Now, bool Behind)> Look() { var s = await ada.Get($"{at}/snapshot"); return (s.GetProperty("view").GetProperty("nowMs").GetInt64(), s.GetProperty("behind").GetBoolean()); }
        var start = (await Look()).Now;
        await ada.Post($"{at}/clock", new { action = "speed", speed = 3600 });
        await ada.Post($"{at}/clock", new { action = "resume" });
        host.Clock.Advance(TimeSpan.FromMinutes(1)); // sixty hours of play are due
        var slow = await Look();
        Assert.True(slow.Behind);
        Assert.InRange(slow.Now, start, start + 6 * 3_600_000L);
        await ada.Post($"{at}/clock", new { action = "pause" });
        var paused = await Look();
        Assert.False(paused.Behind);
        Assert.Equal(paused.Now, (await Look()).Now);
        // What the host asks for by name is always reached.
        await ada.Post($"{at}/clock", new { action = "skip", ms = 5 * 3_600_000 });
        Assert.Equal(paused.Now + 5 * 3_600_000L, (await Look()).Now);

        // An ordinary world is owed all of its time.
        ada.World = (await ada.Post("/api/worlds", new { name = "Plain", seats = 4, rivals = 2, callSign = "Ada" })).GetProperty("worldId").GetString()!;
        var before = (await ada.View()).GetProperty("nowMs").GetInt64();
        host.Clock.Advance(TimeSpan.FromHours(20));
        Assert.Equal(before + 20 * 3_600_000L, (await ada.View()).GetProperty("nowMs").GetInt64());
    }

    [Fact]
    public async Task Numbers_reach_everybody_are_checked_and_outlive_a_restore()
    {
        using var host = new Host();
        var ada = await Ground(host, bots: 2);
        var at = $"/api/worlds/{ada.World}";
        foreach (var bad in new object[]
        {
            new { production = 0 }, new { production = "lots" }, new { production = 12.5 }, new { travelSpeed = 100_000 }, new { victoryHours = -1 }, Raw("""{"ships":null}"""),
            new { ships = new { raider = new { strike = 0 } } }, new { ships = new { deathstar = new { strike = 5 } } }, Raw("""{"ships":{"raider":null}}"""),
        })
        {
            var (status, answer) = await ada.Send(HttpMethod.Post, $"{at}/tuning", bad);
            Assert.True(status == 400, $"{bad}: {status} {answer}");
        }
        await ada.Post($"{at}/tuning", new { production = 300, ships = new { raider = new { strike = 77 } } });
        Task<JsonElement> Rules() => ada.Get($"{at}/rules");
        Assert.Equal(77, (await Rules()).GetProperty("ships").GetProperty("raider").GetProperty("strike").GetInt32());
        Assert.NotEqual(77, (await ada.Get($"{at}/tuning")).GetProperty("ships").GetProperty("raider").GetProperty("strike").GetInt32()); // what is normal is still known
        Assert.Equal(1, (await ada.View()).GetProperty("rulesRevision").GetInt32());

        await ada.Post($"{at}/bots/all/settings", new { buildSpeed = 400, wishes = new { hauler = "high", raider = "off" } });
        foreach (var bad in new object[] { new { buildSpeed = 1 }, new { wishes = new { casino = "high" } }, new { wishes = new { raider = "often" } } })
            Assert.Equal(400, (await ada.Send(HttpMethod.Post, $"{at}/bots/all/settings", bad)).Status);
        var bot = (await ada.Get($"{at}/bots")).GetProperty("bots")[0];
        var (id, home) = (bot.GetProperty("id").GetString(), bot.GetProperty("homeId").GetString());
        await ada.Post($"{at}/levels", new { siteId = home, levels = new { shipyard = 8 } });
        await ada.Post($"{at}/bots/{id}/orders", new { action = "ships", siteId = home, text = "hauler", count = 2 });
        Assert.InRange((await ada.Send(HttpMethod.Post, $"{at}/bots/{id}/orders", new { action = "ships", siteId = home, text = "hauler", count = -3 })).Status, 400, 422);

        await ada.Post($"{at}/clock", new { action = "restore" });
        Assert.Equal(77, (await Rules()).GetProperty("ships").GetProperty("raider").GetProperty("strike").GetInt32());
        Assert.True((await ada.View()).GetProperty("rulesRevision").GetInt32() > 1);
        Assert.All((await ada.Get($"{at}/bots")).GetProperty("bots").EnumerateArray(), b =>
        {
            Assert.Equal(400, b.GetProperty("buildSpeed").GetInt32());
            Assert.Equal("high", b.GetProperty("wishes").GetProperty("hauler").GetString());
        });
    }
}
