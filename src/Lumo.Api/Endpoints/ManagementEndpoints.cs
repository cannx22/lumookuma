using Lumo.Api.Auth;
using Lumo.Core.Common;
using Lumo.Core.Identity;
using Lumo.Core.Resellers;

namespace Lumo.Api.Endpoints;

public sealed record SetPasswordRequest(string? Password);

public static class ManagementEndpoints
{
    public static void MapManagement(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/users");
        users.MapGet("/", ([AsParameters] ListQuery q, UserService s, CancellationToken ct) => s.ListAsync(q.ToQuery(), ct)).Require(Permissions.UsersView);
        users.MapPost("/", (SaveUser r, UserService s, CancellationToken ct) => s.CreateAsync(r, ct)).Require(Permissions.UsersCreate);
        users.MapPut("/{id:guid}", async (Guid id, SaveUser r, UserService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.UsersUpdate);
        users.MapPut("/{id:guid}/password", async (Guid id, SetPasswordRequest r, UserService s, CancellationToken ct) => { await s.SetPasswordAsync(id, r.Password, ct); return Results.NoContent(); }).Require(Permissions.UsersSetPassword);
        users.MapDelete("/{id:guid}", async (Guid id, UserService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.UsersDelete);

        var roles = api.MapGroup("/roles");
        roles.MapGet("/", (RoleService s, CancellationToken ct) => s.ListAsync(ct)).Require(Permissions.RolesView);
        roles.MapGet("/permissions", (RoleService s) => s.Catalog()).Require(Permissions.RolesView);
        roles.MapPost("/", async (SaveRole r, RoleService s, CancellationToken ct) => new { id = await s.CreateAsync(r, ct) }).Require(Permissions.RolesCreate);
        roles.MapPut("/{id:guid}", async (Guid id, SaveRole r, RoleService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.RolesUpdate);
        roles.MapDelete("/{id:guid}", async (Guid id, RoleService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.RolesDelete);

        var resellers = api.MapGroup("/resellers");
        resellers.MapGet("/", ([AsParameters] ListQuery q, int? cityId, bool? pending, ResellerService s, CancellationToken ct) => s.ListAsync(q.ToQuery(), cityId, pending == true, ct)).Require(Permissions.ResellersView);
        resellers.MapGet("/{id:guid}", (Guid id, ResellerService s, CancellationToken ct) => s.GetAsync(id, ct)).Require(Permissions.ResellersView);
        resellers.MapPost("/", (SaveReseller r, ResellerService s, CancellationToken ct) => s.CreateAsync(r, ct)).Require(Permissions.ResellersCreate);
        resellers.MapPost("/{id:guid}/approve", async (Guid id, ResellerService s, CancellationToken ct) => { await s.ApproveAsync(id, ct); return Results.NoContent(); }).Require(Permissions.ResellersCreate);
        resellers.MapPost("/{id:guid}/reset-password", (Guid id, ResellerService s, CancellationToken ct) => s.ResetPasswordAsync(id, ct)).Require(Permissions.ResellersResetPassword);
        resellers.MapPut("/{id:guid}", async (Guid id, SaveReseller r, ResellerService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.ResellersUpdate);
        resellers.MapDelete("/{id:guid}", async (Guid id, ResellerService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.ResellersDelete);
        resellers.MapGet("/{id:guid}/logo", (Guid id, ResellerService s, CancellationToken ct) => LogoAsync(id, s, ct)).Require(Permissions.ResellersView);
        resellers.MapPut("/{id:guid}/logo", (Guid id, HttpRequest r, ResellerService s, CancellationToken ct) => SetLogoAsync(id, r, s, ct)).Require(Permissions.ResellersUpdate);
        resellers.MapDelete("/{id:guid}/logo", async (Guid id, ResellerService s, CancellationToken ct) => { await s.SetLogoAsync(id, null, ct); return Results.NoContent(); }).Require(Permissions.ResellersUpdate);

        resellers.MapGet("/{id:guid}/package", (Guid id, PackageService s, CancellationToken ct) => s.GetAsync(id, ct)).Require(Permissions.ResellersView);
        resellers.MapPut("/{id:guid}/package", async (Guid id, SavePackage r, PackageService s, CancellationToken ct) => { await s.SaveAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.ResellersUpdate);
        api.MapGet("/package", (CurrentUser u, PackageService s, CancellationToken ct) => s.GetAsync(u.RequireReseller(), ct)).AnyUser();

        var profile = api.MapGroup("/profile");
        profile.MapGet("/", (ResellerService s, CancellationToken ct) => s.GetOwnAsync(ct)).Require(Permissions.ProfileView);
        profile.MapPut("/", async (SaveProfile r, ResellerService s, CancellationToken ct) => { await s.UpdateOwnAsync(r, ct); return Results.NoContent(); }).Require(Permissions.ProfileUpdate);
        profile.MapGet("/logo", (ResellerService s, CancellationToken ct) => LogoAsync(null, s, ct)).Require(Permissions.ProfileView);
        profile.MapPut("/logo", (HttpRequest r, ResellerService s, CancellationToken ct) => SetLogoAsync(null, r, s, ct)).Require(Permissions.ProfileUpdate);
        profile.MapDelete("/logo", async (ResellerService s, CancellationToken ct) => { await s.SetLogoAsync(null, null, ct); return Results.NoContent(); }).Require(Permissions.ProfileUpdate);
    }

    private static async Task<IResult> LogoAsync(Guid? id, ResellerService s, CancellationToken ct)
    {
        var (data, type) = await s.GetLogoAsync(id, ct);
        return Results.File(data, type);
    }

    /// <summary>Gövde doğrudan görselin kendisidir (multipart değil).</summary>
    private static async Task<IResult> SetLogoAsync(Guid? id, HttpRequest request, ResellerService s, CancellationToken ct)
    {
        const int limit = 1024 * 1024 + 1;
        using var ms = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while (ms.Length < limit && (read = await request.Body.ReadAsync(buffer, ct)) > 0) ms.Write(buffer, 0, read);
        await s.SetLogoAsync(id, ms.ToArray(), ct);
        return Results.NoContent();
    }
}

public sealed record ListQuery(int? Page, int? PageSize, string? Search)
{
    public PageQuery ToQuery() => new(Page ?? 1, PageSize ?? 25, Search);
}
