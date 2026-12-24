using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Lumo.Billing;
using Lumo.Core.Terms;
using Lumo.Documents;
using PdfSharp.Pdf.IO;

namespace Lumo.Tests;

public class DocumentTests(Rig rig) : IClassFixture<Rig>
{
    private static async Task<byte[]> FileAsync(Client c, string path, object? body = null)
    {
        var r = await c.SendAsync(body is null ? "GET" : "POST", path, body);
        Assert.True(r.IsSuccessStatusCode, $"{path}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadAsByteArrayAsync();
    }

    /// <summary>LUMO_BELGE_KLASORU verilirse üretilen dosyalar gözle bakmak için oraya yazılır.</summary>
    private static void Keep(string name, byte[] data)
    {
        if (Environment.GetEnvironmentVariable("LUMO_BELGE_KLASORU") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, name), data);
    }

    private static ByteArrayContent Sheet(params object?[][] rows)
    {
        using var book = new XLWorkbook();
        var s = book.AddWorksheet("Liste");
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } v) s.Cell(r + 1, c + 1).Value = XLCellValue.FromObject(v);
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return Body(ms.ToArray());
    }
    private static ByteArrayContent Body(byte[] data) => new(data) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } };
    private static readonly object[] Head = ["Blok", "Daire No", "Ad Soyad", "M2", "Protokol", "Sayaç Türü", "Sayaç No", "İlk Endeks", "Son Endeks", "Son Okuma Tarihi"];
    private const string Logo = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private static int N(JsonNode n, string f) => n[f]!.GetValue<int>();

    [Fact]
    public async Task Fatura_fis_liste_ve_excel_uretilir()
    {
        var c = (await rig.ResellerAsync("Işıldak Ölçüm Hizmetleri")).Client;
        var s = await TermBodies.SetupAsync(c, "Çınar Apartmanı");
        var logo = Convert.FromBase64String(Logo);
        var up = await c.SendAsync("PUT", "profile/logo", Body(logo));
        Assert.True(up.IsSuccessStatusCode, await up.Content.ReadAsStringAsync());
        await c.PostAsync($"buildings/{s.Building}/costs", new { description = "Asansör bakımı", amount = 1000, sharing = "equal", isRecurring = true, isEnabled = true });
        var body = TermBodies.Create("Aralık 2026", (s.Building, 9000));
        body["reminder"] = "Ödemenizi son ödeme tarihine kadar yapınız.";
        var id = await c.TermAsync(body);
        var invoice = (await c.GetAsync($"terms/{id}"))["invoices"]![0]!["id"]!.GetValue<Guid>();
        foreach (var (kind, pages) in new[] { ("a5", 2), ("termal", 2), ("liste", 1) })
        {
            var data = await FileAsync(c, $"terms/file?ids={id}&kind={kind}");
            Keep(kind + ".pdf", data);
            using var pdf = PdfReader.Open(new MemoryStream(data), PdfDocumentOpenMode.Import);
            Assert.Equal(pages, pdf.PageCount);
        }
        using (var one = PdfReader.Open(new MemoryStream(await FileAsync(c, $"terms/file?ids={id}&kind=a5&invoiceId={invoice}")), PdfDocumentOpenMode.Import)) Assert.Equal(1, one.PageCount);
        await c.FailsAsync(HttpStatusCode.NotFound, "GET", $"terms/file?ids={id}&kind=baska");

        var excel = await FileAsync(c, $"terms/file?ids={id}&kind=excel");
        Keep("liste.xlsx", excel);
        using var book = new XLWorkbook(new MemoryStream(excel));
        var sheet = book.Worksheet(1);
        var last = sheet.LastColumnUsed()!.ColumnNumber();
        Assert.Equal("Şükrü Çağlayan 1", sheet.Cell(5, 2).GetString());
        // Satırdaki para sütunları toplamı, faturanın toplamını verir.
        for (var row = 5; row <= 7; row++)
        {
            var money = Enumerable.Range(3, last - 3).Where(x => !sheet.Cell(4, x).GetString().Contains('(')).Sum(x => sheet.Cell(row, x).GetDouble());
            Assert.Equal(sheet.Cell(row, last).GetDouble(), money, 2);
        }
    }

    [Fact]
    public void Bozuk_logo_faturayi_engellemez()
    {
        var detail = new Invoice { FlatId = Guid.NewGuid(), Total = 10, ServiceFee = 10 };
        var invoice = new InvoiceDto(Guid.NewGuid(), detail.FlatId, 1, "1", Lumo.Core.Properties.FlatType.Flat, 100, "Ad", null, 10, detail, [], InvoiceLines.Of(detail, TermType.Winter, []), []);
        var term = new TermDto(Guid.NewGuid(), Guid.NewGuid(), "Bina", null, null, "Dönem", TermType.Winter, GasPriceType.Invoiced, DateTime.UtcNow, DateTime.UtcNow, null, null, new(), new(), null, 1, 10, 0, 0, null, null, [], null, null, false, DateTime.UtcNow, [invoice]);
        foreach (var logo in new byte[]?[] { null, [0x89, 0x50, 0x4E, 0x47, 1, 2, 3], Convert.FromBase64String(Logo) })
        {
            var issuer = new Issuer("Bayi", null, null, null, logo);
            Assert.NotEmpty(InvoicePdf.A5([term], issuer));
            Assert.NotEmpty(InvoicePdf.Thermal([term], issuer));
            Assert.NotEmpty(InvoicePdf.List([term], issuer));
        }
    }

    /// <summary>Muafiyet, arıza, düşük tüketim, ek gider karışık rastgele binalarda fatura satırlarının toplamı hep fatura toplamıdır.</summary>
    [Fact]
    public void Fatura_satirlari_her_zaman_toplami_verir()
    {
        var r = new Random(7);
        var checkedInvoices = 0;
        for (var n = 0; n < 3000; n++)
        {
            var term = n % 2 == 0 ? TermType.Winter : TermType.Summer;
            var now = DateTime.UtcNow;
            var flats = Enumerable.Range(0, r.Next(1, 8)).Select(_ => new FlatInput
            {
                Id = Guid.NewGuid(), FloorArea = r.Next(40, 200), IsIncludedInShared = r.Next(8) > 0, IsServiceFeeExempt = r.Next(6) == 0,
                Meters = new[] { MeterType.Calorimeter, MeterType.HotWater, MeterType.ColdWater }.Where(_ => r.Next(6) > 0).Select(t => new MeterInput
                {
                    Id = Guid.NewGuid(), Type = t, FirstIndex = 10, LastIndex = 10 + r.Next(0, 900), FirstReadingAt = now, LastReadingAt = now, Sharing = t == MeterType.Calorimeter && r.Next(6) == 0 ? SharingType.BuildingAverage : SharingType.None,
                    IsExempt = r.Next(4) == 0, ExemptAmount = r.Next(2) == 0 ? null : r.Next(1, 800)
                }).ToList()
            }).ToList();
            var cost = new ExtraCostInput { Id = Guid.NewGuid(), Amount = r.Next(1, 3000), Sharing = ExtraCostSharing.Equal, FlatIds = flats.Select(f => f.Id).ToList() };
            var input = new BillingInput
            {
                Term = term, GasPriceType = GasPriceType.Invoiced, NowUtc = now, Flats = flats, ExtraCosts = [cost],
                Parameters = new() { LowerCalorificValue = 8250, WaterTemperature = 55, GasUnitPrice = 12.5m, GasInvoiceAmount = r.Next(2000, 60000), WaterUnitPrice = 45, ServiceFee = 35, ManipulationRate = 40, SharedRate = 30 }
            };
            BillingResult result;
            try { result = BillingEngine.Calculate(input); } catch (BillingException) { continue; }
            foreach (var i in result.Invoices)
            {
                var lines = InvoiceLines.Of(i, term, [new(cost.Id, "Gider", cost.Amount, cost.Sharing, false)]);
                Assert.True(Math.Abs(lines.Sum(x => x.Amount) - i.Total) < 0.005m, $"{term}: {lines.Sum(x => x.Amount)} != {i.Total}");
                checkedInvoices++;
            }
        }
        Assert.True(checkedInvoices > 3000, checkedInvoices.ToString());
    }

    [Fact]
    public async Task Excel_once_gosterilir_sonra_aktarilir_ve_guncellenir()
    {
        var c = (await rig.ResellerAsync()).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("A Blok"));
        object?[][] rows =
        [
            ["Bina listesi"], Head, ["A", 1, "Ayşe Işık", 85.5, 2, 4, 1234567, 100, 250.5], ["A", 1, null, null, 2, 6, "00077", "1.010,5", "1.020,5"],
            ["A Blok", 2, "=1+1", null, "Modem", "Soğuk su", 88, null, 12, "22.12.2026"], [null, 3, "Boş Daire", 60]
        ];
        // PostAsync gövdeyi bir kez gönderir; her çağrıda yeniden üretilir.
        var preview = await c.PostAsync($"buildings/{b}/meters/excel", Sheet(rows));
        Assert.Equal((false, 4, 3, 3, 3, 0), (preview["applied"]!.GetValue<bool>(), N(preview, "rows"), N(preview, "newFlats"), N(preview, "newMeters"), N(preview, "indexChanges"), preview["errors"]!.AsArray().Count));
        Assert.Single(preview["warnings"]!.AsArray());
        Assert.Empty((await c.GetAsync($"buildings/{b}/flats")).AsArray());
        Assert.True((await c.PostAsync($"buildings/{b}/meters/excel?apply=true", Sheet(rows)))["applied"]!.GetValue<bool>());
        var flats = (await c.GetAsync($"buildings/{b}/flats")).AsArray();
        Assert.Equal((3, 85.5, 100, "=1+1"), (flats.Count, flats[0]!.Number("floorArea"), flats[1]!.Number("floorArea"), flats[1]!["occupantName"]!.GetValue<string>()));
        Assert.Equal((150.5, 1010.5), (flats[0]!["meters"]![0]!.Number("usage"), flats[0]!["meters"]![1]!.Number("firstIndex")));

        // İndirilen dosya olduğu gibi geri yüklenince hiçbir şey değişmez; adlar formül olmaz.
        var file = await FileAsync(c, $"buildings/{b}/meters/excel");
        Keep("sayaclar.xlsx", file);
        using (var book = new XLWorkbook(new MemoryStream(file))) Assert.DoesNotContain(book.Worksheet(1).CellsUsed(), x => x.HasFormula);
        var same = await c.PostAsync($"buildings/{b}/meters/excel?apply=true", Body(file));
        Assert.Equal((0, 0, 0, 0, 0, 0), (N(same, "newFlats"), N(same, "updatedFlats"), N(same, "newMeters"), N(same, "updatedMeters"), N(same, "indexChanges"), same["errors"]!.AsArray().Count));

        // Dosya indirildikten sonra gelen okuma eski dosyayla ezilmez.
        var meter = flats[0]!["meters"]![0]!["id"]!.GetValue<Guid>();
        rig.Clock.Advance(TimeSpan.FromMinutes(10));
        await c.PutAsync($"meters/{meter}/index", new { index = 400 });
        var stale = await c.PostAsync($"buildings/{b}/meters/excel?apply=true", Body(file));
        Assert.Equal((0, 1), (N(stale, "indexChanges"), stale["warnings"]!.AsArray().Count));
        Assert.Equal(400, (await c.MeterAsync(b, meter)).Number("lastIndex"));
        var newer = await c.PostAsync($"buildings/{b}/meters/excel?apply=true", Sheet(Head, [null, "1", null, null, null, null, "1234567", null, 410]));
        Assert.Equal((1, 1), (N(newer, "indexChanges"), N(newer, "updatedMeters")));
        Assert.Equal((410, "manual"), ((await c.MeterAsync(b, meter)).Number("lastIndex"), (await c.GetAsync($"meters/{meter}/readings"))[1]!["source"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Hatali_excel_hicbir_seyi_degistirmez()
    {
        var c = (await rig.ResellerAsync(change: null)).Client;
        var b = await c.IdAsync("buildings", PropertyBodies.Building("A Blok", null, 1, 2));
        var f = (await c.GetAsync($"buildings/{b}/flats"))[1]!["id"]!.GetValue<Guid>();
        await c.IdAsync($"flats/{f}/meters", PropertyBodies.Meter("999", last: 50));
        var r = await c.PostAsync($"buildings/{b}/meters/excel?apply=true", Sheet(Head,
            ["A", 5, "İyi satır", 80, 2, 4, 111], ["B", 1, null, 80, 2, 4, 112], ["A", null, null, 80, 2, 4, 113], ["A", 6, null, 80, 2, 5, 114], ["A", 7, null, 80, 2, 4, "123456789"], ["A", 8, null, 80, 2, 4, 111],
            ["A", 1, null, 80, 2, 4, 999], ["A", 2, null, 80, 2, 4, 999, null, 40], ["A", 9, null, "çok", 2, 4, 115], ["A", 10, null, 80, 2, 4, null, 5], ["A", 11, null, 80, 2, 4, 116, null, "9.000"]));
        Assert.False(r["applied"]!.GetValue<bool>());
        Assert.Equal([3, 4, 5, 6, 7, 8, 9, 10, 11, 12], r["errors"]!.AsArray().Select(x => N(x!, "row")).Distinct());
        Assert.Equal(2, (await c.GetAsync($"buildings/{b}/flats")).AsArray().Count);
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", $"buildings/{b}/meters/excel", Body([1, 2, 3]));
        await c.FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", $"buildings/{b}/meters/excel", Sheet(["a", "b"], [1, 2]));
    }

    [Fact]
    public async Task Sablon_doldurulur_siteye_aktarilir_ve_sayac_siniri_korunur()
    {
        var reseller = await rig.ResellerAsync();
        var c = reseller.Client;
        var site = await c.IdAsync("sites", new() { ["name"] = "Site", ["cityId"] = 34 });
        var a = await c.IdAsync("buildings", PropertyBodies.Building("A Blok", site));
        await c.IdAsync("buildings", PropertyBodies.Building("B Blok", site));
        var data = await FileAsync(c, $"buildings/{a}/meters/template", new { floors = 2, flatsPerFloor = 2, flatArea = 90, method = "modem", calorimeter = 1, hotWater = 1 });
        using var book = new XLWorkbook(new MemoryStream(data));
        var s = book.Worksheet(1);
        Assert.Equal(9, s.LastRowUsed()!.RowNumber());
        for (var i = 2; i <= 9; i++) s.Cell(i, 11).Value = (5000 + i).ToString();
        s.Cell(9, 1).Value = "B Blok";
        using var ms = new MemoryStream();
        book.SaveAs(ms);

        await (await rig.AdminAsync()).PutAsync($"resellers/{reseller.Id}/package", new { meterLimit = 7 });
        var refused = await c.PostAsync($"sites/{site}/meters/excel?apply=true", Body(ms.ToArray()));
        Assert.Equal((false, 1), (refused["applied"]!.GetValue<bool>(), refused["errors"]!.AsArray().Count));
        await (await rig.AdminAsync()).PutAsync($"resellers/{reseller.Id}/package", new { meterLimit = 8 });
        var ok = await c.PostAsync($"sites/{site}/meters/excel?apply=true", Body(ms.ToArray()));
        Assert.Equal((true, 5, 8), (ok["applied"]!.GetValue<bool>(), N(ok, "newFlats"), N(ok, "newMeters")));
        Assert.Equal([7, 1], (await c.GetAsync($"sites/{site}"))["blocks"]!.AsArray().Select(x => N(x!, "meterCount")));
    }
}
