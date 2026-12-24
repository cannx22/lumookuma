using System.Net;
using System.Text.Json.Nodes;
using Lumo.Billing;
using Lumo.Core.Terms;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Tests;

public static class TermBodies
{
    public static JsonObject Create(string name, params (Guid Building, decimal Gas)[] buildings) => new()
    {
        ["buildings"] = new JsonArray([.. buildings.Select(x => (JsonNode)new JsonObject { ["buildingId"] = x.Building, ["gasInvoiceAmount"] = x.Gas })]), ["name"] = name, ["type"] = "winter", ["gasPriceType"] = "invoiced",
        ["billDate"] = "2026-12-01", ["dueDate"] = "2026-12-15", ["gasUnitPrice"] = 12.5, ["waterUnitPrice"] = 45, ["serviceFee"] = 35, ["manipulationRate"] = 40, ["sharedRate"] = 30, ["waterTemperature"] = 55, ["lowerCalorificValue"] = 8250
    };

    /// <summary>Kalorimetresi ve sıcak su sayacı olan iki daireli bina.</summary>
    public static async Task<(Guid Building, Guid[] Flats, Guid[] Heat, Guid[] Water)> SetupAsync(Client c, string name = "Bina", Guid? site = null)
    {
        var b = await c.IdAsync("buildings", PropertyBodies.Building(name, site));
        var (flats, heat, water) = (new List<Guid>(), new List<Guid>(), new List<Guid>());
        for (var i = 1; i <= 2; i++)
        {
            var body = PropertyBodies.Flat(i.ToString(), 70 + i * 20);
            body["occupantName"] = $"Şükrü Çağlayan {i}";
            flats.Add(await c.IdAsync($"buildings/{b}/flats", body));
            heat.Add(await c.IdAsync($"flats/{flats[^1]}/meters", PropertyBodies.Meter($"100{i}", first: 100, last: 100 + i * 400)));
            water.Add(await c.IdAsync($"flats/{flats[^1]}/meters", PropertyBodies.Meter($"200{i}", "hotWater", 10, 10 + i * 3)));
        }
        return (b, [.. flats], [.. heat], [.. water]);
    }

    public static async Task<Guid> TermAsync(this Client c, JsonObject body) => (await c.PostAsync("terms", body))["ids"]!.AsArray().Single()!.GetValue<Guid>();
    public static object Ids(params Guid[] ids) => new { ids };
    public static double? Number(this JsonNode n, string field) => n[field]?.GetValue<double>();
}

public class TermTests(Rig rig) : IClassFixture<Rig>
{
    private static string Text(JsonNode n, string f) => n[f]!.GetValue<string>();

    [Fact]
    public async Task Donem_olusur_kalemler_toplami_tutar_ve_hesap_motoruyla_aynidir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Asansör bakımı", amount = 1000, sharing = "floorArea", isRecurring = true, isEnabled = true });
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Kapalı gider", amount = 5000, sharing = "equal", isRecurring = false, isEnabled = false });
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Tek daire", amount = 77.5, sharing = "direct", isRecurring = false, isEnabled = true, flatIds = new[] { s.Flats[1] } });
        var draft = (await c.GetAsync($"terms/draft?buildingId={s.Building}&type=winter"))[0]!;
        Assert.Null(draft["blocked"]);
        Assert.Equal((4, 0), (draft["meterCount"]!.GetValue<int>(), draft["missing"]!.AsArray().Count));

        var t = await c.GetAsync($"terms/{await c.TermAsync(TermBodies.Create("Aralık 2026", (s.Building, 9000)))}");
        var invoices = t["invoices"]!.AsArray();
        Assert.Equal(2, invoices.Count);
        foreach (var i in invoices) Assert.Equal(i!.Number("total")!.Value, i!["lines"]!.AsArray().Sum(l => l!.Number("amount")!.Value), 2);
        Assert.Contains("Tek daire", invoices[1]!["lines"]!.ToJsonString().Replace("\\u0131", "ı"));
        Assert.DoesNotContain("Tek daire", invoices[0]!["lines"]!.ToJsonString());

        var flats = Enumerable.Range(1, 2).Select(i => new FlatInput
        {
            Id = s.Flats[i - 1], FloorArea = 70 + i * 20, IsIncludedInShared = true,
            Meters =
            [
                new() { Id = s.Heat[i - 1], Type = MeterType.Calorimeter, FirstIndex = 100, LastIndex = 100 + i * 400, FirstReadingAt = DateTime.UtcNow, LastReadingAt = DateTime.UtcNow, Sharing = SharingType.None },
                new() { Id = s.Water[i - 1], Type = MeterType.HotWater, FirstIndex = 10, LastIndex = 10 + i * 3, FirstReadingAt = DateTime.UtcNow, LastReadingAt = DateTime.UtcNow, Sharing = SharingType.None }
            ]
        }).ToList();
        var expected = BillingEngine.Calculate(new BillingInput
        {
            Term = TermType.Winter, GasPriceType = GasPriceType.Invoiced, NowUtc = DateTime.UtcNow, Flats = flats,
            Parameters = new() { LowerCalorificValue = 8250, WaterTemperature = 55, GasUnitPrice = 12.5m, GasInvoiceAmount = 9000, WaterUnitPrice = 45, ServiceFee = 35, ManipulationRate = 40, SharedRate = 30 },
            ExtraCosts = [new() { Id = Guid.NewGuid(), Amount = 1000, Sharing = ExtraCostSharing.FloorArea, FlatIds = s.Flats }, new() { Id = Guid.NewGuid(), Amount = 77.5m, Sharing = ExtraCostSharing.Direct, FlatIds = [s.Flats[1]] }]
        });
        Assert.Equal(expected.Invoices.Select(x => x.Total), invoices.Select(i => i!["total"]!.GetValue<decimal>()));

        // Kullanılan fiyatlar sonraki dönemin önerisi olur; bekleyen dönem varken ikincisi açılamaz.
        Assert.Equal(45, (await c.GetAsync($"buildings/{s.Building}")).Number("waterUnitPrice"));
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms", TermBodies.Create("İkinci", (s.Building, 100)));
        Assert.NotNull((await c.GetAsync($"terms/draft?buildingId={s.Building}&type=winter"))[0]!["blocked"]);
    }

    [Fact]
    public async Task Onay_endeksi_devreder_geri_alma_eski_haline_dondurur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Bir kerelik", amount = 100, sharing = "equal", isRecurring = false, isEnabled = true });
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Aylık", amount = 50, sharing = "equal", isRecurring = true, isEnabled = true });
        await c.PutAsync($"meters/{s.Heat[0]}/sharing", new { sharing = "buildingAverage", manipulationRate = 40, isPersistent = false });
        await c.PutAsync($"meters/{s.Heat[1]}/sharing", new { sharing = "buildingAverage", manipulationRate = 30, isPersistent = true });
        var before = (await c.GetAsync($"buildings/{s.Building}/flats")).ToJsonString();
        var id = await c.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        await c.PostAsync("terms/approve", TermBodies.Ids(id));
        var (m, k) = (await c.MeterAsync(s.Building, s.Heat[0]), await c.MeterAsync(s.Building, s.Heat[1]));
        Assert.Equal((500, 500, "none"), (m.Number("firstIndex"), m.Number("lastIndex"), Text(m, "sharing")));
        Assert.Null(m["termLastReadingAt"]);
        Assert.Equal((900, "buildingAverage"), (k.Number("firstIndex"), Text(k, "sharing")));
        var costs = (await c.GetAsync($"buildings/{s.Building}/costs")).AsArray();
        Assert.Equal(["Aylık"], costs.Where(x => x!["isEnabled"]!.GetValue<bool>()).Select(x => Text(x!, "description")));
        await c.FailsAsync(HttpStatusCode.Conflict, "POST", "terms/approve", TermBodies.Ids(id));
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms/delete", TermBodies.Ids(id));

        await c.PostAsync("terms/revert", TermBodies.Ids(id));
        Assert.Equal(before, (await c.GetAsync($"buildings/{s.Building}/flats")).ToJsonString());
        Assert.Equal(2, (await c.GetAsync($"buildings/{s.Building}/costs")).AsArray().Count(x => x!["isEnabled"]!.GetValue<bool>()));
        await c.PostAsync("terms/delete", TermBodies.Ids(id));
        await c.FailsAsync(HttpStatusCode.NotFound, "GET", $"terms/{id}");

        // Yalnızca son dönem geri alınabilir.
        id = await c.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        await c.PostAsync("terms/approve", TermBodies.Ids(id));
        foreach (var x in s.Heat) await c.PutAsync($"meters/{x}/index", new { index = 2000 });
        foreach (var x in s.Water) await c.PutAsync($"meters/{x}/index", new { index = 30 });
        var second = await c.TermAsync(TermBodies.Create("2", (s.Building, 9000)));
        var t2 = await c.GetAsync($"terms/{second}");
        Assert.Equal(Text(await c.GetAsync($"terms/{id}"), "endsAt"), Text(t2, "startsAt"));
        Assert.Equal(1500, t2["invoices"]![0]!["meters"]![0]!.Number("usage"));
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms/revert", TermBodies.Ids(id));
    }

    [Fact]
    public async Task Donem_acikken_gelen_okuma_ve_sayac_degisimi_kaybolmaz()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        // Dönemden önce değişen sayaç: eskinin 50 + yeninin 20 birimi.
        await c.PostAsync($"meters/{s.Water[0]}/replace", new { newNumber = "3001", oldLastIndex = 60, newFirstIndex = 5 });
        await c.PutAsync($"meters/{s.Water[0]}/index", new { index = 25 });
        var id = await c.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        var used = (await c.GetAsync($"terms/{id}"))["invoices"]![0]!["meters"]!.AsArray().Single(x => Text(x!, "type") == "hotWater")!;
        Assert.Equal(70, used.Number("usage"));

        rig.Clock.Advance(TimeSpan.FromMinutes(5));
        await c.PutAsync($"meters/{s.Heat[0]}/index", new { index = 650 });
        await c.PostAsync($"meters/{s.Heat[1]}/replace", new { newNumber = "3002", oldLastIndex = 950, newFirstIndex = 7 });
        await c.PostAsync("terms/approve", TermBodies.Ids(id));
        var a = await c.MeterAsync(s.Building, s.Heat[0]);
        Assert.Equal((500, 650, 150), (a.Number("firstIndex"), a.Number("lastIndex"), a.Number("usage")));
        Assert.NotNull(a["termLastReadingAt"]);
        var b = await c.MeterAsync(s.Building, s.Heat[1]);
        // 100→950 tüketimin 800'ü faturalandı, kalan 50 yeni döneme.
        Assert.Equal((7, 7, 50, 50), (b.Number("firstIndex"), b.Number("lastIndex"), b.Number("carriedUsage"), b.Number("usage")));
        await c.PostAsync("terms/revert", TermBodies.Ids(id));
        Assert.Equal(850, (await c.MeterAsync(s.Building, s.Heat[1])).Number("usage"));
        Assert.Equal(550, (await c.MeterAsync(s.Building, s.Heat[0])).Number("usage"));
        var w = await c.MeterAsync(s.Building, s.Water[0]);
        Assert.Equal((5, 50, 70), (w.Number("firstIndex"), w.Number("carriedUsage"), w.Number("usage")));
    }

    [Fact]
    public async Task Sitede_tum_bloklar_birlikte_ya_hepsi_ya_hicbiri()
    {
        var c = (await rig.ResellerAsync()).Client;
        var site = await c.IdAsync("sites", new() { ["name"] = "Site", ["cityId"] = 34 });
        var a = await TermBodies.SetupAsync(c, "A Blok", site);
        var b = await TermBodies.SetupAsync(c, "B Blok", site);
        var single = await TermBodies.SetupAsync(c, "Tek");
        await c.PutAsync($"meters/{b.Heat[0]}/sharing", new { sharing = "none" });
        var extra = await c.IdAsync($"flats/{b.Flats[0]}/meters", PropertyBodies.Meter("5555"));
        var draft = (await c.GetAsync($"terms/draft?siteId={site}&type=winter")).AsArray();
        Assert.Equal([0, 1], draft.Select(x => x!["missing"]!.AsArray().Count));
        var fail = await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms", TermBodies.Create("Site", (a.Building, 9000), (b.Building, 8000)));
        Assert.Contains("5555", fail["fields"]![b.Building.ToString()]!.ToJsonString());
        Assert.Equal(0, (await c.GetAsync($"terms?siteId={site}"))["total"]!.GetValue<int>());
        var bad = await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "terms", TermBodies.Create("Site", (a.Building, 9000), (b.Building, 0)));
        Assert.NotNull(bad["fields"]![$"gas:{b.Building}"]);
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms", TermBodies.Create("Site", (a.Building, 9000), (single.Building, 9000)));

        await c.DeleteAsync($"meters/{extra}");
        var ids = (await c.PostAsync("terms", TermBodies.Create("Site", (a.Building, 9000), (b.Building, 8000))))["ids"]!.AsArray().Select(x => x!.GetValue<Guid>()).ToArray();
        Assert.Equal(2, ids.Length);
        await c.PostAsync("terms/approve", TermBodies.Ids(ids));
        Assert.Equal(2, (await c.GetAsync($"terms?siteId={site}&approved=true"))["total"]!.GetValue<int>());
        Assert.Equal(1, await rig.DbAsync(x => x.UseAll(), db => db.Terms.Where(x => x.SiteId == site).Select(x => x.GroupId).Distinct().CountAsync()));
    }

    [Fact]
    public async Task Okunamayan_sayaclar_listelenir_secim_veya_endeksle_cozulur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        // Hiç okunmamış iki kalorimetre ve bir su sayacı: 7 sayaçta 3 eksik, %30 sınırının üstünde.
        var a = await c.IdAsync($"flats/{s.Flats[0]}/meters", PropertyBodies.Meter("7001"));
        var b = await c.IdAsync($"flats/{s.Flats[1]}/meters", PropertyBodies.Meter("7002"));
        var w = await c.IdAsync($"flats/{s.Flats[1]}/meters", PropertyBodies.Meter("7003", "hotWater"));
        async Task<List<JsonNode>> MissingAsync(string type = "winter") => (await c.GetAsync($"terms/draft?buildingId={s.Building}&type={type}"))[0]!["missing"]!.AsArray().Select(x => x!).ToList();
        JsonNode One(List<JsonNode> all, Guid id) => all.Single(x => x["id"]!.GetValue<Guid>() == id);

        var m = await MissingAsync();
        Assert.Equal(3, m.Count);
        Assert.All(m, x => Assert.False(x["isResolved"]!.GetValue<bool>()));
        Assert.Equal((true, true, false), (One(m, a)["needsSharing"]!.GetValue<bool>(), One(m, b)["needsSharing"]!.GetValue<bool>(), One(m, w)["needsSharing"]!.GetValue<bool>()));
        Assert.Equal(("1", "Şükrü Çağlayan 1"), (Text(One(m, a), "flat"), Text(One(m, a), "occupantName")));
        Assert.Equal([w], (await MissingAsync("summer")).Select(x => x["id"]!.GetValue<Guid>()));
        var fail = await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "terms", TermBodies.Create("1", (s.Building, 9000)));
        Assert.Contains("7001", fail.ToJsonString());

        // Seçim yapılan sayaç listede kalır (değiştirilebilsin diye), endeksi girilen çıkar.
        await c.PutAsync($"meters/{a}/sharing", new { sharing = "buildingAverage", manipulationRate = (int?)null, isPersistent = false });
        await c.PutAsync($"meters/{b}/sharing", new { sharing = "buildingLowest", manipulationRate = 60, isPersistent = false });
        m = await MissingAsync();
        Assert.Equal((true, false, "buildingAverage"), (One(m, a)["isResolved"]!.GetValue<bool>(), One(m, a)["needsSharing"]!.GetValue<bool>(), Text(One(m, a), "sharing")));
        Assert.Equal(60, One(m, b).Number("manipulationRate"));
        await c.PutAsync($"meters/{w}/index", new { index = 4 });
        Assert.Equal(2, (await MissingAsync()).Count);

        // Su faturası yalnızca saklanır, tutarları değiştirmez. Son ödeme fatura tarihinden sonra olmalıdır.
        var body = TermBodies.Create("1", (s.Building, 9000));
        body["dueDate"] = body["billDate"]!.GetValue<string>();
        Assert.NotNull((await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "terms", body))["fields"]!["dueDate"]);
        var plain = await c.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        var before = await c.GetAsync($"terms/{plain}");
        await c.PostAsync("terms/delete", TermBodies.Ids(plain));
        body = TermBodies.Create("1", (s.Building, 9000));
        body["buildings"]![0]!["waterInvoiceAmount"] = -1;
        Assert.NotNull((await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "terms", body))["fields"]![$"water:{s.Building}"]);
        body["buildings"]![0]!["waterInvoiceAmount"] = 4321.5;
        var id = await c.TermAsync(body);
        var after = await c.GetAsync($"terms/{id}");
        Assert.Equal(4321.5, after.Number("waterInvoiceAmount"));
        Assert.Equal(before.Number("invoiceTotal"), after.Number("invoiceTotal"));

        // Onaydan sonra seçimler kalkar; sayaç yeni dönemde yeniden sorulur.
        await c.PostAsync("terms/approve", TermBodies.Ids(id));
        Assert.Equal("none", Text(await c.MeterAsync(s.Building, a), "sharing"));
        Assert.Null((await c.MeterAsync(s.Building, b))["manipulationRate"]);
    }

    [Fact]
    public async Task Devir_donemi_fatura_cikarmadan_endeksi_tasir_ve_silinen_bina_faturasi_kalir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        var reset = (await c.PostAsync("terms/reset", new { buildingIds = new[] { s.Building }, name = "Devir" }))["ids"]![0]!.GetValue<Guid>();
        var t = await c.GetAsync($"terms/{reset}");
        Assert.Equal((0, "reset"), (t.Number("invoiceTotal"), Text(t, "type")));
        await c.PostAsync("terms/approve", TermBodies.Ids(reset));
        Assert.Equal(500, (await c.MeterAsync(s.Building, s.Heat[0])).Number("firstIndex"));
        Assert.Contains("Bu dönemde okunmadı", (await c.GetAsync($"terms/draft?buildingId={s.Building}&type=winter"))[0]!["missing"]!.AsArray().Select(x => Text(x!, "reason")));
        await c.PostAsync($"terms/approve", TermBodies.Ids()).ContinueWith(x => Assert.True(x.IsFaulted));
        await c.DeleteAsync($"buildings/{s.Building}");
        Assert.Equal("Bina", Text(await c.GetAsync($"terms/{reset}"), "buildingName"));
    }

    [Fact]
    public async Task Ayni_anda_iki_donem_acilamaz()
    {
        var c = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(c);
        var r = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => c.SendAsync("POST", "terms", TermBodies.Create($"D{i}", (s.Building, 9000)))));
        Assert.Equal(1, r.Count(x => x.IsSuccessStatusCode));
        Assert.All(r.Where(x => !x.IsSuccessStatusCode), x => Assert.Equal(HttpStatusCode.UnprocessableEntity, x.StatusCode));
    }

    [Fact]
    public async Task Baska_bayi_ve_yetkisiz_kullanici_erisemez()
    {
        var a = (await rig.ResellerAsync()).Client;
        var s = await TermBodies.SetupAsync(a);
        var cost = await a.IdAsync($"buildings/{s.Building}/costs", new() { ["description"] = "G", ["amount"] = 1, ["sharing"] = "equal", ["isEnabled"] = true });
        var id = await a.TermAsync(TermBodies.Create("1", (s.Building, 9000)));
        var other = (await rig.ResellerAsync()).Client;
        var gider = new { description = "x", amount = 1, sharing = "equal" };
        (string, string, object?)[] calls =
        [
            ("GET", $"terms/{id}", null), ("GET", $"terms/draft?buildingId={s.Building}", null), ("POST", "terms", TermBodies.Create("x", (s.Building, 1))), ("POST", "terms/reset", new { buildingIds = new[] { s.Building }, name = "x" }),
            ("POST", "terms/approve", TermBodies.Ids(id)), ("POST", "terms/revert", TermBodies.Ids(id)), ("POST", "terms/delete", TermBodies.Ids(id)), ("GET", $"terms/file?ids={id}&kind=a5", null), ("GET", $"terms/file?ids={id}&kind=excel", null),
            ("GET", $"buildings/{s.Building}/costs", null), ("POST", $"buildings/{s.Building}/costs", gider), ("PUT", $"costs/{cost}", gider), ("DELETE", $"costs/{cost}", null),
            ("GET", $"buildings/{s.Building}/meters/excel", null), ("POST", $"buildings/{s.Building}/meters/template", new { floors = 1, flatsPerFloor = 1 })
        ];
        foreach (var (method, path, body) in calls) await other.FailsAsync(HttpStatusCode.NotFound, method, path, body);
        Assert.Equal(0, (await other.GetAsync($"terms?buildingId={s.Building}"))["total"]!.GetValue<int>());
        // Kendi binasının giderine başka bayinin dairesi yazılamaz.
        var own = await TermBodies.SetupAsync(other);
        await other.FailsAsync(HttpStatusCode.BadRequest, "POST", $"buildings/{own.Building}/costs", new { description = "x", amount = 1, sharing = "equal", flatIds = new[] { s.Flats[0] } });

        var viewer = (await a.UserAsync(await a.RoleAsync("Gören", "buildings.view", "terms.view"))).Client;
        await viewer.GetAsync($"terms/{id}");
        foreach (var x in new[] { "terms/approve", "terms/revert", "terms/delete" }) await viewer.FailsAsync(HttpStatusCode.Forbidden, "POST", x, TermBodies.Ids(id));
        await viewer.FailsAsync(HttpStatusCode.Forbidden, "POST", "terms", TermBodies.Create("x", (s.Building, 1)));
        await viewer.FailsAsync(HttpStatusCode.Forbidden, "PUT", $"costs/{cost}", gider);
        await viewer.FailsAsync(HttpStatusCode.Forbidden, "POST", $"buildings/{s.Building}/meters/excel?apply=true", new { });
    }
}
