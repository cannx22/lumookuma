using System.Text.Json;
using Lumo.Billing;

/// <summary>Rastgele ama tekrarlanabilir binalar. Aynı tohum aynı binayı üretir.</summary>
static class Scenarios
{
    public static BillingInput Random(int seed, DateTime now)
    {
        var r = new Random(seed);
        bool Chance(double p) => r.NextDouble() < p;
        Guid Id() { var b = new byte[16]; r.NextBytes(b); return new Guid(b); }
        T Pick<T>(params T[] v) => v[r.Next(v.Length)];
        decimal Money(double max) => Math.Round((decimal)(r.NextDouble() * max), 2);

        // Her bina bazı özellikleri taşır; böylece hem sade hem karışık binalar sınanır.
        bool exemptions = Chance(.4), sharing = Chance(.5), ownRates = Chance(.3), broken = Chance(.4), excluded = Chance(.4), extras = Chance(.4), feeExempt = Chance(.3), odd = Chance(.15);
        var term = Pick(TermType.Winter, TermType.Winter, TermType.Winter, TermType.Summer, TermType.Summer, TermType.Reset);
        bool hot = term == TermType.Summer ? Chance(.97) : Chance(.7), cold = Chance(.4), heat = term != TermType.Summer ? Chance(.98) : Chance(.5);
        var perM2 = 0.5 + r.NextDouble() * 12;

        MeterInput Meter(MeterType type, double usage)
        {
            var first = Chance(.2) ? 0 : Math.Round(r.NextDouble() * 50_000, 2);
            var read = !(broken && Chance(.12));
            var date = now.AddHours(broken && Chance(.05) ? -60 : -r.Next(1, 40));
            var share = type == MeterType.Calorimeter && ((sharing && Chance(.2)) || (!read && Chance(.92)))
                ? Pick(SharingType.BuildingAverage, SharingType.BuildingHighest, SharingType.BuildingLowest) : SharingType.None;
            var exempt = exemptions && Chance(.2);
            return new MeterInput
            {
                Id = Id(), Type = type, FirstIndex = read || Chance(.5) ? first : null, LastIndex = read ? Math.Round(first + usage, 3) : null,
                FirstReadingAt = now.AddDays(-30), LastReadingAt = read ? date : null, IsDefective = broken && Chance(.05), Sharing = share,
                ManipulationRate = type == MeterType.Calorimeter && ownRates && Chance(.3) ? r.Next(0, 101) : null,
                IsExempt = exempt, ExemptAmount = exempt ? Pick<decimal?>(null, 0m, Money(100), Money(2000), Money(20000)) : null
            };
        }

        var flats = Enumerable.Range(0, r.Next(1, odd ? 5 : Chance(.05) ? 40 : 12)).Select(_ =>
        {
            var area = odd && Chance(.15) ? 0f : (float)Math.Round(40 + r.NextDouble() * 160, Pick(0, 0, 1, 2));
            var meters = new List<MeterInput>();
            if (!Chance(.04))
            {
                double Heat() => Chance(.08) ? 0 : Chance(.03) ? area * (31 + r.NextDouble() * 20) : area * perM2 * (0.1 + r.NextDouble() * 1.9);
                if (heat) for (var i = 0; i < (Chance(.06) ? 2 : 1); i++) meters.Add(Meter(MeterType.Calorimeter, Heat()));
                if (hot && !Chance(.05)) meters.Add(Meter(MeterType.HotWater, Chance(.1) ? 0 : r.NextDouble() * 12));
                if (cold) meters.Add(Meter(MeterType.ColdWater, r.NextDouble() * 20));
                if (Chance(.05)) meters.Add(Meter(Pick(MeterType.Electric, MeterType.HeatShare), r.NextDouble() * 500));
            }
            return new FlatInput { Id = Id(), FloorArea = area, IsIncludedInShared = !(excluded && Chance(odd ? .7 : .15)), IsServiceFeeExempt = feeExempt && Chance(.15), Meters = meters };
        }).ToList();

        return new BillingInput
        {
            Term = term, GasPriceType = Pick(GasPriceType.Invoiced, GasPriceType.Inferred), NowUtc = now, Flats = flats,
            Parameters = new BillingParameters
            {
                LowerCalorificValue = Pick(8250, 8650, 9155), WaterTemperature = r.Next(35, 66), GasUnitPrice = Math.Round((decimal)(2 + r.NextDouble() * 28), Pick(2, 4)),
                GasInvoiceAmount = Money(Chance(.1) ? 500 : 120_000), WaterUnitPrice = Money(120), ServiceFee = Chance(.1) ? 0 : Money(150),
                ManipulationRate = Pick(0, 40, 66, 70, r.Next(0, 101)), SharedRate = Pick(0, 30, 30, r.Next(0, 101))
            },
            ExtraCosts = !extras ? [] : Enumerable.Range(0, r.Next(1, 4)).Select(_ => new ExtraCostInput
            {
                Id = Id(), Amount = Money(10_000), Sharing = Pick(Enum.GetValues<ExtraCostSharing>()),
                FlatIds = flats.Where(_ => Chance(.7)).Select(f => f.Id).DefaultIfEmpty(flats[0].Id).ToList()
            }).ToList()
        };
    }

    /// <summary>Eski projedeki örnek dönem çıktısından yalnızca sayısal girdiler alınır; ad, telefon, abone no okunmaz.</summary>
    public static (BillingInput Input, decimal[] Recorded) FromSample(string path, DateTime now)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement.TryGetProperty("data", out var d) ? d : doc.RootElement;
        var p = root.GetProperty("parameters");
        var ids = new Random(7);
        Guid Id() { var b = new byte[16]; ids.NextBytes(b); return new Guid(b); }
        var invoices = root.GetProperty("billingTermInvoices").EnumerateArray().ToList();
        var flats = invoices.Select(i => new FlatInput
        {
            Id = Id(), FloorArea = i.GetProperty("floorArea").GetSingle(),
            IsIncludedInShared = !i.TryGetProperty("flat", out var f) || f.GetProperty("isIncludedInSharedRate").GetBoolean(),
            Meters = (i.TryGetProperty("billingTermInvoiceUsages", out var u) ? u : i.GetProperty("billingTermMeterUsages")).EnumerateArray().Select(m =>
            {
                double? Index(string n) => m.GetProperty(n) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
                var type = m.GetProperty("meterType").GetProperty("code").GetString() switch { "Calorimeter" => MeterType.Calorimeter, "HotWaterMeter" => MeterType.HotWater, _ => MeterType.ColdWater };
                // Paylaşım tipi yalnızca kalorimetrede geçerlidir; eski örneklerde su sayacında da yazıyor ama hesaba girmiyor.
                var sharing = type != MeterType.Calorimeter ? SharingType.None : m.GetProperty("meterSharingType").GetProperty("code").GetString() switch
                {
                    "CalculateBasedOnTheBuildingAverage" => SharingType.BuildingAverage,
                    "CalculateBasedOnTheLowestValue" => SharingType.BuildingLowest,
                    "CalculateBasedOnTheHighestValueInTheBuilding" => SharingType.BuildingHighest,
                    _ => SharingType.None
                };
                return new MeterInput
                {
                    Id = Id(), FirstIndex = Index("firstIndex"), LastIndex = Index("lastIndex"), FirstReadingAt = now.AddDays(-30), LastReadingAt = now.AddHours(-3),
                    Type = type,
                    Sharing = sharing, IsExempt = m.GetProperty("isExempt").GetBoolean()
                };
            }).ToList()
        }).ToList();
        return (new BillingInput
        {
            Term = root.GetProperty("termType").GetString() == "WinterTerm" ? TermType.Winter : TermType.Summer, NowUtc = now, Flats = flats,
            Parameters = new BillingParameters
            {
                LowerCalorificValue = p.GetProperty("lowerCalorificValue").GetInt32(), WaterTemperature = p.GetProperty("waterTemperature").GetInt32(),
                GasUnitPrice = p.GetProperty("naturalGasUnitPrice").GetDecimal(), GasInvoiceAmount = p.GetProperty("naturalGasInvoiceAmount").GetDecimal(),
                WaterUnitPrice = p.GetProperty("waterUnitPrice").GetDecimal(), ServiceFee = p.GetProperty("serviceFee").GetDecimal(),
                ManipulationRate = p.GetProperty("manipulationRate").GetInt32(), SharedRate = p.GetProperty("sharedRate").GetInt32()
            }
        }, invoices.Select(i => i.GetProperty("totalAmount").GetDecimal()).ToArray());
    }
}
