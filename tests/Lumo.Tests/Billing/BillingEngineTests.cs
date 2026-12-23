using Lumo.Billing;

namespace Lumo.Tests.Billing;

/// <summary>Eski sisteme bakmadan, elle hesaplanan değerlerle ve genel kurallarla yapılan denetimler.</summary>
public class BillingEngineTests
{
    private static readonly DateTime Now = new(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);

    private static MeterInput Meter(MeterType type, double? usage) => new()
    {
        Id = Guid.NewGuid(), Type = type, FirstIndex = 1000, LastIndex = 1000 + usage, FirstReadingAt = Now.AddDays(-30), LastReadingAt = usage is null ? null : Now.AddHours(-1)
    };
    private static MeterInput Heat(double? usage, SharingType sharing = SharingType.None, int? rate = null) => Meter(MeterType.Calorimeter, usage) with { Sharing = sharing, ManipulationRate = rate };
    private static MeterInput Hot(double? usage) => Meter(MeterType.HotWater, usage);
    private static FlatInput Flat(params MeterInput[] meters) => new() { Id = Guid.NewGuid(), FloorArea = 100, Meters = meters };
    private static BillingInput Term(TermType term, params FlatInput[] flats) => new()
    {
        Term = term, NowUtc = Now, Flats = flats,
        Parameters = new() { LowerCalorificValue = 8000, WaterTemperature = 50, GasUnitPrice = 10, GasInvoiceAmount = 10_000, WaterUnitPrice = 20, ManipulationRate = 40, SharedRate = 30 }
    };
    private static BillingInput With(BillingInput x, Func<BillingParameters, BillingParameters> change) => x with { Parameters = change(x.Parameters) };
    private static decimal Gas(Invoice i) => i.GasCost + i.GasAdjustmentCost + i.SharedGasCost + i.HotWaterHeatingCost + i.SharedHotWaterCost;
    private static void Near(decimal expected, decimal actual) => Assert.InRange(actual, expected - 0.000001m, expected + 0.000001m);
    private static void Fails(string code, BillingInput input) => Assert.Equal(code, Assert.Throws<BillingException>(() => BillingEngine.Calculate(input)).Code);

    [Fact]
    public void Winter_by_hand()
    {
        // Sıcak su 10 m³: 1,2 × 10.000 L × 40 °C / 8000 = 60 m³ gaz × 10 = 600 TL. Ortak: 9400 × %30 = 2820. Isınma: 6580.
        // Tüketimler 900 ve 100: ortalama 500, alt sınır %40 = 200. Faturalanan 900 + 200 = 1100.
        var r = BillingEngine.Calculate(Term(TermType.Winter, Flat(Heat(900), Hot(4)), Flat(Heat(100), Hot(6))));
        Near(600, r.Summary.WaterHeatingCost);
        Near(2820, r.Summary.SharedGasCost);
        Near(6580, r.Summary.HeatingCost);
        var (a, b) = (r.Invoices[0], r.Invoices[1]);
        Near(6580m * 900 / 1100 + 1410 + 240 + 80, a.Total);
        Near(6580m * 200 / 1100 + 1410 + 360 + 120, b.Total);
        Assert.Equal(100, b.GasAdjustment);
        Assert.Contains(b.Notes, n => n.Code == NoteCode.BilledByMinimumHeating);
        Assert.Contains(b.Notes, n => n.Code == NoteCode.CanIncreaseThermostat);
        Assert.Equal(180, a.Notes.Single(n => n.Code == NoteCode.HighHeatingUsage).Rate!.Value, 6);
    }

    [Fact]
    public void Summer_by_hand()
    {
        // 10 m³ su 600 TL'ye ısınır; faturanın kalan 9400 TL'si alana göre ikiye bölünür.
        var r = BillingEngine.Calculate(Term(TermType.Summer, Flat(Hot(4)), Flat(Hot(6))));
        Near(4700 + 240 + 80, r.Invoices[0].Total);
        Near(4700 + 360 + 120, r.Invoices[1].Total);
    }

    [Fact]
    public void Summer_refund_never_exceeds_own_heating_cost()
    {
        var r = BillingEngine.Calculate(With(Term(TermType.Summer, Flat(Hot(1)), Flat(Hot(9))), p => p with { GasInvoiceAmount = 100 }));
        Near(20, r.Invoices[0].Total); // yalnızca şebeke suyu kalır
    }

    [Theory]
    [InlineData(TermType.Winter, 0), InlineData(TermType.Winter, 30), InlineData(TermType.Winter, 100), InlineData(TermType.Summer, 30)]
    public void Everything_on_the_gas_invoice_is_charged(TermType term, int sharedRate)
    {
        var random = new Random(5);
        for (var n = 0; n < 200; n++)
        {
            var flats = Enumerable.Range(0, random.Next(2, 20)).Select(_ => Flat(
                Heat(random.Next(5) == 0 ? null : random.NextDouble() * 900, SharingType.None) is var h && h.LastIndex is null ? h with { Sharing = SharingType.BuildingAverage } : h with { Sharing = (SharingType)random.Next(1, 5), ManipulationRate = random.Next(3) == 0 ? random.Next(1, 101) : null },
                Hot(random.NextDouble() * 10)) with { FloorArea = random.Next(50, 200), IsIncludedInShared = random.Next(6) > 0 }).Append(Flat(Heat(300), Hot(3))).ToArray();
            var input = With(Term(term, flats), p => p with { SharedRate = sharedRate, GasInvoiceAmount = 50_000 });
            var r = BillingEngine.Calculate(input);
            Near(50_000, r.Invoices.Sum(Gas));
            Assert.All(r.Invoices, i => Near(Gas(i) + i.HotWaterCityCost + i.ColdWaterCost + i.ServiceFee + i.ExtraCostsTotal, i.Total));
        }
    }

    // Onaylı düzeltme 1
    [Fact]
    public void Own_rate_is_a_percentage()
    {
        var flats = new[] { Flat(Heat(900)), Flat(Heat(100)) };
        var global = BillingEngine.Calculate(Term(TermType.Winter, flats));
        var own = BillingEngine.Calculate(With(Term(TermType.Winter, flats.Select(f => f with { Meters = f.Meters.Select(m => m with { ManipulationRate = 40 }).ToList() }).ToArray()), p => p with { ManipulationRate = 0 }));
        Assert.Equal(global.Invoices.Select(i => (i.Total, i.MinimumGasUsage)), own.Invoices.Select(i => (i.Total, i.MinimumGasUsage)));
    }

    // Onaylı düzeltme 2
    [Theory]
    [InlineData(SharingType.BuildingAverage, 500), InlineData(SharingType.BuildingLowest, 200), InlineData(SharingType.BuildingHighest, 900)]
    public void Building_value_replaces_the_reading_even_when_reading_is_higher(SharingType sharing, double billed)
    {
        var r = BillingEngine.Calculate(Term(TermType.Winter, Flat(Heat(900, sharing)), Flat(Heat(100))));
        Assert.Equal(billed - 900, r.Invoices[0].GasAdjustment, 6);
        Near(r.Summary.HeatingUnitPrice * (decimal)billed, r.Invoices[0].GasCost + r.Invoices[0].GasAdjustmentCost);
        Near(10_000, r.Invoices.Sum(Gas));
    }

    [Fact]
    public void Limited_exemption_with_negative_adjustment_never_makes_gas_negative()
    {
        var exempt = Heat(900, SharingType.BuildingLowest) with { IsExempt = true, ExemptAmount = 1_000_000 };
        var r = BillingEngine.Calculate(Term(TermType.Winter, Flat(exempt), Flat(Heat(100))));
        Near(0, Gas(r.Invoices[0]));
        Near(0, r.Invoices[0].Total);
        Near(10_000, r.Invoices[1].Total); // muafiyeti diğer daire üstlenir
    }

    [Fact]
    public void Exemption_moves_cost_to_the_others()
    {
        var r = BillingEngine.Calculate(Term(TermType.Winter, Flat(Heat(500) with { IsExempt = true, ExemptAmount = 300 }), Flat(Heat(500)), Flat(Heat(500))));
        Near(10_000m / 3 - 300, r.Invoices[0].Total);
        Near(10_000m / 3 + 150, r.Invoices[1].Total);
        Near(10_000, r.Invoices.Sum(i => i.Total));
    }

    [Fact]
    public void Extra_costs_are_split_as_chosen()
    {
        var a = Flat(Heat(500)) with { FloorArea = 50 };
        var b = Flat(Heat(500)) with { FloorArea = 150 };
        ExtraCostInput Cost(ExtraCostSharing s) => new() { Id = Guid.NewGuid(), Amount = 1000, Sharing = s, FlatIds = [a.Id, b.Id] };
        var r = BillingEngine.Calculate(Term(TermType.Winter, a, b) with { ExtraCosts = [Cost(ExtraCostSharing.Direct), Cost(ExtraCostSharing.Equal), Cost(ExtraCostSharing.FloorArea)] });
        Assert.Equal([1000m, 500m, 250m], r.Invoices[0].ExtraCosts.Select(x => x.Amount));
        Assert.Equal([1000m, 500m, 750m], r.Invoices[1].ExtraCosts.Select(x => x.Amount));
    }

    // Kaybolan paralar görünür olmalı
    [Fact]
    public void Money_nobody_pays_is_reported()
    {
        var empty = Flat();
        var only = Flat(Heat(500) with { IsExempt = true });
        var r = BillingEngine.Calculate(Term(TermType.Winter, only, empty) with
        {
            ExtraCosts = [new() { Id = Guid.NewGuid(), Amount = 1000, Sharing = ExtraCostSharing.Equal, FlatIds = [only.Id, empty.Id] }]
        });
        Near(500, r.UninvoicedExtraCosts);
        Near(10_000, r.UndistributedExemptions);
    }

    // Onaylı düzeltme 7
    [Fact]
    public void Impossible_terms_explain_themselves()
    {
        Fails("no_calorimeters", Term(TermType.Winter, Flat(Hot(3))));
        Fails("no_hot_water_meters", Term(TermType.Summer, Flat(Meter(MeterType.ColdWater, 3))));
        Fails("no_meters", Term(TermType.Summer, Flat(Heat(3))));
        Fails("no_heating_usage", Term(TermType.Winter, Flat(Heat(0))));
        Fails("no_shared_area", Term(TermType.Winter, Flat(Heat(5)) with { IsIncludedInShared = false }));
        Fails("no_usage", Term(TermType.Summer, Flat(Hot(0))) with { GasPriceType = GasPriceType.Inferred });
        Fails("invalid_calorific_value", With(Term(TermType.Winter, Flat(Heat(5))), p => p with { LowerCalorificValue = 0 }));
        Fails("invalid_rate", With(Term(TermType.Winter, Flat(Heat(5))), p => p with { SharedRate = 101 }));
        Fails("no_heating_usage", With(Term(TermType.Winter, Flat(Heat(0, SharingType.BuildingLowest))), p => p with { ManipulationRate = 0 }));
    }

    [Fact]
    public void Missing_readings_block_the_term_at_thirty_percent()
    {
        FlatInput[] Flats(int missing) => Enumerable.Range(0, 10).Select(i => Flat(Heat(100) with { LastReadingAt = i < missing ? Now.AddDays(-3) : Now })).ToArray();
        Assert.Equal(10, BillingEngine.Calculate(Term(TermType.Winter, Flats(2))).Invoices.Count);
        Fails("too_many_missing_readings", Term(TermType.Winter, Flats(3)));
        Assert.Equal(2, BillingEngine.MissingReadings(Term(TermType.Winter, Flats(2))).Count);
    }

    [Fact]
    public void Unreadable_calorimeter_needs_a_decision()
    {
        var flats = Enumerable.Range(0, 9).Select(_ => Flat(Heat(100))).ToList();
        var broken = Heat(null);
        var error = Assert.Throws<BillingException>(() => BillingEngine.Calculate(Term(TermType.Winter, [.. flats, Flat(broken)])));
        Assert.Equal(("sharing_type_required", broken.Id), (error.Code, error.MeterIds.Single()));
    }
}
