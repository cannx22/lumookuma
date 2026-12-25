using Lumo.Api.Auth;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Documents;

namespace Lumo.Api.Endpoints;

public static class MonitorEndpoints
{
    public static void MapMonitor(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", (MonitorService s, CancellationToken ct) => s.DashboardAsync(ct)).Require(Permissions.BuildingsView);
        api.MapGet("/overview", (MonitorService s, CancellationToken ct) => s.OverviewAsync(ct)).Require(Permissions.ResellersView);
        api.MapGet("/dashboard/charts", (MonitorService s, CancellationToken ct) => s.ChartsAsync(false, ct)).Require(Permissions.BuildingsView);
        api.MapGet("/overview/charts", (MonitorService s, CancellationToken ct) => s.ChartsAsync(true, ct)).Require(Permissions.ResellersView);
        api.MapGet("/meters/problems", ([AsParameters] ListQuery q, string? kind, Guid? buildingId, MonitorService s, CancellationToken ct) =>
            s.ProblemsAsync(q.ToQuery(), Enum.TryParse<MeterProblem>(kind, true, out var k) ? k : MeterProblem.All, buildingId, ct)).Require(Permissions.BuildingsView);
        api.MapGet("/events", ([AsParameters] ListQuery q, string? kind, Guid? buildingId, Guid? resellerId, MonitorService s, CancellationToken ct) =>
            s.EventsAsync(q.ToQuery(), Enum.TryParse<DeviceEventKind>(kind, true, out var k) ? k : null, buildingId, resellerId, ct)).Require(Permissions.EventsView);
        api.MapGet("/audit", ([AsParameters] ListQuery q, Guid? resellerId, MonitorService s, CancellationToken ct) => s.AuditAsync(q.ToQuery(), resellerId, ct)).Require(Permissions.AuditView);
        api.MapGet("/reports/buildings", (DateOnly? from, DateOnly? to, MonitorService s, CancellationToken ct) => s.BuildingReportAsync(from, to, ct)).Require(Permissions.ReportsView);
        api.MapGet("/reports/buildings/excel", async (DateOnly? from, DateOnly? to, MonitorService s, CancellationToken ct) =>
            Results.File(ReportExcel.Buildings(await s.BuildingReportAsync(from, to, ct), from, to), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "bina-raporu.xlsx")).Require(Permissions.ReportsView);
        api.MapGet("/reports/resellers", (MonitorService s, CancellationToken ct) => s.ResellerReportAsync(ct)).Require(Permissions.ResellersView);
    }
}
