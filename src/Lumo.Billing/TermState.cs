namespace Lumo.Billing;

internal readonly record struct FlatMeter(FlatState Flat, MeterInput Meter);

internal static class MeterMath
{
    // Toplamlar float üzerinden alınır (LINQ içeride double toplayıp float'a yuvarlar); eski sistemle aynı.
    public static float FloorArea(this IEnumerable<FlatMeter> meters) => meters.Select(x => x.Flat).Distinct().Sum(x => x.Input.FloorArea);

    public static float SharedFloorArea(this IEnumerable<FlatMeter> meters) =>
        meters.Select(x => x.Flat).Distinct().Where(x => x.Input.IsIncludedInShared).Sum(x => x.Input.FloorArea);

    public static double AverageUsagePerM2(this IEnumerable<FlatMeter> meters)
    {
        var all = meters.ToList();
        var valid = all.Where(x => x.Meter.IsValid).ToList();
        if (valid.Count == 0) return 0;
        var usage = valid.Sum(x => x.Meter.UsageOr(0));
        var area = valid.FloorArea();
        if (area == 0 && valid.Count == all.Count) return 0; // ortalamaya ihtiyaç yok
        if (area == 0) throw new BillingException("no_floor_area", "Sayacı okunan dairelerin alanı sıfır. Daire alanlarını girin.");
        return usage / area;
    }
}

internal sealed class TermState
{
    public BillingInput Input { get; }
    public IReadOnlyList<FlatState> Flats { get; }
    /// <summary>Bu dönem türüne giren sayaçlar; daire sırasıyla.</summary>
    public IReadOnlyList<FlatMeter> Meters { get; }

    public TermState(BillingInput input)
    {
        Input = input;
        var types = BillingEngine.MeterTypes(input.Term);
        Flats = input.Flats.Select(f => new FlatState(this, f, f.Meters.Where(m => types.Contains(m.Type)).ToList())).ToList();
        Meters = Flats.SelectMany(f => f.Meters.Select(m => new FlatMeter(f, m))).ToList();
    }

    public List<FlatMeter> Of(MeterType type) => Meters.Where(x => x.Meter.Type == type).ToList();

    public void CheckReadings()
    {
        if (Meters.Count == 0) throw new BillingException("no_meters", "Binada bu dönem türüne uygun sayaç yok.");
        var missing = Meters.Where(x => BillingEngine.IsMissing(x.Meter, Input.NowUtc)).Select(x => x.Meter.Id).ToList();
        if ((double)missing.Count / Meters.Count * 100d >= BillingEngine.MaxMissingReadingPercent)
            throw new BillingException("too_many_missing_readings", $"{Meters.Count} sayacın {missing.Count} tanesinde güncel okuma yok. Önce sayaçları okuyun.", missing);
    }

    /// <summary>Muaf dairelerden düşülen tutarı, aynı gidere katılan diğer dairelere alanlarına göre dağıtır.</summary>
    public decimal DistributeExemptions()
    {
        var undistributed = 0m;
        foreach (var key in Flats.SelectMany(x => x.Exemptions.Keys).Distinct().ToList())
        {
            var area = 0d;
            var total = 0m;
            foreach (var f in Flats)
            {
                if (f.TakesShareOf(key)) area += f.FloorArea;
                total += f.Exemptions.GetValueOrDefault(key);
            }
            if (area == 0)
            {
                undistributed += total;
                continue;
            }
            foreach (var f in Flats.Where(f => f.TakesShareOf(key)))
            {
                var share = total / (decimal)area * (decimal)f.FloorArea;
                f.ExemptShare += share;
                f.Total += share;
            }
        }
        return undistributed;
    }

    public BillingResult Complete(BillingSummary summary, decimal gasUnitPrice)
    {
        var undistributed = DistributeExemptions();
        return new BillingResult
        {
            Summary = summary,
            GasUnitPrice = gasUnitPrice,
            Invoices = Flats.Where(f => f.HasMeters).Select(f => f.ToInvoice()).ToList(),
            UninvoicedExtraCosts = Flats.Where(f => !f.HasMeters).Sum(f => f.ExtraCosts.Sum(x => x.Amount)),
            UndistributedExemptions = undistributed
        };
    }
}

/// <summary>Muafiyetler gider kalemine göre ayrı dağıtılır.</summary>
internal enum ExemptionKey { Calorimeter, HotWater, ColdWater, ServiceFee }

internal sealed class FlatState(TermState term, FlatInput input, IReadOnlyList<MeterInput> meters)
{
    public FlatInput Input { get; } = input;
    public IReadOnlyList<MeterInput> Meters { get; } = meters;
    public bool HasMeters { get; } = meters.Count > 0;
    public double FloorArea { get; } = input.FloorArea;
    public Dictionary<ExemptionKey, decimal> Exemptions { get; } = [];
    public List<InvoiceExtraCost> ExtraCosts { get; } = [];
    private readonly List<InvoiceNote> _notes = [];

    public double GasUsage, GasAdjustment, HotWaterUsage, ColdWaterUsage, MinimumGasUsage;
    public decimal Total, GasCost, GasAdjustmentCost, SharedGasCost, HotWaterCityCost, HotWaterHeatingCost, SharedHotWaterCost, ColdWaterCost;
    public decimal ServiceFee, ExemptDiscount, ExemptShare, ExtraCostsTotal;

    private BillingParameters Parameters => term.Input.Parameters;

    public bool Has(MeterType type) => Meters.Any(m => m.Type == type);

    /// <summary>Aynı not bir faturada bir kez görünür.</summary>
    public void Note(NoteCode code, double? rate = null)
    {
        if (_notes.All(x => x.Code != code)) _notes.Add(new(code, rate));
    }

    public void Deduct(ExemptionKey key, decimal amount)
    {
        if (amount == 0) return;
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Exemptions[key] = Exemptions.GetValueOrDefault(key) + amount;
        ExemptDiscount += amount;
        Total -= amount;
    }

    /// <summary>Muafiyet alan daire, aynı kalemde başkalarının muafiyetini üstlenmez.</summary>
    public bool TakesShareOf(ExemptionKey key) =>
        Input.IsIncludedInShared
        && !Exemptions.ContainsKey(key)
        && key switch
        {
            ExemptionKey.ServiceFee => !Input.IsServiceFeeExempt,
            ExemptionKey.Calorimeter => Meters.Any(m => m.Type == MeterType.Calorimeter && !m.IsExempt),
            ExemptionKey.HotWater => Meters.Any(m => m.Type == MeterType.HotWater && !m.IsExempt),
            _ => Meters.Any(m => m.Type == MeterType.ColdWater && !m.IsExempt)
        };

    /// <summary>Dönemin ana kalemi (kışın ısınma, yazın sıcak su) için geçerli muafiyet: yok, tam veya tutarla sınırlı.</summary>
    public (bool Any, bool Full, decimal Limit) MainExemption(MeterType type)
    {
        var exempt = Meters.Where(m => m is { IsValid: true, IsExempt: true } && m.Type == type).ToList();
        return (exempt.Count > 0, exempt.Any(m => m.ExemptAmount is null or 0m), exempt.Sum(m => m.ExemptAmount ?? 0m));
    }

    /// <summary>Ana kalem dışındaki su muafiyetleri: soğuk su her dönemde, sıcak su yalnızca kışın burada düşülür.</summary>
    public void ApplyWaterExemptions(decimal waterHeatingCostPerM3)
    {
        foreach (var m in Meters.Where(m => m is { IsValid: true, IsExempt: true }))
        {
            var usage = (decimal)m.UsageOr(0);
            var (key, amount) = m.Type switch
            {
                MeterType.HotWater when term.Input.Term == TermType.Winter => (ExemptionKey.HotWater, waterHeatingCostPerM3 * usage + Parameters.WaterUnitPrice * usage),
                MeterType.ColdWater => (ExemptionKey.ColdWater, Parameters.WaterUnitPrice * usage),
                _ => (default, 0m)
            };
            if (m.ExemptAmount is > 0) amount = Math.Min(amount, m.ExemptAmount.Value);
            Deduct(key, amount);
        }
    }

    public void AddServiceFee()
    {
        ServiceFee = HasMeters ? Parameters.ServiceFee : 0m;
        Total += ServiceFee;
        if (Input.IsServiceFeeExempt && ServiceFee > 0) Deduct(ExemptionKey.ServiceFee, ServiceFee);
    }

    public void AddExtraCosts()
    {
        foreach (var cost in term.Input.ExtraCosts.Where(x => x.FlatIds.Contains(Input.Id)))
        {
            var flats = term.Input.Flats.Where(f => cost.FlatIds.Contains(f.Id)).ToList();
            ExtraCosts.Add(new(cost.Id, cost.Sharing switch
            {
                ExtraCostSharing.Direct => cost.Amount,
                ExtraCostSharing.Equal => cost.Amount / flats.Count,
                ExtraCostSharing.FloorArea when flats.Sum(f => f.FloorArea) is var total and > 0 => cost.Amount * ((decimal)Input.FloorArea / (decimal)total),
                ExtraCostSharing.FloorArea => throw new BillingException("no_floor_area", "Alana göre dağıtılan ek giderde seçili dairelerin alanı sıfır."),
                _ => throw new ArgumentOutOfRangeException(nameof(cost), cost.Sharing, null)
            }));
        }
        ExtraCostsTotal = ExtraCosts.Sum(x => x.Amount);
        Total += ExtraCostsTotal;
    }

    public Invoice ToInvoice() => new()
    {
        FlatId = Input.Id, Total = Math.Max(Total, 0m), MinimumGasUsage = MinimumGasUsage, GasUsage = GasUsage, GasCost = GasCost,
        GasAdjustment = GasAdjustment, GasAdjustmentCost = GasAdjustmentCost, SharedGasCost = SharedGasCost, HotWaterUsage = HotWaterUsage,
        HotWaterCityCost = HotWaterCityCost, HotWaterHeatingCost = HotWaterHeatingCost, SharedHotWaterCost = SharedHotWaterCost,
        ColdWaterUsage = ColdWaterUsage, ColdWaterCost = ColdWaterCost, ServiceFee = ServiceFee, ExemptDiscount = ExemptDiscount,
        ExemptShare = ExemptShare, ExtraCostsTotal = ExtraCostsTotal, ExtraCosts = ExtraCosts, Notes = _notes
    };
}
