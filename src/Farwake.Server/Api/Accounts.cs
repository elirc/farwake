using System.Security.Claims;
using Farwake.Server.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;

namespace Farwake.Server.Api;

public sealed record Credentials(string? Name, string? Password);

public static class Accounts
{
    public static string UserId(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public static IResult Fail(int status, string code, string message) => Results.Json(new { ok = false, code, message }, statusCode: status);

    public static void MapAccounts(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/session", (HttpContext http, IAntiforgery csrf) =>
        {
            var token = csrf.GetAndStoreTokens(http).RequestToken;
            return Results.Ok(new { name = http.User.Identity?.Name, csrf = token });
        });

        app.MapPost("/api/register", async (Credentials c, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
        {
            var user = new AppUser { UserName = c.Name?.Trim() };
            var made = await users.CreateAsync(user, c.Password ?? "");
            if (!made.Succeeded) return Fail(400, "register", string.Join(" ", made.Errors.Select(e => e.Description)));
            await signIn.SignInAsync(user, isPersistent: true);
            return Results.Ok(new { name = user.UserName });
        }).RequireRateLimiting("auth");

        app.MapPost("/api/login", async (Credentials c, SignInManager<AppUser> signIn) =>
        {
            var r = await signIn.PasswordSignInAsync(c.Name?.Trim() ?? "", c.Password ?? "", isPersistent: true, lockoutOnFailure: true);
            return r.Succeeded ? Results.Ok(new { name = c.Name!.Trim() })
                : r.IsLockedOut ? Fail(429, "locked", "Too many attempts. Try again in a few minutes.")
                : Fail(401, "login", "That name and password do not match.");
        }).RequireRateLimiting("auth");

        app.MapPost("/api/logout", async (SignInManager<AppUser> signIn) => { await signIn.SignOutAsync(); return Results.Ok(new { ok = true }); });
    }
}
