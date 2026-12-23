using Lumo.Api.Auth;
using Lumo.Core.Identity;
using Lumo.Core.Properties;

namespace Lumo.Api.Endpoints;

public static class PropertyEndpoints
{
    public static void MapProperties(this RouteGroupBuilder api)
    {
        api.MapGet("/properties", ([AsParameters] ListQuery q, PropertyService s, CancellationToken ct) => s.ListAsync(q.ToQuery(), ct)).Require(Permissions.BuildingsView);

        var sites = api.MapGroup("/sites");
        sites.MapGet("/{id:guid}", (Guid id, PropertyService s, CancellationToken ct) => s.GetSiteAsync(id, ct)).Require(Permissions.BuildingsView);
        sites.MapPost("/", async (SaveSite r, PropertyService s, CancellationToken ct) => new { id = await s.CreateSiteAsync(r, ct) }).Require(Permissions.BuildingsCreate);
        sites.MapPut("/{id:guid}", async (Guid id, SaveSite r, PropertyService s, CancellationToken ct) => { await s.UpdateSiteAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.BuildingsUpdate);
        sites.MapDelete("/{id:guid}", async (Guid id, PropertyService s, CancellationToken ct) => { await s.DeleteSiteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.BuildingsDelete);

        var buildings = api.MapGroup("/buildings");
        buildings.MapGet("/", (PropertyService s, CancellationToken ct) => s.OptionsAsync(ct)).Require(Permissions.BuildingsView);
        buildings.MapGet("/{id:guid}", (Guid id, PropertyService s, CancellationToken ct) => s.GetAsync(id, ct)).Require(Permissions.BuildingsView);
        buildings.MapPost("/", async (SaveBuilding r, PropertyService s, CancellationToken ct) => new { id = await s.CreateAsync(r, ct) }).Require(Permissions.BuildingsCreate);
        buildings.MapPut("/{id:guid}", async (Guid id, SaveBuilding r, PropertyService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.BuildingsUpdate);
        buildings.MapDelete("/{id:guid}", async (Guid id, PropertyService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.BuildingsDelete);
        buildings.MapGet("/{id:guid}/flats", (Guid id, FlatService s, CancellationToken ct) => s.ListAsync(id, ct)).Require(Permissions.BuildingsView);
        buildings.MapPost("/{id:guid}/flats", async (Guid id, SaveFlat r, FlatService s, CancellationToken ct) => new { id = await s.CreateAsync(id, r, ct) }).Require(Permissions.FlatsCreate);

        var flats = api.MapGroup("/flats");
        flats.MapPut("/{id:guid}", async (Guid id, SaveFlat r, FlatService s, CancellationToken ct) => { await s.UpdateAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.FlatsUpdate);
        flats.MapDelete("/{id:guid}", async (Guid id, FlatService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).Require(Permissions.FlatsDelete);
        flats.MapPost("/{id:guid}/meters", async (Guid id, SaveMeter r, FlatService s, CancellationToken ct) => new { id = await s.AddMeterAsync(id, r, ct) }).Require(Permissions.MetersCreate);

        var meters = api.MapGroup("/meters");
        meters.MapPut("/{id:guid}", async (Guid id, SaveMeter r, FlatService s, CancellationToken ct) => { await s.UpdateMeterAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.MetersUpdate);
        meters.MapPost("/{id:guid}/replace", async (Guid id, ReplaceMeter r, FlatService s, CancellationToken ct) => { await s.ReplaceMeterAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.MetersUpdate);
        meters.MapPut("/{id:guid}/sharing", async (Guid id, SaveSharing r, FlatService s, CancellationToken ct) => { await s.SetSharingAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.MetersUpdate);
        meters.MapPut("/{id:guid}/index", async (Guid id, SaveIndex r, FlatService s, CancellationToken ct) => { await s.SetIndexAsync(id, r, ct); return Results.NoContent(); }).Require(Permissions.MetersSetIndex);
        meters.MapDelete("/{id:guid}", async (Guid id, FlatService s, CancellationToken ct) => { await s.DeleteMeterAsync(id, ct); return Results.NoContent(); }).Require(Permissions.MetersDelete);
        meters.MapGet("/{id:guid}/readings", (Guid id, FlatService s, CancellationToken ct) => s.ReadingsAsync(id, ct)).Require(Permissions.BuildingsView);
    }
}
