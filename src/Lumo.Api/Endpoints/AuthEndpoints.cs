using Lumo.Api.Auth;
using Lumo.Core.Identity;
using Lumo.Core.Locations;
using Lumo.Core.Resellers;

namespace Lumo.Api.Endpoints;

public sealed record LoginRequest(string? Email, string? Password, bool Remember);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public sealed record ForgotRequest(string? Email);
public sealed record ResetRequest(string? Token, string? NewPassword);
public sealed record SwitchRequest(Guid ResellerId);

public static class AuthEndpoints
{
    public static void MapAuth(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/auth");
        g.MapPost("/login", async (LoginRequest r, AuthService auth, HttpContext ctx, CancellationToken ct) =>
        {
            var (token, persistent, expires) = await auth.LoginAsync(r.Email, r.Password, r.Remember, ctx.Request.Headers.UserAgent, ct);
            ctx.Response.Cookies.Append(SessionAuthentication.CookieName, token, new CookieOptions
            {
                // Süreyi sunucu yönetir; kalıcı çerez tarayıcıda uzun durur ama oturum bitince işe yaramaz.
                HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = ctx.Request.IsHttps, Path = "/",
                Expires = persistent ? DateTimeOffset.UtcNow.AddDays(365) : null
            });
            return Results.Ok(new { expiresAt = expires });
        }).AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/forgot-password", async (ForgotRequest r, AuthService auth, CancellationToken ct) =>
        {
            await auth.ForgotPasswordAsync(r.Email, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/reset-password", async (ResetRequest r, AuthService auth, CancellationToken ct) =>
        {
            await auth.ResetPasswordAsync(r.Token, r.NewPassword, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth");

        g.MapPost("/sign-up", async (SignUp r, ResellerService s, CancellationToken ct) =>
        {
            await s.SignUpAsync(r, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth");

        g.MapPost("/logout", async (AuthService auth, HttpContext ctx, CancellationToken ct) =>
        {
            await auth.LogoutAsync(ct);
            ctx.Response.Cookies.Delete(SessionAuthentication.CookieName);
            return Results.NoContent();
        }).AnyUser(true);
        g.MapGet("/me", (CurrentUser u) => new
        {
            id = u.UserId, u.FullName, u.Email, u.Kind, u.MustChangePassword, u.ResellerId, u.ResellerName, u.LogoVersion, u.IsActing, u.CanSwitch, permissions = u.Permissions.Order()
        }).AnyUser(true);
        // Menüdeki logo: bayinin bütün kullanıcıları görür. Adres logo değişince değiştiği için önbellekte kalabilir.
        g.MapGet("/logo", async (ResellerService s, HttpContext ctx, CancellationToken ct) =>
        {
            var (data, type) = await s.GetLogoAsync(null, ct);
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(data, type);
        }).AnyUser(true);
        g.MapPost("/change-password", async (ChangePasswordRequest r, AuthService auth, CancellationToken ct) =>
        {
            await auth.ChangePasswordAsync(r.CurrentPassword, r.NewPassword, ct);
            return Results.NoContent();
        }).AnyUser(true).RequireRateLimiting("auth");
        // Bayi hesabındayken de başka bayiye geçilebilsin diye yetki, etkin yetkilerden değil yöneticinin kendi rolünden denetlenir (AuthService).
        g.MapGet("/resellers", (AuthService auth, CancellationToken ct) => auth.SwitchTargetsAsync(ct)).AnyUser();
        g.MapPost("/switch-reseller", async (SwitchRequest r, AuthService auth, CancellationToken ct) =>
        {
            await auth.SwitchResellerAsync(r.ResellerId, ct);
            return Results.NoContent();
        }).AnyUser();
        g.MapDelete("/switch-reseller", async (AuthService auth, CancellationToken ct) =>
        {
            await auth.EndSwitchAsync(ct);
            return Results.NoContent();
        }).AnyUser();

        api.MapGet("/cities", (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Turkiye.Cities;
        }).AllowAnonymous();
    }
}
