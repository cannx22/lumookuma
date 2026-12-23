using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumo.Billing;

namespace Lumo.Tests.Billing;

/// <summary>
/// Beklenen değerler ESKİ programın kendi kodundan alındı (scripts/compare-old.sh --altin). Tolerans yoktur:
/// bu test kırılırsa hesap mantığı değişmiş demektir; dosyayı yenilemeden önce değişikliğin onaylandığından emin olun.
/// </summary>
public class GoldenTests
{
    private sealed record Golden(string Name, BillingInput Input, BillingResult Expected);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    [Fact]
    public void Results_match_the_old_system_exactly()
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Billing", "eski-sonuclar.json.gz")), CompressionMode.Decompress);
        var all = JsonSerializer.Deserialize<List<Golden>>(gz, Json)!;
        Assert.True(all.Count >= 150);
        Assert.Equal(3, all.Select(x => x.Input.Term).Distinct().Count());

        foreach (var g in all)
        {
            var actual = BillingEngine.Calculate(g.Input);
            Assert.True(g.Expected.GasUnitPrice == actual.GasUnitPrice, g.Name);
            Assert.True(g.Expected.Summary == actual.Summary, $"{g.Name}\n{g.Expected.Summary}\n{actual.Summary}");
            Assert.True(g.Expected.Invoices.Count == actual.Invoices.Count, g.Name);
            foreach (var (e, a) in g.Expected.Invoices.Zip(actual.Invoices))
            {
                Assert.True(e with { ExtraCosts = [], Notes = [] } == a with { ExtraCosts = [], Notes = [] }, $"{g.Name}\n{e}\n{a}");
                Assert.Equal(e.ExtraCosts, a.ExtraCosts);
                Assert.Equal(e.Notes.Distinct().OrderBy(n => n.Code), a.Notes.OrderBy(n => n.Code));
            }
        }
    }
}
