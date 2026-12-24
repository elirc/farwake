using System.Net.Http.Json;
using System.Text.Json;
using Farwake.Server.Data;
using Farwake.Sim;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Farwake.Server.Tests;

/// <summary>Wall time the test controls. World time follows from it, exactly as in production.</summary>
public sealed class ManualClock : TimeProvider
{
    private long _ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref _ms));
    public void Advance(TimeSpan by) => Interlocked.Add(ref _ms, (long)by.TotalMilliseconds);
}

/// <summary>The real application over a real SQLite file. Dispose and create another on the same folder to restart it.</summary>
public sealed class Host : WebApplicationFactory<Program>
{
    public string Dir { get; }
    public ManualClock Clock { get; }
    private readonly bool _keep;
    private readonly Dictionary<string, string> _settings;

    public Host(string? dir = null, ManualClock? clock = null, bool keep = false, Dictionary<string, string>? settings = null)
    {
        _settings = settings ?? [];
        Dir = dir ?? Directory.CreateTempSubdirectory("farwake-test-").FullName;
        Clock = clock ?? new ManualClock();
        _keep = keep;
    }

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseSetting("Farwake:DataDir", Dir);
        b.UseSetting("Farwake:RateLimitFactor", "1000");
        b.UseSetting("Logging:LogLevel:Default", "Error");
        foreach (var (k, v) in _settings) b.UseSetting(k, v);
        b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(Clock));
    }

    public async Task<Person> Register(string name)
    {
        var p = new Person(CreateClient(new() { AllowAutoRedirect = false }));
        await p.Session();
        (await p.Http.PostAsJsonAsync("/api/register", new { name, password = "a long test phrase" })).EnsureSuccessStatusCode();
        await p.Session();
        return p;
    }

    public async Task<T> Db<T>(Func<Db, Task<T>> f)
    {
        await using var db = await Services.GetRequiredService<IDbContextFactory<Db>>().CreateDbContextAsync();
        return await f(db);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();
        if (!_keep) try { Directory.Delete(Dir, true); } catch (IOException) { }
    }
}

public sealed class Person(HttpClient http)
{
    public HttpClient Http { get; } = http;
    public string World { get; set; } = "";

    public async Task Session()
    {
        var s = await Http.GetFromJsonAsync<JsonElement>("/api/session");
        Http.DefaultRequestHeaders.Remove("X-Farwake-Csrf");
        Http.DefaultRequestHeaders.Add("X-Farwake-Csrf", s.GetProperty("csrf").GetString());
    }

    public async Task<(int Status, JsonElement Body)> Send(HttpMethod method, string path, object? body = null)
    {
        using var req = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, options: SimJson.Options) };
        using var res = await Http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return ((int)res.StatusCode, text.Length == 0 || res.Content.Headers.ContentType?.MediaType?.Contains("json") != true ? default : JsonSerializer.Deserialize<JsonElement>(text));
    }

    public async Task<JsonElement> Get(string path) { var (s, b) = await Send(HttpMethod.Get, path); Assert.Equal(200, s); return b; }
    public async Task<JsonElement> Post(string path, object? body = null) { var (s, b) = await Send(HttpMethod.Post, path, body ?? new { }); Assert.True(s == 200, $"{path}: {s} {b}"); return b; }
    public Task<(int Status, JsonElement Body)> Order(string type, object payload, string? id = null) =>
        Send(HttpMethod.Post, $"/api/worlds/{World}/commands", new { commandId = id ?? Guid.NewGuid().ToString(), type, payload });
    public async Task<JsonElement> View() => (await Get($"/api/worlds/{World}/snapshot")).GetProperty("view");
    public async Task<JsonElement> Site(string id) => (await View()).GetProperty("sites").EnumerateArray().Single(s => s.GetProperty("id").GetString() == id);
    public async Task<string> Home() => (await View()).GetProperty("me").GetProperty("homeId").GetString()!;
}
