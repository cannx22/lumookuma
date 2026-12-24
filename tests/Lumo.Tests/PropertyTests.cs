using System.Net;
using System.Text.Json.Nodes;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Tests;

public static class PropertyBodies
{
    public static JsonObject Building(string name, Guid? siteId = null, int? floors = null, int? perFloor = null) => new()
    {
        ["siteId"] = siteId, ["name"] = name, ["cityId"] = 34, ["lowerCalorificValue"] = 8250, ["waterTemperature"] = 50, ["gasUnitPrice"] = 10, ["waterUnitPrice"] = 20,
        ["serviceFee"] = 30, ["manipulationRate"] = 40, ["sharedRate"] = 30, ["invoiceDay"] = 1, ["resetViaNetworkLayer"] = false, ["floors"] = floors, ["flatsPerFloor"] = perFloor, ["flatArea"] = floors is null ? null : 100
    };
    public static JsonObject Flat(string number, float area = 100) => new() { ["number"] = number, ["type"] = "flat", ["floorArea"] = area, ["isIncludedInShared"] = true };
    public static JsonObject Meter(string number, string type = "calorimeter", double? first = null, double? last = null) => new() { ["number"] = number, ["type"] = type, ["method"] = "modem", ["firstIndex"] = first, ["lastIndex"] = last };

    public static async Task<Guid> IdAsync(this Client c, string path, JsonObject body) => (await c.PostAsync(path, body))["id"]!.GetValue<Guid>();
    public static async Task<JsonNode> MeterAsync(this Client c, Guid building, Guid meter) =>
        (await c.GetAsync($"buildings/{building}/flats")).AsArray().SelectMany(f => f!["meters"]!.AsArray()).Single(m => m!["id"]!.GetValue<Guid>() == meter)!;
}

public class PropertyTests(Rig rig) : IClassFixture<Rig>
{
    [Fact]
    public async Task Site_ve_tek_bina_ayni_listede_gorunur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var site = await c.IdAsync("sites", new() { ["name"] = "Işık Sitesi", ["cityId"] = 34 });
        await c.IdAsync("buildings", PropertyBodies.Building("B Blok", site, 2, 3));
        await c.IdAsync("buildings", PropertyBodies.Building("A Blok", site));
        var single = await c.IdAsync("buildings", PropertyBodies.Building("Çınar Apartmanı", null, 1, 1));
        var flat = (await c.GetAsync($"buildings/{single}/flats"))[0]!["id"];
        await c.IdAsync($"flats/{flat}/meters", PropertyBodies.Meter("1", "hotWater", 5));
        await c.IdAsync($"flats/{flat}/meters", PropertyBodies.Meter("2"));
        var info = (await c.GetAsync("properties?search=cinar"))["items"]![0]!["building"]!;
        Assert.Equal((34, 2, 1, 1), (info["cityId"]!.GetValue<int>(), info["meterCount"]!.GetValue<int>(), info["readCount"]!.GetValue<int>(), info["invoiceDay"]!.GetValue<int>()));

        var list = await c.GetAsync("properties");
        Assert.Equal(2, list["total"]!.GetValue<int>());
        Assert.Equal(["Çınar Apartmanı", "Işık Sitesi"], list["items"]!.AsArray().Select(x => x!["name"]!.GetValue<string>()));
        var s = list["items"]![1]!;
        Assert.Equal((true, 6), (s["isSite"]!.GetValue<bool>(), s["flatCount"]!.GetValue<int>()));
        Assert.Equal(["A Blok", "B Blok"], s["blocks"]!.AsArray().Select(x => x!["name"]!.GetValue<string>()));
        Assert.Equal(1, (await c.GetAsync("properties?search=b%20blok"))["total"]!.GetValue<int>());
        Assert.Equal(1, (await c.GetAsync("properties?search=cinar"))["total"]!.GetValue<int>());
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "buildings", PropertyBodies.Building("A Blok", site));
    }

    [Fact]
    public async Task Daireler_numara_sirasina_gore_gelir_ve_tekildir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("Bina", null, 4, 3));
        var flats = (await c.GetAsync($"buildings/{b}/flats")).AsArray();
        Assert.Equal(Enumerable.Range(1, 12).Select(x => x.ToString()), flats.Select(f => f!["number"]!.GetValue<string>()));
        Assert.Equal(2, flats[3]!["floor"]!.GetValue<int>());
        Assert.Equal(12, flats.Select(f => f!["subscriberNo"]!.GetValue<int>()).Distinct().Count());
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", $"buildings/{b}/flats", PropertyBodies.Flat("007"));
        await c.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("A2"));
        await c.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("A10"));
        Assert.Equal(["A2", "A10"], (await c.GetAsync($"buildings/{b}/flats")).AsArray().TakeLast(2).Select(f => f!["number"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Sayac_numarasi_duzeltme_ve_sayac_degisimi()
    {
        var c = (await rig.ResellerAsync()).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("Bina"));
        var f = await c.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("1"));
        var m = await c.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("00 123-456", first: 100, last: 150));
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", $"flats/{f}/meters", PropertyBodies.Meter("123456"));
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", $"flats/{f}/meters", PropertyBodies.Meter("123456789"));

        // Numara düzeltme: aynı kayıt, endeks korunur; gönderilen endeks alanı dikkate alınmaz.
        await c.PutAsync($"meters/{m}", PropertyBodies.Meter("99", first: 1, last: 2));
        var x = await c.MeterAsync(b, m);
        Assert.Equal(("99", 100d, 150d), (x["number"]!.GetValue<string>(), x["firstIndex"]!.GetValue<double>(), x["lastIndex"]!.GetValue<double>()));

        // Sayaç değişimi: eskinin 80 birimi + yeninin 25 birimi
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", $"meters/{m}/replace", new { newNumber = "777", oldLastIndex = 99, newFirstIndex = 5 });
        await c.PostAsync($"meters/{m}/replace", new { newNumber = "777", oldLastIndex = 180, newFirstIndex = 5 });
        await c.PutAsync($"meters/{m}/index", new { index = 30 });
        x = await c.MeterAsync(b, m);
        Assert.Equal(("777", 105d), (x["number"]!.GetValue<string>(), x["usage"]!.GetValue<double>()));
        Assert.Equal(["777", "777", "99", "00123456"], (await c.GetAsync($"meters/{m}/readings")).AsArray().Select(r => r!["meterNumber"]!.GetValue<string>()));
        await c.FailsAsync(HttpStatusCode.BadRequest, "PUT", $"meters/{m}/index", new { index = 4 });
    }

    [Fact]
    public async Task Paylasim_tipi_yalniz_kalorimetrede()
    {
        var c = (await rig.ResellerAsync()).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("Bina"));
        var f = await c.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("1"));
        var heat = await c.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("1"));
        var water = await c.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("2", "hotWater"));
        var sharing = new { sharing = "buildingAverage", manipulationRate = 40, isPersistent = true };
        await c.PutAsync($"meters/{heat}/sharing", sharing);
        await c.FailsAsync(HttpStatusCode.BadRequest, "PUT", $"meters/{water}/sharing", sharing);
    }

    [Fact]
    public async Task Silinen_bina_kaybolur_gecmis_kalir_ve_yer_acilir()
    {
        var r = await rig.ResellerAsync();
        var b = await r.Client.IdAsync("buildings", PropertyBodies.Building("Bina"));
        var f = await r.Client.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("1"));
        var m = await r.Client.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("1", last: 10));
        await (await rig.AdminAsync()).FailsAsync(HttpStatusCode.Conflict, "DELETE", $"resellers/{r.Id}");
        await r.Client.DeleteAsync($"buildings/{b}");
        await r.Client.FailsAsync(HttpStatusCode.NotFound, "GET", $"buildings/{b}");
        await r.Client.FailsAsync(HttpStatusCode.NotFound, "PUT", $"meters/{m}/index", new { index = 20 });
        Assert.Equal(0, await rig.DbAsync(s => s.UseAll(), db => db.Meters.CountAsync(x => x.BuildingId == b)));
        Assert.Equal(1, await rig.DbAsync(s => s.UseAll(), db => db.Readings.CountAsync(x => x.MeterId == m)));
        await r.Client.IdAsync("buildings", PropertyBodies.Building("Bina"));
    }

    [Fact]
    public async Task Baska_bayinin_binasina_hicbir_uctan_erisilemez()
    {
        var a = (await rig.ResellerAsync()).Client;
        var x = (await rig.ResellerAsync()).Client;
        var site = await a.IdAsync("sites", new() { ["name"] = "Site", ["cityId"] = 34 });
        var b = await a.IdAsync("buildings", PropertyBodies.Building("Bina", site));
        var f = await a.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("1"));
        var m = await a.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("1", last: 10));
        Assert.Equal(0, (await x.GetAsync("properties"))["total"]!.GetValue<int>());
        (string, string, object?)[] calls =
        [
            ("GET", $"sites/{site}", null), ("PUT", $"sites/{site}", new { name = "x", cityId = 34 }), ("DELETE", $"sites/{site}", null),
            ("GET", $"buildings/{b}", null), ("PUT", $"buildings/{b}", PropertyBodies.Building("x")), ("DELETE", $"buildings/{b}", null), ("POST", "buildings", PropertyBodies.Building("x", site)),
            ("GET", $"buildings/{b}/flats", null), ("POST", $"buildings/{b}/flats", PropertyBodies.Flat("2")), ("PUT", $"flats/{f}", PropertyBodies.Flat("2")), ("DELETE", $"flats/{f}", null),
            ("POST", $"flats/{f}/meters", PropertyBodies.Meter("2")), ("PUT", $"meters/{m}", PropertyBodies.Meter("2")), ("DELETE", $"meters/{m}", null), ("GET", $"meters/{m}/readings", null),
            ("POST", $"meters/{m}/replace", new { newNumber = "2", oldLastIndex = 20, newFirstIndex = 0 }), ("PUT", $"meters/{m}/index", new { index = 20 }), ("PUT", $"meters/{m}/sharing", new { sharing = "none" }),
        ];
        foreach (var (method, path, body) in calls) await x.FailsAsync(HttpStatusCode.NotFound, method, path, body);
        Assert.Equal(1, (await a.GetAsync("properties"))["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Yetkisi_olmayan_kullanici_yalniz_gorur()
    {
        var a = (await rig.ResellerAsync()).Client;
        var b = await a.IdAsync("buildings", PropertyBodies.Building("Bina"));
        var u = (await a.UserAsync(await a.RoleAsync("Okuyucu", "buildings.view"))).Client;
        await u.GetAsync($"buildings/{b}/flats");
        await u.FailsAsync(HttpStatusCode.Forbidden, "POST", "buildings", PropertyBodies.Building("Yeni"));
        await u.FailsAsync(HttpStatusCode.Forbidden, "DELETE", $"buildings/{b}");
        await u.FailsAsync(HttpStatusCode.Forbidden, "POST", $"buildings/{b}/flats", PropertyBodies.Flat("1"));
        await (await rig.AdminAsync()).FailsAsync(HttpStatusCode.Forbidden, "GET", "properties");
    }

    [Fact]
    public async Task Paket_sinirlari_sunucuda_ve_es_zamanli_isteklerde_korunur()
    {
        var r = await rig.ResellerAsync();
        var admin = await rig.AdminAsync();
        await admin.PutAsync($"resellers/{r.Id}/package", new { buildingLimit = 3, meterLimit = 2 });
        await r.Client.FailsAsync(HttpStatusCode.Forbidden, "PUT", $"resellers/{r.Id}/package", new { buildingLimit = 99 });
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => r.Client.SendAsync("POST", "buildings", PropertyBodies.Building($"Bina {i}"))));
        Assert.Equal(3, results.Count(x => x.IsSuccessStatusCode));
        Assert.Equal(5, results.Count(x => x.StatusCode == HttpStatusCode.UnprocessableEntity));

        var b = (await r.Client.GetAsync("properties"))["items"]![0]!["id"]!.GetValue<Guid>();
        var f = await r.Client.IdAsync($"buildings/{b}/flats", PropertyBodies.Flat("1"));
        var meters = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => r.Client.SendAsync("POST", $"flats/{f}/meters", PropertyBodies.Meter($"{i}"))));
        Assert.Equal(2, meters.Count(x => x.IsSuccessStatusCode));
        var usage = await r.Client.GetAsync("package");
        Assert.Equal((3, 3, 2, 2), (usage["buildings"]!.GetValue<int>(), usage["buildingLimit"]!.GetValue<int>(), usage["meters"]!.GetValue<int>(), usage["meterLimit"]!.GetValue<int>()));
        // Silinen kayıt sınırdan düşer.
        await r.Client.DeleteAsync($"buildings/{b}");
        await r.Client.IdAsync("buildings", PropertyBodies.Building("Yeni"));
    }

    [Fact]
    public async Task Abonelik_bitince_ek_sure_sonra_salt_okunur()
    {
        var r = await rig.ResellerAsync();
        var admin = await rig.AdminAsync();
        var today = Subscription.Today(rig.Clock);
        async Task<string> EndsAsync(int days)
        {
            await admin.PutAsync($"resellers/{r.Id}/package", new { startsOn = today.AddDays(-400), endsOn = today.AddDays(days) });
            return (await r.Client.GetAsync("package"))["state"]!.GetValue<string>();
        }
        Assert.Equal("active", await EndsAsync(31));
        Assert.Equal("endingSoon", await EndsAsync(30));
        Assert.Equal("endingSoon", await EndsAsync(0));
        Assert.Equal("grace", await EndsAsync(-7));
        var b = await r.Client.IdAsync("buildings", PropertyBodies.Building("Bina"));
        Assert.Equal("expired", await EndsAsync(-8));
        await r.Client.GetAsync($"buildings/{b}");
        Assert.Equal("subscription_expired", (await r.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", "buildings", PropertyBodies.Building("Yeni")))["code"]!.GetValue<string>());
        await r.Client.FailsAsync(HttpStatusCode.Forbidden, "DELETE", $"buildings/{b}");
        await r.Client.FailsAsync(HttpStatusCode.Forbidden, "PUT", "profile", new { });
        await r.Client.PostAsync("auth/logout");
        Assert.Equal(5, await rig.DbAsync(s => s.UseAll(), db => db.Set<PackageChange>().CountAsync(x => x.ResellerId == r.Id)));
    }
}
