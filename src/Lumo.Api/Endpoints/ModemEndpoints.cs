using Lumo.Api.Auth;
using Lumo.Core.Identity;
using Lumo.Core.Metering;

namespace Lumo.Api.Endpoints;

public static class ModemEndpoints
{
    public static void MapModems(this RouteGroupBuilder api)
    {
        var modems = api.MapGroup("/modems");
        modems.MapGet("/", ([AsParameters] ListQuery q, Guid? buildingId, bool? free, string? state, ModemService s, CancellationToken ct) =>
            s.ListAsync(q.ToQuery(), buildingId, free == true, Enum.TryParse<ModemState>(state, true, out var x) ? x : null, ct)).Require(Permissions.ModemsView);
        modems.MapGet("/summary", (ModemService s, CancellationToken ct) => s.SummaryAsync(ct)).Require(Permissions.ModemsView);
        modems.MapGet("/unknown", (ModemService s, CancellationToken ct) => s.UnknownAsync(ct)).Require(Permissions.ModemsUnknown);
        modems.MapPost("/", async (SaveModem r, ModemService s, CancellationToken ct) => new { id = await s.CreateAsync(r, ct) }).Require(Permissions.ModemsManage);
        modems.MapPut("/{id:guid}", async (Guid id, SaveModem r, ModemService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.ModemsManage);
        modems.MapDelete("/{id:guid}", async (Guid id, ModemService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.ModemsManage);

        api.MapGet("/buildings/{id:guid}/reading", (Guid id, ReadingQueue q, CancellationToken ct) => q.ProgressAsync(id, ct)).Require(Permissions.BuildingsView);
        api.MapPost("/buildings/{id:guid}/reading", (Guid id, StartReading r, ModemService s, CancellationToken ct) => s.StartBuildingAsync(id, r, ct)).Require(Permissions.ReadingsStart);
        api.MapDelete("/buildings/{id:guid}/reading", async (Guid id, ModemService s, CancellationToken ct) => { await s.CancelAsync(id, ct); return Results.NoContent(); }).Require(Permissions.ReadingsStart);
        api.MapPost("/sites/{id:guid}/reading", async (Guid id, ModemService s, CancellationToken ct) => new { started = await s.StartSiteAsync(id, ct) }).Require(Permissions.ReadingsStart);
    }
}
