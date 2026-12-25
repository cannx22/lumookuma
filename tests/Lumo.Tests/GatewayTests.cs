using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Gateway;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModemSimulatoru;

namespace Lumo.Tests;

/// <summary>Gerçek TCP bağlantısı, gerçek veritabanı ve simüle modemle uçtan uca okuma.</summary>
public sealed class TestGateway : IAsyncDisposable
{
    private static readonly GatewayOptions Fast = new()
    {
        Port = 0, Listen = IPAddress.Loopback, HelloTimeout = TimeSpan.FromSeconds(5), SettleDelay = TimeSpan.FromMilliseconds(20), Poll = TimeSpan.FromMilliseconds(80),
        ResponseTimeout = TimeSpan.FromMilliseconds(400), RetryDelay = TimeSpan.FromMilliseconds(20), UnknownFor = TimeSpan.FromSeconds(20)
    };
    private readonly IHost _host;
    public int Port { get; private set; }
    public GatewayServer Server => _host.Services.GetRequiredService<GatewayServer>();

    private TestGateway(Rig rig)
    {
        var b = Host.CreateApplicationBuilder();
        b.Logging.ClearProviders();
        b.Services.AddDbContext<AppDb>(o => o.UseNpgsql(rig.ConnectionString).UseSnakeCaseNamingConvention());
        b.Services.AddSingleton(Fast);
        b.Services.AddGateway(new GatewayWorkOptions(TimeSpan.FromMinutes(2)));
        b.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(rig.Clock));
        b.Services.AddHostedService(p => p.GetRequiredService<GatewayServer>());
        _host = b.Build();
    }

    public static async Task<TestGateway> StartAsync(Rig rig)
    {
        var g = new TestGateway(rig);
        await g._host.StartAsync();
        g.Port = await g.Server.Listening.Task;
        return g;
    }

    public async Task<T> WorkAsync<T>(Func<GatewayWork, Task<T>> action)
    {
        await using var s = _host.Services.CreateAsyncScope();
        s.ServiceProvider.GetRequiredService<Lumo.Core.Common.AccessScope>().UseAll();
        return await action(s.ServiceProvider.GetRequiredService<GatewayWork>());
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }
}

public class GatewayTests(Rig rig) : IClassFixture<Rig>, IAsyncLifetime
{
    private static long _seed = Random.Shared.NextInt64(1_000_000_000);
    private TestGateway _gateway = null!;
    public async Task InitializeAsync() => _gateway = await TestGateway.StartAsync(rig);
    public async Task DisposeAsync() => await _gateway.DisposeAsync();

    private static string NewImei() => SimulatedModem.MakeImei(Interlocked.Increment(ref _seed));
    private static JsonObject ModemBody(string imei, Guid? building) => new() { ["imei"] = imei, ["buildingId"] = building };
    private static SimulatedMeter M(string number, double index, bool? fcb = null) => new() { Number = number, Index = index, NeedsFcb = fcb };

    private async Task<SimulatedModem> ConnectAsync(string imei, params SimulatedMeter[] meters)
    {
        var m = new SimulatedModem(imei).With(meters);
        await m.ConnectAsync("127.0.0.1", _gateway.Port);
        return m;
    }

    /// <summary>Tek binada istenen numaralarla sayaç açar.</summary>
    private static async Task<(Guid Building, Guid[] Meters)> BuildingAsync(Client c, string name, params string[] numbers)
    {
        var b = await c.IdAsync("buildings", PropertyBodies.Building(name, null, 1, Math.Max(numbers.Length, 1)));
        var flats = (await c.GetAsync($"buildings/{b}/flats")).AsArray();
        var ids = new List<Guid>();
        for (var i = 0; i < numbers.Length; i++) ids.Add(await c.IdAsync($"flats/{flats[i]!["id"]}/meters", PropertyBodies.Meter(numbers[i])));
        return (b, [.. ids]);
    }

    private static async Task UntilAsync(Func<Task<bool>> ok, string what, int seconds = 12)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!await ok())
        {
            Assert.True(DateTime.UtcNow < end, $"Olmadı: {what}");
            await Task.Delay(40);
        }
    }

    private static async Task<JsonNode> DoneAsync(Client c, Guid building)
    {
        JsonNode? p = null;
        await UntilAsync(async () => (p = await c.GetAsync($"buildings/{building}/reading"))["open"]!.GetValue<int>() == 0, "okuma bitmedi");
        return p!;
    }

    private static async Task<JsonNode> ModemAsync(Client c, string imei) => (await c.GetAsync($"modems?search={imei}"))["items"]!.AsArray().Single()!;
    private static double? Last(JsonNode meter) => meter["lastIndex"]?.GetValue<double>();
    private Task<T> Db<T>(Func<AppDb, Task<T>> f) => rig.DbAsync(s => s.UseAll(), f);

    [Fact]
    public async Task Imei_ile_aktiflesir_ve_sayaclari_okur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "10000001", "10000002", "10000003");
        var imei = NewImei();
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "modems", ModemBody("123456789012345", b));
        await c.PostAsync("modems", ModemBody($"{imei[..2]} {imei[2..8]} {imei[8..]}", b));
        Assert.Equal("waiting", (await ModemAsync(c, imei))["state"]!.GetValue<string>());

        // Üç sayaç tipi: ikisi farklı seçme komutu ister, üçüncüsü ilk seferde bozuk yanıt verir.
        var broken = 0;
        var third = M("10000003", 300);
        third.Distort = s => broken++ == 0 ? s[..^8] + "00;00;16" : s;
        await using var modem = await ConnectAsync(imei, M("10000001", 100.5, true), M("10000002", 200.25, false), third);
        var p = await DoneAsync(c, b);
        Assert.Equal((3, 3, 0), (p["total"]!.GetValue<int>(), p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        Assert.Equal([100.5, 200.25, 300], new[] { Last(await c.MeterAsync(b, ids[0])), Last(await c.MeterAsync(b, ids[1])), Last(await c.MeterAsync(b, ids[2])) });
        Assert.Equal(ids.Order(), p["recent"]!.AsArray().Select(x => x!["meterId"]!.GetValue<Guid>()).Order());
        Assert.All(p["recent"]!.AsArray(), x => Assert.True(x!["ok"]!.GetValue<bool>()));
        Assert.Null(p["currentMeterId"]);
        var charts = await c.GetAsync("dashboard/charts");
        Assert.Equal((14, 3, 0), (charts["days"]!.AsArray().Count, charts["days"]!.AsArray().Sum(x => x!["done"]!.GetValue<int>()), charts["days"]!.AsArray().Sum(x => x!["failed"]!.GetValue<int>())));
        Assert.Equal(3, charts["days"]!.AsArray().Last()!["done"]!.GetValue<int>());
        var info = await ModemAsync(c, imei);
        Assert.Equal(("online", "SIM-1.0"), (info["state"]!.GetValue<string>(), info["version"]!.GetValue<string>()));
        Assert.NotNull(info["lastDataAt"]);
        Assert.Equal([true, false], await Db(db => db.Meters.Where(x => x.Id == ids[0] || x.Id == ids[1]).OrderBy(x => x.Number).Select(x => x.UseFcb!.Value).ToListAsync()));

        // Öğrenilen komut ikinci okumada doğrudan kullanılır.
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(3, modem.Asked.Count);
        modem.Drop();
        await UntilAsync(async () => (await ModemAsync(c, imei))["state"]!.GetValue<string>() == "offline", "çevrimdışı görünmedi");
    }

    [Fact]
    public async Task Kayitsiz_imei_islenmez_ama_yoneticiye_gorunur_kaydedilince_aktif_olur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "11000001");
        var imei = NewImei();
        await using var modem = await ConnectAsync(imei, M("11000001", 55));
        var admin = await rig.AdminAsync();
        await UntilAsync(async () => (await admin.GetAsync("modems/unknown")).ToJsonString().Contains(imei), "kayıtsız IMEI görünmedi");
        await c.FailsAsync(HttpStatusCode.Forbidden, "GET", "modems/unknown");
        Assert.Equal(0, modem.KeepAlives);
        Assert.Empty(modem.Asked);

        await c.PostAsync("modems", ModemBody(imei, b));
        await DoneAsync(c, b);
        Assert.Equal(55, Last(await c.MeterAsync(b, ids[0])));
        Assert.DoesNotContain(imei, (await admin.GetAsync("modems/unknown")).ToJsonString());

        // Aynı IMEI ikinci kez, başka bayide bile kaydedilemez. Biçimsiz veri kayıt oluşturmaz.
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "modems", ModemBody(imei, null));
        await (await rig.ResellerAsync()).Client.FailsAsync(HttpStatusCode.Conflict, "POST", "modems", ModemBody(imei, null));
        await using var junk = new SimulatedModem(imei);
        var before = await Db(db => db.UnknownModems.CountAsync());
        await junk.ConnectAsync("127.0.0.1", _gateway.Port, "GET / HTTP/1.1\r\n899001;123456789012345;0;x\r\n\0\u0001;;;;");
        await Task.Delay(300);
        Assert.Equal(before, await Db(db => db.UnknownModems.CountAsync()));
    }

    [Fact]
    public async Task Modem_baska_binaya_dogrudan_gecemez_ayrilinca_eski_binayla_bagi_kalmaz()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (a, inA) = await BuildingAsync(c, "Eski", "12000001", "12000002");
        var (b, inB) = await BuildingAsync(c, "Yeni", "12000003");
        var imei = NewImei();
        var id = await c.IdAsync("modems", ModemBody(imei, a));
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var modem = await ConnectAsync(imei, M("12000001", 10), M("12000002", 20), M("12000003", 30));
        modem.BeforeRespond = n => n == "12000002" ? gate.Task : Task.FromResult(true);
        // 1. sayaç okundu, 2. sayacın okuması tam ortasındayken modem ayrılıp yeni binaya bağlanıyor.
        await UntilAsync(() => Task.FromResult(modem.Asked.Contains("12000002")), "ikinci sayaç istenmedi");
        Assert.Equal(0, (await c.GetAsync("modems?free=true"))["total"]!.GetValue<int>());
        Assert.Equal("modem_in_use", (await c.FailsAsync(HttpStatusCode.Conflict, "PUT", $"modems/{id}", ModemBody(imei, b)))["code"]!.GetValue<string>());
        // Reddedilen istek süren okumayı bozmaz.
        Assert.Equal(a, (await ModemAsync(c, imei))["buildingId"]!.GetValue<Guid>());
        Assert.True((await c.GetAsync($"buildings/{a}/reading"))["open"]!.GetValue<int>() > 0);
        Assert.Equal([a], (await c.GetAsync("buildings")).AsArray().Where(x => x!["hasModem"]!.GetValue<bool>()).Select(x => x!["id"]!.GetValue<Guid>()));
        await c.PutAsync($"modems/{id}", ModemBody(imei, null));
        Assert.Equal(1, (await c.GetAsync("modems?free=true"))["total"]!.GetValue<int>());
        await c.PutAsync($"modems/{id}", ModemBody(imei, b));
        gate.SetResult(true);
        var p = await DoneAsync(c, b);
        Assert.Equal(1, p["done"]!.GetValue<int>());
        Assert.Equal(30, Last(await c.MeterAsync(b, inB[0])));
        Assert.Null(Last(await c.MeterAsync(a, inA[1])));
        Assert.Equal(0, (await c.GetAsync($"buildings/{a}/reading"))["open"]!.GetValue<int>());
        Assert.Equal(0, await Db(db => db.Meters.CountAsync(x => x.BuildingId == a && x.ReachedByModemId != null)));
        Assert.Equal(0, await Db(db => db.ReadingJobs.CountAsync(x => x.BuildingId == a && x.LeaseOwner != null)));
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", $"buildings/{a}/reading", new { });
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(["12000003"], modem.Asked);
    }

    [Fact]
    public async Task Ayni_modem_ayni_anda_iki_binaya_baglanamaz()
    {
        var c = (await rig.ResellerAsync()).Client;
        var buildings = new List<Guid>();
        foreach (var i in Enumerable.Range(1, 4)) buildings.Add((await BuildingAsync(c, $"Bina {i}", $"1210000{i}")).Item1);
        var imei = NewImei();
        var id = await c.IdAsync("modems", ModemBody(imei, null));
        var codes = await Task.WhenAll(buildings.Select(async b => (await c.SendAsync("PUT", $"modems/{id}", ModemBody(imei, b))).StatusCode));
        Assert.Equal((1, 3), (codes.Count(x => x == HttpStatusCode.NoContent), codes.Count(x => x == HttpStatusCode.Conflict)));
        // Okuma yalnız modemin bağlandığı binada başlar.
        var winner = (await ModemAsync(c, imei))["buildingId"]!.GetValue<Guid>();
        Assert.Equal([winner], await Db(db => db.ReadingBatches.Where(x => buildings.Contains(x.BuildingId)).Select(x => x.BuildingId).ToListAsync()));
    }

    [Fact]
    public async Task Sayac_numarasi_degisince_yeni_numarayla_okunur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "13000001");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var modem = await ConnectAsync(imei, M("13000001", 111), M("13000009", 999));
        modem.BeforeRespond = n => n == "13000001" ? gate.Task : Task.FromResult(true);
        await UntilAsync(() => Task.FromResult(modem.Asked.Contains("13000001")), "sayaç istenmedi");
        // Okuma sürerken numara düzeltiliyor: eski numaranın yanıtı yazılmaz, aynı iş yeni numarayla sürer.
        await c.PutAsync($"meters/{ids[0]}", PropertyBodies.Meter("13000009"));
        gate.SetResult(true);
        var p = await DoneAsync(c, b);
        Assert.Equal((1, 0), (p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        Assert.Equal(999, Last(await c.MeterAsync(b, ids[0])));
        var history = (await c.GetAsync($"meters/{ids[0]}/readings")).AsArray();
        Assert.Equal("13000009", Assert.Single(history)!["meterNumber"]!.GetValue<string>());

        // Sayaç değişimi: tüketim toplanır, eski numara artık hiç istenmez.
        modem.With(M("13000005", 7));
        await c.PostAsync($"meters/{ids[0]}/replace", new { newNumber = "13000005", oldLastIndex = 1009, newFirstIndex = 5 });
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(["13000005"], modem.Asked);
        Assert.Equal(12, (await c.MeterAsync(b, ids[0]))["usage"]!.GetValue<double>());
    }

    [Fact]
    public async Task Silinen_sayac_ve_bina_okumadan_cikar_gecmis_kalir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "14000001", "14000002", "14000003");
        var imei = NewImei();
        var modemId = await c.IdAsync("modems", ModemBody(imei, b));
        await using var modem = await ConnectAsync(imei, M("14000001", 1), M("14000002", 2), M("14000003", 3));
        await DoneAsync(c, b);

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        modem.Meters["14000001"].Index = 50;
        modem.BeforeRespond = n => n == "14000001" ? gate.Task : Task.FromResult(true);
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await UntilAsync(() => Task.FromResult(modem.Asked.Contains("14000001")), "sayaç istenmedi");
        await c.DeleteAsync($"meters/{ids[0]}");
        await c.DeleteAsync($"meters/{ids[1]}");
        gate.SetResult(true);
        var p = await DoneAsync(c, b);
        Assert.Equal((1, 2), (p["done"]!.GetValue<int>(), p["cancelled"]!.GetValue<int>()));
        Assert.DoesNotContain("14000002", modem.Asked);
        Assert.Equal([1d], await Db(db => db.Readings.Where(x => x.MeterId == ids[0]).Select(x => x.Index).ToListAsync()));

        // Bina silinince modem boşa çıkar, bağlantısı sürer ve başka binaya verilebilir.
        await c.DeleteAsync($"buildings/{b}");
        Assert.Null((await ModemAsync(c, imei))["buildingId"]);
        Assert.Equal(0, await Db(db => db.ReadingJobs.CountAsync(x => x.BuildingId == b && (x.Status == JobStatus.Pending || x.Status == JobStatus.Running))));
        var (b2, ids2) = await BuildingAsync(c, "İkinci", "14000003");
        await c.PutAsync($"modems/{modemId}", ModemBody(imei, b2));
        await DoneAsync(c, b2);
        Assert.Equal(3, Last(await c.MeterAsync(b2, ids2[0])));

        // Silinen modemin bağlantısı kapanır, aynı IMEI yeniden kaydedilebilir.
        await c.DeleteAsync($"modems/{modemId}");
        await modem.Closed.WaitAsync(TimeSpan.FromSeconds(5));
        await c.PostAsync("modems", ModemBody(imei, null));
    }

    [Fact]
    public async Task Okuma_yarida_kalinca_is_kilitli_kalmaz()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "15000001", "15000002");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        await using (var first = new SimulatedModem(imei).With(M("15000001", 10), M("15000002", 20)))
        {
            // İkinci sayaç okunurken bağlantı kopuyor.
            first.BeforeRespond = n => { if (n != "15000002") return Task.FromResult(true); first.Drop(); return Task.FromResult(false); };
            await first.ConnectAsync("127.0.0.1", _gateway.Port);
            await UntilAsync(async () => (await ModemAsync(c, imei))["state"]!.GetValue<string>() == "offline", "kopma görülmedi");
        }
        Assert.Equal(1, (await c.GetAsync($"buildings/{b}/reading"))["open"]!.GetValue<int>());
        await using var second = await ConnectAsync(imei, M("15000001", 10), M("15000002", 20));
        var p = await DoneAsync(c, b);
        Assert.Equal((2, 0), (p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        Assert.Equal(["15000002"], second.Asked);

        // Yarı kopuk eski bağlantı dururken modem yeniden bağlanırsa yenisi geçerlidir.
        await using var third = await ConnectAsync(imei, M("15000001", 11), M("15000002", 21));
        await second.Closed.WaitAsync(TimeSpan.FromSeconds(5));
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(21, Last(await c.MeterAsync(b, ids[1])));
    }

    [Fact]
    public async Task Yanit_vermeyen_ve_yanlis_sayac_hatali_olur_digerleri_etkilenmez()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "16000001", "16000002", "16000003");
        await c.PutAsync($"meters/{ids[2]}/index", new { firstIndex = 500, index = 600 });
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        var stranger = M("16000001", 77);
        stranger.Distort = _ => M("99999999", 77).Respond();
        var reversed = M("16000002", 5);
        (reversed.FlowTemp, reversed.ReturnTemp) = (30, 40);
        await using var modem = await ConnectAsync(imei, stranger, reversed, M("16000003", 3));
        var p = await DoneAsync(c, b);
        Assert.Equal((1, 2), (p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        var m = await c.MeterAsync(b, ids[0]);
        Assert.Contains("başka bir sayaçtan", m["problem"]!.GetValue<string>());
        Assert.Null(Last(m));
        Assert.False((await c.MeterAsync(b, ids[1]))["isDefective"]!.GetValue<bool>());
        Assert.Contains("ters", (await c.MeterAsync(b, ids[1]))["problem"]!.GetValue<string>());
        m = await c.MeterAsync(b, ids[2]);
        Assert.Equal(600, Last(m));
        Assert.Contains("küçük", m["problem"]!.GetValue<string>());

        // Düzelen sayaç yeniden okununca hata kalkar; tek sayaç okunabilir.
        modem.With(M("16000001", 78));
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { meterId = ids[0] });
        await DoneAsync(c, b);
        Assert.All(modem.Asked, x => Assert.Equal("16000001", x));
        m = await c.MeterAsync(b, ids[0]);
        Assert.Equal((78d, false, null), (Last(m), m["isDefective"]!.GetValue<bool>(), m["problem"]));
    }

    [Fact]
    public async Task Okunamayan_sayac_digerlerini_bekletmez_tur_sonunda_yeniden_denenir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, _) = await BuildingAsync(c, "Turlu", "16000001", "16000002", "16000003");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        var silent = M("16000001", 1);
        silent.Silent = true;
        // İkinci sayaç yalnızca FCB'siz komutla okunur: ilk turda atlanır, ikinci turda okunur.
        await using var modem = await ConnectAsync(imei, silent, M("16000002", 2, false), M("16000003", 3));
        var p = await DoneAsync(c, b);
        Assert.Equal((2, 1), (p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        Assert.Equal(["16000001", "16000002", "16000003", "16000001", "16000002", "16000001", "16000001"], modem.Asked);
    }

    [Fact]
    public async Task Diger_sifirlama_bicimi_kendiliginden_denenir_ve_bina_icin_hatirlanir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, _) = await BuildingAsync(c, "Sıfırlama", "17000001", "17000002");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        SimulatedMeter Fd(string n) => new() { Number = n, Index = 5, NeedsNetworkReset = true };
        await using var modem = await ConnectAsync(imei, Fd("17000001"), Fd("17000002"));
        Assert.Equal(2, (await DoneAsync(c, b))["done"]!.GetValue<int>());
        Assert.True(await Db(db => db.Buildings.Where(x => x.Id == b).Select(x => x.ResetViaNetworkLayer).SingleAsync()));
        modem.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(["17000001", "17000002"], modem.Asked);
    }

    [Fact]
    public async Task Tek_sayac_okunamazsa_hat_yoklanir_ve_bulunan_numara_soylenir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Yoklama", "18000001");
        var imei = NewImei();
        var other = M("18000009", 77);
        await using var modem = await ConnectAsync(imei, other);
        await c.PostAsync("modems", ModemBody(imei, b));
        // Bina okumasında hat yoklanmaz; tek sayaç okumasında yoklanır.
        await DoneAsync(c, b);
        Assert.DoesNotContain("FFFFFFFF", modem.Asked);
        async Task<string> ProblemAsync()
        {
            await c.PostAsync($"buildings/{b}/reading", new JsonObject { ["meterId"] = ids[0] });
            await DoneAsync(c, b);
            var m = await c.MeterAsync(b, ids[0]);
            Assert.Null(Last(m));
            return m["problem"]!.GetValue<string>();
        }
        Assert.Contains("18000009", await ProblemAsync());
        other.Silent = true;
        Assert.Contains("hiçbir sayaçtan", await ProblemAsync());
        Assert.Equal(0, await Db(db => db.Readings.CountAsync(x => x.MeterId == ids[0])));
    }

    [Fact]
    public async Task Modemin_anlasilmayan_yaniti_kullaniciya_gosterilir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Anlaşılmayan", "15000001");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        var meter = M("15000001", 10);
        meter.Distort = _ => "ERROR TIMEOUT";
        await using var modem = await ConnectAsync(imei, meter);
        Assert.Equal(1, (await DoneAsync(c, b))["failed"]!.GetValue<int>());
        var m = await c.MeterAsync(b, ids[0]);
        Assert.Contains("ERROR TIMEOUT", m["problem"]!.GetValue<string>());
        Assert.Null(Last(m));
    }

    [Fact]
    public async Task Iki_modemli_binada_her_sayac_ulasabilen_modemden_okunur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "17000001", "17000002", "17000003", "17000004");
        var (x, y) = (NewImei(), NewImei());
        await c.PostAsync("modems", ModemBody(x, null));
        await c.PostAsync("modems", ModemBody(y, null));
        await using var mx = await ConnectAsync(x, M("17000001", 1), M("17000002", 2));
        await using var my = await ConnectAsync(y, M("17000003", 3), M("17000004", 4));
        await UntilAsync(async () => (await c.GetAsync("modems?state=online"))["total"]!.GetValue<int>() == 2, "modemler bağlanmadı");
        await c.PutAsync($"modems/{(await ModemAsync(c, x))["id"]}", ModemBody(x, b));
        // Binaya artık tek modem bağlanabilir; önceden iki modem bağlanmış binalar okunmayı sürdürür.
        Assert.Equal("building_has_modem", (await c.FailsAsync(HttpStatusCode.Conflict, "PUT", $"modems/{(await ModemAsync(c, y))["id"]}", ModemBody(y, b)))["code"]!.GetValue<string>());
        await c.FailsAsync(HttpStatusCode.Conflict, "POST", "modems", ModemBody(NewImei(), b));
        await Db(db => db.Modems.Where(m => m.Imei == y).ExecuteUpdateAsync(s => s.SetProperty(m => m.BuildingId, b)));
        // Eski ikinci modem yerinde kalırken düzenlenebilir.
        await c.PutAsync($"modems/{(await ModemAsync(c, y))["id"]}", new JsonObject { ["imei"] = y, ["buildingId"] = b, ["name"] = "İkinci" });
        var p = await DoneAsync(c, b);
        Assert.Equal((4, 0), (p["done"]!.GetValue<int>(), p["failed"]!.GetValue<int>()));
        mx.Asked.Clear();
        my.Asked.Clear();
        await c.PostAsync($"buildings/{b}/reading", new { });
        await DoneAsync(c, b);
        Assert.Equal(["17000001", "17000002"], mx.Asked.Order());
        Assert.Equal(["17000003", "17000004"], my.Asked.Order());
    }

    [Fact]
    public async Task Yalniz_istenen_tur_veya_secilen_sayaclar_okunur()
    {
        var c = (await rig.ResellerAsync()).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("Bina", null, 1, 2));
        var flats = (await c.GetAsync($"buildings/{b}/flats")).AsArray().Select(f => f!["id"]!.GetValue<Guid>()).ToArray();
        var hot = await c.IdAsync($"flats/{flats[0]}/meters", PropertyBodies.Meter("21000001", "hotWater"));
        var cold = await c.IdAsync($"flats/{flats[0]}/meters", PropertyBodies.Meter("21000002", "coldWater"));
        var heat = await c.IdAsync($"flats/{flats[0]}/meters", PropertyBodies.Meter("21000003"));
        var hot2 = await c.IdAsync($"flats/{flats[1]}/meters", PropertyBodies.Meter("21000004", "hotWater"));
        await c.PostAsync("modems", ModemBody(NewImei(), b));
        await c.DeleteAsync($"buildings/{b}/reading");
        async Task<Guid[]> Open() => await Db(db => db.ReadingJobs.Where(x => x.BuildingId == b && ReadingJob.Open.Contains(x.Status)).OrderBy(x => x.Sort).Select(x => x.MeterId).ToArrayAsync());
        async Task<Guid[]> Start(object body)
        {
            await c.PostAsync($"buildings/{b}/reading", body);
            var ids = await Open();
            Assert.Equal(ids.Length, (await c.GetAsync($"buildings/{b}/reading"))["total"]!.GetValue<int>());
            await c.DeleteAsync($"buildings/{b}/reading");
            return ids;
        }
        Assert.Equal([hot, hot2], await Start(new { type = "hotWater" }));
        Assert.Equal([cold], await Start(new { type = "coldWater" }));
        Assert.Equal([heat], await Start(new { type = "calorimeter" }));
        Assert.Equal([hot2], (await Start(new { meterIds = new[] { heat, hot2 } })).Except([heat]));
        Assert.Equal(4, (await Start(new { })).Length);

        // Bina okunurken istenen tür öne geçer, aynı sayaç iki kez sıraya girmez, sonra bina okuması sürer.
        await c.PostAsync($"buildings/{b}/reading", new { meterIds = new[] { heat } });
        await c.PostAsync($"buildings/{b}/reading", new { type = "hotWater" });
        Assert.Equal(new[] { hot, hot2, heat }.Order(), (await Open()).Order());
        await c.PostAsync($"buildings/{b}/reading", new { });
        Assert.Equal((4, 4), ((await Open()).Length, (await c.GetAsync($"buildings/{b}/reading"))["total"]!.GetValue<int>()));
        await c.FailsAsync(HttpStatusCode.Conflict, "POST", $"buildings/{b}/reading", new { type = "hotWater" });
        await c.DeleteAsync($"buildings/{b}/reading");
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", $"buildings/{b}/reading", new { type = "electric" });
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", $"buildings/{b}/reading", new { meterIds = Array.Empty<Guid>() });
        var (_, foreign) = await BuildingAsync(c, "Diğer", "21000009");
        await c.FailsAsync(HttpStatusCode.NotFound, "POST", $"buildings/{b}/reading", new { meterIds = new[] { heat, foreign[0] } });
    }

    [Fact]
    public async Task Yetki_izolasyon_ve_abonelik()
    {
        var a = await rig.ResellerAsync();
        var other = await rig.ResellerAsync();
        var (b, ids) = await BuildingAsync(a.Client, "Bina", "18000001");
        var imei = NewImei();
        var id = await a.Client.IdAsync("modems", ModemBody(imei, null));
        await other.Client.FailsAsync(HttpStatusCode.NotFound, "PUT", $"modems/{id}", ModemBody(imei, null));
        await other.Client.FailsAsync(HttpStatusCode.NotFound, "DELETE", $"modems/{id}");
        await other.Client.FailsAsync(HttpStatusCode.NotFound, "POST", "modems", ModemBody(NewImei(), b));
        await other.Client.FailsAsync(HttpStatusCode.NotFound, "POST", $"buildings/{b}/reading", new { });
        await other.Client.FailsAsync(HttpStatusCode.NotFound, "DELETE", $"buildings/{b}/reading");
        Assert.Equal(0, (await other.Client.GetAsync("modems"))["total"]!.GetValue<int>());
        Assert.Equal("null", await (await other.Client.SendAsync("GET", $"buildings/{b}/reading")).Content.ReadAsStringAsync());
        var viewer = (await a.Client.UserAsync(await a.Client.RoleAsync("İzleyici", Permissions.ModemsView, Permissions.BuildingsView))).Client;
        await viewer.GetAsync("modems");
        await viewer.FailsAsync(HttpStatusCode.Forbidden, "POST", $"buildings/{b}/reading", new { });
        await viewer.FailsAsync(HttpStatusCode.Forbidden, "DELETE", $"modems/{id}");
        var admin = await rig.AdminAsync();
        Assert.StartsWith("Bayi", (await ModemAsync(admin, imei))["resellerName"]!.GetValue<string>());

        // Aboneliği biten bayinin modemi bağlı kalır ama okuma yapılmaz; yenilenince sürer.
        await a.Client.PutAsync($"modems/{id}", ModemBody(imei, b));
        await admin.PutAsync($"resellers/{a.Id}/package", new { endsOn = "2020-01-01" });
        await using var modem = await ConnectAsync(imei, M("18000001", 9));
        await UntilAsync(() => Task.FromResult(modem.KeepAlives > 5), "canlılık işareti gelmedi");
        Assert.Empty(modem.Asked);
        Assert.Equal(0, await _gateway.WorkAsync(w => w.StartDailyAsync(default)));
        await admin.PutAsync($"resellers/{a.Id}/package", new { endsOn = (string?)null });
        await DoneAsync(a.Client, b);
        Assert.Equal(9, Last(await a.Client.MeterAsync(b, ids[0])));
    }

    [Fact]
    public async Task Sunucu_okuma_ortasinda_olurse_yeniden_acilinca_devam_eder()
    {
        var c = (await rig.ResellerAsync()).Client;
        var (b, ids) = await BuildingAsync(c, "Bina", "19000001", "19000002");
        var imei = NewImei();
        await c.PostAsync("modems", ModemBody(imei, b));
        // Gerçek servis ayrı süreçte çalışır ve okuma sırasında zorla öldürülür: temizlik kodu çalışamaz.
        var port = FreePort();
        using (var p = StartProcess(port))
        {
            await using var modem = new SimulatedModem(imei).With(M("19000001", 1), M("19000002", 2));
            modem.BeforeRespond = async n => { if (n == "19000002") { p.Kill(true); await p.WaitForExitAsync(); return false; } return true; };
            await UntilAsync(async () => { try { await modem.ConnectAsync("127.0.0.1", port); return true; } catch (System.Net.Sockets.SocketException) { return false; } }, "servis açılmadı", 30);
            await UntilAsync(() => Task.FromResult(p.HasExited), "servis öldürülemedi", 30);
        }
        Assert.Equal(1, await Db(db => db.ReadingJobs.CountAsync(x => x.BuildingId == b && x.Status == JobStatus.Running)));
        Assert.Equal(1, Last(await c.MeterAsync(b, ids[0])));
        // Çöken servis "ayrıldı" yazamadı; modem yine de kısa sürede çevrimdışı görünür ve kira kendiliğinden biter.
        rig.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("offline", (await ModemAsync(c, imei))["state"]!.GetValue<string>());
        await using var again = await ConnectAsync(imei, M("19000001", 1), M("19000002", 2));
        await DoneAsync(c, b);
        Assert.Equal(2, Last(await c.MeterAsync(b, ids[1])));
        Assert.Equal(["19000002"], again.Asked);
    }

    private static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private Process StartProcess(int port)
    {
        var info = new ProcessStartInfo("dotnet", typeof(GatewayServer).Assembly.Location) { UseShellExecute = false, CreateNoWindow = true };
        (info.Environment["DATABASE_URL"], info.Environment["MODEM_PORT"], info.Environment["MODEM_SETTLE_SECONDS"], info.Environment["MODEM_RESPONSE_SECONDS"], info.Environment["MODEM_LEASE_MARGIN_SECONDS"], info.Environment["MODEM_RETRY_SECONDS"]) =
            (rig.ConnectionString, port.ToString(), "0", "30", "10", "1");
        return Process.Start(info)!;
    }

    [Fact]
    public async Task Gunluk_okuma_gununde_bir_kez_baslar_sahipsiz_is_sonunda_kapanir()
    {
        var reseller = await rig.ResellerAsync();
        var c = reseller.Client;
        var today = Lumo.Core.Resellers.Subscription.Today(rig.Clock).Day;
        async Task<Guid> Make(string name, string number, int? every, int invoiceDay)
        {
            var (b, _) = await BuildingAsync(c, name, number);
            var body = PropertyBodies.Building(name);
            (body["readingEveryDays"], body["invoiceDay"]) = (every, invoiceDay);
            await c.PutAsync($"buildings/{b}", body);
            await c.PostAsync("modems", ModemBody(NewImei(), b));
            await c.DeleteAsync($"buildings/{b}/reading");
            return b;
        }
        var other = today == 1 ? 2 : 1;
        var daily = await Make("Her gün", "20000001", 1, other);
        var invoice = await Make("Fatura günü", "20000002", 31, today);
        var off = await Make("Kapalı", "20000003", null, today);
        var notToday = await Make("Başka gün", "20000004", 31, today == 31 ? 1 : other);
        await _gateway.WorkAsync(w => w.StartDailyAsync(default));
        Assert.Equal(0, await _gateway.WorkAsync(w => w.StartDailyAsync(default)));
        async Task<int> Open(Guid b) => (await c.GetAsync($"buildings/{b}/reading"))["open"]!.GetValue<int>();
        Assert.Equal((1, 1, 0), (await Open(daily), await Open(invoice), await Open(off)));
        if (today != 31) Assert.Equal(0, await Open(notToday));

        rig.Clock.Advance(TimeSpan.FromHours(21));
        await c.LoginAsync(reseller.Email, Rig.Password);
        await _gateway.WorkAsync(async w => { await w.SweepAsync(default); return 0; });
        Assert.Equal(0, await Open(daily));
        Assert.Equal(1, (await c.GetAsync($"buildings/{daily}/reading"))["failed"]!.GetValue<int>());
    }
}
