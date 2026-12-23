using Lumo.Api.Auth;
using Lumo.Billing;
using Lumo.Core.Identity;
using Lumo.Core.Terms;

namespace Lumo.Api.Endpoints;

public static class TermEndpoints
{
    public static void MapTerms(this RouteGroupBuilder api)
    {
        var terms = api.MapGroup("/terms");
        terms.MapGet("/", ([AsParameters] ListQuery q, Guid? buildingId, Guid? siteId, bool? approved, TermService s, CancellationToken ct) => s.ListAsync(q.ToQuery(), buildingId, siteId, approved, ct)).Require(Permissions.TermsView);
        terms.MapGet("/{id:guid}", (Guid id, TermService s, CancellationToken ct) => s.GetAsync(id, ct)).Require(Permissions.TermsView);
        terms.MapGet("/draft", (Guid? buildingId, Guid? siteId, string? type, TermService s, CancellationToken ct) =>
            s.DraftAsync(buildingId, siteId, Enum.TryParse<TermType>(type, true, out var t) ? t : TermType.Winter, ct)).Require(Permissions.TermsCreate);
        terms.MapPost("/", async (CreateTerms r, TermService s, CancellationToken ct) => new { ids = await s.CreateAsync(r, ct) }).Require(Permissions.TermsCreate);
        terms.MapPost("/reset", async (ResetTerms r, TermService s, CancellationToken ct) => new { ids = await s.CreateResetAsync(r, ct) }).Require(Permissions.TermsCreate);
        terms.MapPost("/approve", async (TermIds r, TermService s, CancellationToken ct) => { await s.ApproveAsync(r, ct); return Results.NoContent(); }).Require(Permissions.TermsApprove);
        terms.MapPost("/revert", async (TermIds r, TermService s, CancellationToken ct) => { await s.RevertAsync(r, ct); return Results.NoContent(); }).Require(Permissions.TermsRevert);
        terms.MapPost("/delete", async (TermIds r, TermService s, CancellationToken ct) => { await s.DeleteAsync(r, ct); return Results.NoContent(); }).Require(Permissions.TermsDelete);

        api.MapGet("/buildings/{id:guid}/costs", (Guid id, ExtraCostService s, CancellationToken ct) => s.ListAsync(id, ct)).Require(Permissions.TermsView);
        api.MapPost("/buildings/{id:guid}/costs", async (Guid id, SaveExtraCost r, ExtraCostService s, CancellationToken ct) => new { id = await s.CreateAsync(id, r, ct) }).Require(Permissions.CostsManage);
        api.MapPut("/costs/{id:guid}", async (Guid id, SaveExtraCost r, ExtraCostService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.CostsManage);
        api.MapDelete("/costs/{id:guid}", async (Guid id, ExtraCostService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.CostsManage);
    }
}
