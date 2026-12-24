using System.Threading.RateLimiting;
using Farwake.Server.Api;
using Farwake.Server.Data;
using Farwake.Server.Worlds;
using Farwake.Sim;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var dataDir = Path.GetFullPath(builder.Configuration["Farwake:DataDir"] ?? Path.Combine(builder.Environment.ContentRootPath, "saves"));
Directory.CreateDirectory(dataDir);
var dbPath = Path.Combine(dataDir, "farwake.db");
var connection = new SqliteConnectionStringBuilder { DataSource = dbPath, ForeignKeys = true, DefaultTimeout = 15 }.ToString();

// `backup <file>` makes a consistent copy even while the server is running.
if (args is ["backup", var target])
{
    if (File.Exists(target)) { Console.Error.WriteLine($"{target} already exists. Nothing was written."); return 1; }
    using var source = new SqliteConnection(connection);
    source.Open();
    using var cmd = source.CreateCommand();
    cmd.CommandText = "VACUUM INTO $file";
    cmd.Parameters.AddWithValue("$file", Path.GetFullPath(target));
    cmd.ExecuteNonQuery();
    Console.WriteLine($"Backed up {dbPath} to {Path.GetFullPath(target)}");
    return 0;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContextFactory<Db>(o => o.UseSqlite(connection));
builder.Services.AddDataProtection().SetApplicationName("Farwake").PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddIdentityCore<AppUser>(o =>
{
    o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._";
    o.Password.RequiredLength = 10;
    o.Password.RequireNonAlphanumeric = o.Password.RequireDigit = o.Password.RequireUppercase = false;
    o.Lockout.MaxFailedAccessAttempts = 8;
}).AddEntityFrameworkStores<Db>().AddSignInManager();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "farwake";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.HttpOnly = true;
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-Farwake-Csrf"; o.Cookie.Name = "farwake-csrf"; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddSignalR();
builder.Services.AddResponseCompression();
builder.Services.AddSingleton<WorldRegistry>();
builder.Services.AddHostedService(s => s.GetRequiredService<WorldRegistry>());
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Encoder = SimJson.Options.Encoder;
    foreach (var c in SimJson.Options.Converters) o.SerializerOptions.Converters.Add(c); // enums by name, never by number
    o.SerializerOptions.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64 * 1024);

var loosen = builder.Configuration.GetValue("Farwake:RateLimitFactor", 1);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.OnRejected = async (c, ct) => await c.HttpContext.Response.WriteAsJsonAsync(new { ok = false, code = "slow_down", message = "Too many requests. Wait a moment and try again." }, ct);
    void Policy(string name, int perMinute) => o.AddPolicy(name, http => RateLimitPartition.GetSlidingWindowLimiter(
        http.User.Identity?.IsAuthenticated == true ? http.User.UserId() : http.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new SlidingWindowRateLimiterOptions { PermitLimit = perMinute * loosen, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6 }));
    Policy("auth", 15);
    Policy("invite", 30);
    Policy("create", 12);
    Policy("command", 120);
    Policy("read", 600);
});

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

app.UseResponseCompression();
app.Use(async (http, next) =>
{
    var h = http.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "same-origin";
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.Use(async (http, next) =>
{
    // Every state-changing API call needs the token as well as the same-site cookie.
    if (http.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
        && !await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
    {
        http.Response.StatusCode = 400;
        await http.Response.WriteAsJsonAsync(new { ok = false, code = "csrf", message = "Your session changed. Reload and try again." });
        return;
    }
    await next();
});

app.MapAccounts();
app.MapWorlds();
app.MapHub<WorldHub>("/hub");
app.MapGet("/healthz", () => Results.Ok(new { ok = true, app = "farwake" }));
app.Map("/api/{**rest}", () => Accounts.Fail(404, "not_found", "There is nothing here."));
app.MapFallbackToFile("index.html");
app.Run();
return 0;

public partial class Program;
