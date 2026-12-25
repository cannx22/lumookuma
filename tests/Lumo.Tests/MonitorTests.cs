using System.Net;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Lumo.Core.Metering;

namespace Lumo.Tests;

public class MonitorTests(Rig rig) : IClassFixture<Rig>
{
    private static int N(JsonNode n, string f) => n[f]!.GetValue<int>();
    private static JsonNode T(JsonNode dashboard) => dashboard["totals"]!;

    [Fact]
    public async Task Ana_sayfa_ve_sorunlu_sayaclar_dogru_sayar()
    {
        var r = await rig.ResellerAsync();
        var c = r.Client;
        var empty = await c.GetAsync("dashboard");
        Assert.Equal((0, 0, 0), (N(T(empty), "meters"), N(T(empty), "modems"), N(empty, "waitingTermCount")));
        var s = await TermBodies.SetupAsync(c, "Çınar Apartmanı");
        var unread = await c.IdAsync($"flats/{s.Flats[0]}/meters", PropertyBodies.Meter("7777"));
        await rig.DbAsync(x => x.UseReseller(r.Id), async db =>
        {
            (await db.Meters.FindAsync(s.Heat[0]))!.IsDefective = true;
            (await db.Meters.FindAsync(s.Heat[0]))!.Problem = "Sayaç yanıt vermedi.";
            (await db.Meters.FindAsync(s.Water[0]))!.Problem = "Ters bağlantı.";
            db.Add(new DeviceEvent { ResellerId = r.Id, BuildingId = s.Building, Kind = DeviceEventKind.MeterFailed, Detail = "1001: 100% dolu" });
            return await db.SaveChangesAsync();
        });
        await c.TermAsync(TermBodies.Create("Yaz", (s.Building, 9000))).ContinueWith(t => Assert.True(t.IsFaulted));
        var d = await c.GetAsync("dashboard");
        Assert.Equal((0, 1, 2, 3), (N(T(d), "sites"), N(T(d), "buildings"), N(T(d), "flats"), N(T(d), "metersRead")));
        Assert.Equal((5, 1, 1, 1), (N(T(d), "meters"), N(T(d), "defective"), N(T(d), "warnings"), N(T(d), "unread")));
        var charts = await c.GetAsync("dashboard/charts");
        Assert.Equal((5, 3), (charts["types"]!.AsArray().Sum(x => N(x!, "total")), charts["types"]!.AsArray().Sum(x => N(x!, "read"))));
        Assert.Equal((s.Building, 5, 3), (charts["lowest"]!.AsArray().Single()!["id"]!.GetValue<Guid>(), N(charts["lowest"]![0]!, "total"), N(charts["lowest"]![0]!, "read")));
        Assert.Equal(1, N(charts["days"]!.AsArray().Last()!, "failed"));
        foreach (var (kind, n) in new[] { ("all", 3), ("defective", 1), ("warning", 1), ("unread", 1) }) Assert.Equal(n, N(await c.GetAsync($"meters/problems?kind={kind}"), "total"));
        Assert.Equal(unread, (await c.GetAsync("meters/problems?search=7777"))["items"]![0]!["id"]!.GetValue<Guid>());
        Assert.Equal(3, N(await c.GetAsync("meters/problems?search=cinar"), "total"));
        Assert.Equal(1, N(await c.GetAsync("events?kind=meterFailed&search=100%25"), "total"));
        Assert.Equal(0, N(await c.GetAsync("events?search=100_"), "total"));
        // Modem atanınca okuma sıraya girer; modem bağlanmasa da ana sayfada görünür.
        Assert.Empty(d["active"]!.AsArray());
        await c.IdAsync("modems", new() { ["imei"] = ModemSimulatoru.SimulatedModem.MakeImei(Random.Shared.NextInt64(1_000_000_000)), ["buildingId"] = s.Building });
        d = await c.GetAsync("dashboard");
        var active = d["active"]!.AsArray().Single()!;
        Assert.Equal((5, 0, false, 1, 0, 1), (N(active, "total"), N(active, "done"), active["modemOnline"]!.GetValue<bool>(), N(T(d), "modems"), N(T(d), "modemsOnline"), N(T(d), "modemsWaiting")));
        await c.DeleteAsync($"buildings/{s.Building}");
        Assert.Empty((await c.GetAsync("dashboard"))["active"]!.AsArray());
        Assert.Equal("Silinmiş bina", (await c.GetAsync("events?kind=meterFailed"))["items"]![0]!["buildingName"]!.GetValue<string>());
        Assert.Equal(0, N(await c.GetAsync("meters/problems"), "total"));
    }

    [Fact]
    public async Task Rapor_yalniz_onayli_donemleri_toplar_ve_excel_ayni_toplami_verir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        var id = await c.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        Assert.Equal(1, N(await c.GetAsync("dashboard"), "waitingTermCount"));
        Assert.Empty((await c.GetAsync("reports/buildings")).AsArray());
        await c.PostAsync("terms/approve", TermBodies.Ids(id));
        await c.PostAsync("terms/approve", TermBodies.Ids((await c.PostAsync("terms/reset", new { buildingIds = new[] { s.Building }, name = "Devir" }))["ids"]![0]!.GetValue<Guid>()));
        var row = (await c.GetAsync("reports/buildings?from=2026-12-01&to=2026-12-01")).AsArray().Single()!;
        Assert.Equal((1, 9000, 1200, 9), (N(row, "terms"), row.Number("gasInvoices"), row.Number("heating"), row.Number("hotWater")));
        Assert.Equal((await c.GetAsync($"terms/{id}")).Number("invoiceTotal"), row.Number("invoiceTotal"));
        Assert.Empty((await c.GetAsync("reports/buildings?from=2026-12-02")).AsArray());
        await c.FailsAsync(HttpStatusCode.BadRequest, "GET", "reports/buildings?from=2026-12-02&to=2026-12-01");
        var file = await (await c.SendAsync("GET", "reports/buildings/excel")).Content.ReadAsByteArrayAsync();
        using var book = new XLWorkbook(new MemoryStream(file));
        Assert.Equal(row.Number("invoiceTotal")!.Value, book.Worksheet(1).Cell(6, 5).GetDouble(), 2);
    }

    [Fact]
    public async Task Kayitlar_bayiler_arasinda_sizmaz_yonetici_hepsini_gorur()
    {
        var a = await rig.ResellerAsync("Bayi Alfa");
        var b = await rig.ResellerAsync("Bayi Beta");
        var building = await a.Client.IdAsync("buildings", PropertyBodies.Building("Gizli Bina", null, 1, 1));
        await a.Client.IdAsync($"flats/{(await a.Client.GetAsync($"buildings/{building}/flats"))[0]!["id"]}/meters", PropertyBodies.Meter("555"));
        await a.Client.IdAsync("modems", new() { ["imei"] = ModemSimulatoru.SimulatedModem.MakeImei(Random.Shared.NextInt64(1_000_000_000)), ["buildingId"] = building });
        Assert.Contains("Gizli Bina", (await a.Client.GetAsync("audit")).ToJsonString());
        foreach (var path in new[] { "audit", "events", "meters/problems", "dashboard", "reports/buildings" })
        {
            var text = (await b.Client.GetAsync(path)).ToJsonString();
            Assert.DoesNotContain("Gizli Bina", text);
            Assert.DoesNotContain("Alfa", text);
        }
        Assert.Equal(0, N(T(await b.Client.GetAsync("dashboard")), "modems"));
        // Bayiyi açan yöneticinin adı bayiye gösterilmez.
        Assert.DoesNotContain((await (await rig.AdminAsync()).GetAsync("auth/me"))["fullName"]!.GetValue<string>(), (await b.Client.GetAsync("audit?pageSize=200"))["items"]!.AsArray().Select(x => x!["userName"]?.GetValue<string>()));
        await b.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "reports/resellers");

        var admin = await rig.AdminAsync();
        Assert.Contains("Bayi Alfa", (await admin.GetAsync("audit?search=Gizli")).ToJsonString());
        var row = (await admin.GetAsync("reports/resellers")).AsArray().Single(x => x!["name"]!.GetValue<string>() == "Bayi Alfa")!;
        Assert.Equal((1, 1, 0), (N(row, "buildings"), N(row, "modems"), N(row, "modemsOnline")));
        await admin.FailsAsync(HttpStatusCode.Forbidden, "GET", "dashboard");

        // Yönetici bütün bayilerin olaylarını bayi adıyla görür; bayi kendi olaylarında bayi adı görmez.
        var events = await admin.GetAsync($"events?resellerId={a.Id}");
        Assert.True(N(events, "total") > 0);
        Assert.All(events["items"]!.AsArray(), x => Assert.Equal("Bayi Alfa", x!["resellerName"]!.GetValue<string>()));
        Assert.Null((await a.Client.GetAsync("events"))["items"]![0]!["resellerName"]);
        Assert.Equal(0, N(await b.Client.GetAsync($"events?resellerId={a.Id}"), "total"));
        Assert.Equal(0, N(await b.Client.GetAsync($"audit?resellerId={a.Id}"), "total"));

        var before = await admin.GetAsync("overview");
        Assert.True(N(before, "resellers") >= 2 && N(T(before), "buildings") >= 1 && N(T(before), "modems") >= 1);
        await b.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "overview");
        // Grafikler: bayi yalnız kendi binalarını, yönetici bayileri görür.
        await b.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "overview/charts");
        await admin.FailsAsync(HttpStatusCode.Forbidden, "GET", "dashboard/charts");
        var charts = await a.Client.GetAsync("dashboard/charts");
        Assert.All(charts["lowest"]!.AsArray(), x => Assert.Equal(building, x!["id"]!.GetValue<Guid>()));
        Assert.DoesNotContain(building.ToString(), (await b.Client.GetAsync("dashboard/charts")).ToJsonString());
        Assert.DoesNotContain(building.ToString(), (await admin.GetAsync("overview/charts")).ToJsonString());
        var item = (await admin.GetAsync("resellers?search=alfa"))["items"]!.AsArray().Single()!;
        Assert.Equal((1, 1, 1), (N(item, "buildings"), N(item, "flats"), N(item, "modems")));

        // Yönetici modemi siler ama bayinin hesabına geçmeden ekleyemez, taşıyamaz.
        var modem = (await admin.GetAsync("modems?search=gizli"))["items"]!.AsArray().Single()!;
        var body = new { imei = modem["imei"]!.GetValue<string>(), buildingId = building };
        await admin.FailsAsync(HttpStatusCode.UnprocessableEntity, "PUT", $"modems/{modem["id"]}", body);
        await admin.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "modems", body);
        var summary = await admin.GetAsync("modems/summary");
        Assert.Equal(N(summary, "total"), N(summary, "online") + N(summary, "offline") + N(summary, "waiting"));
        await admin.DeleteAsync($"modems/{modem["id"]}");
        Assert.Equal(0, N(await a.Client.GetAsync("modems/summary"), "total"));
        Assert.Contains("modem.delete", (await a.Client.GetAsync("audit")).ToJsonString());

        var u = (await a.Client.UserAsync(await a.Client.RoleAsync("Bina", "buildings.view"))).Client;
        await u.GetAsync("dashboard");
        foreach (var path in new[] { "events", "audit", "reports/buildings", "reports/buildings/excel" }) await u.FailsAsync(HttpStatusCode.Forbidden, "GET", path);
    }
}
