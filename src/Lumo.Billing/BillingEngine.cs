namespace Lumo.Billing;

/// <summary>
/// Dönem hesabının tek girişi. Yan etkisizdir: aynı girdi her zaman aynı sonucu verir.
/// Aritmetik işlem sırası eski sistemle aynıdır; "sadeleştirme" yapmadan önce karşılaştırma testlerini çalıştırın.
/// </summary>
public static class BillingEngine
{
    /// <summary>Okuması eksik sayaç oranı bu yüzdeye ulaşırsa dönem oluşturulmaz.</summary>
    public const double MaxMissingReadingPercent = 30d;

    public static BillingResult Calculate(BillingInput input)
    {
        if (input.Term == TermType.Reset) return ResetTerm.Calculate(input);

        var p = input.Parameters;
        if (p.LowerCalorificValue <= 0) throw new BillingException("invalid_calorific_value", "Alt ısıl değer sıfırdan büyük olmalıdır.");
        if (p.ManipulationRate is < 0 or > 100 || p.SharedRate is < 0 or > 100
            || input.Flats.SelectMany(f => f.Meters).Any(m => m.ManipulationRate is < 0 or > 100))
            throw new BillingException("invalid_rate", "Oranlar 0 ile 100 arasında olmalıdır.");
        return input.Term switch
        {
            TermType.Winter => WinterTerm.Calculate(input),
            TermType.Summer => SummerTerm.Calculate(input),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input.Term, null)
        };
    }

    /// <summary>Hesaptan önce kullanıcıya gösterilebilecek, okuması eksik sayaçlar.</summary>
    public static IReadOnlyList<MeterInput> MissingReadings(BillingInput input) =>
        input.Flats.SelectMany(f => f.Meters).Where(m => MeterTypes(input.Term).Contains(m.Type) && IsMissing(m, input.NowUtc)).ToList();

    /// <summary>Dönem türüne giren sayaçlar. Yazın kalorimetre hesaba girmez, endeksi kış dönemine kalır.</summary>
    public static IReadOnlyList<MeterType> MeterTypes(TermType term) => term switch
    {
        TermType.Winter => (MeterType[])[MeterType.Calorimeter, MeterType.HotWater, MeterType.ColdWater],
        TermType.Summer => [MeterType.HotWater, MeterType.ColdWater],
        _ => Enum.GetValues<MeterType>()
    };

    internal static bool IsMissing(MeterInput m, DateTime now) =>
        m.Sharing == SharingType.None
        && (m.IsDefective || m.FirstIndex == null || m.LastIndex == null || m.FirstReadingAt == null || m.LastReadingAt == null
            || now.AddDays(-2) > m.LastReadingAt);

    /// <summary>Suyu ısıtmak için gereken yakıt: By = 1,20 × litre × (tw − 10) / alt ısıl değer. Şebeke suyu 10 °C kabul edilir.</summary>
    internal static double WaterHeatingGas(BillingParameters p, decimal hotWaterM3) =>
        (double)(1.20m * (hotWaterM3 * 1000m) * (p.WaterTemperature - 10)) / p.LowerCalorificValue;

    internal static decimal GasUnitPrice(BillingInput input, double estimatedUsage)
    {
        if (input.GasPriceType == GasPriceType.Invoiced) return input.Parameters.GasUnitPrice;
        if ((decimal)estimatedUsage == 0m) throw new BillingException("no_usage", "Tüketim olmadığı için gaz birim fiyatı hesaplanamıyor. Birim fiyatı elle girin.");
        return input.Parameters.GasInvoiceAmount / (decimal)estimatedUsage;
    }

    /// <summary>Alana bölünecek tutar varsa ama alan yoksa sıfıra bölmek yerine nedenini söyler.</summary>
    internal static decimal PerArea(decimal amount, float area) =>
        area > 0 ? amount / (decimal)area
        : amount == 0m ? 0m
        : throw new BillingException("no_shared_area", "Ortak gideri üstlenecek daire yok. En az bir sayaçlı daireyi ortak gidere dahil edin.");
}

/// <summary>Devir dönemi: fatura çıkarmaz, yalnızca endeksleri yeni döneme devretmek için tüketim özeti alır.</summary>
internal static class ResetTerm
{
    public static BillingResult Calculate(BillingInput input)
    {
        var state = new TermState(input);
        foreach (var (flat, meter) in state.Meters)
        {
            var usage = meter.UsageOr(0);
            if (meter.Type == MeterType.HotWater) flat.HotWaterUsage += usage;
            else if (meter.Type == MeterType.ColdWater) flat.ColdWaterUsage += usage;
            else if (meter.Type == MeterType.Calorimeter) flat.GasUsage += usage;
        }
        var gas = state.Flats.Sum(x => x.GasUsage);
        var area = state.Meters.FloorArea();
        return new BillingResult
        {
            GasUnitPrice = input.Parameters.GasUnitPrice,
            Invoices = [],
            Summary = new BillingSummary
            {
                InvoicedGasUsage = gas, InvoicedFloorArea = area, AverageUsagePerM2 = area > 0 ? gas / area : 0,
                HotWaterUsage = state.Flats.Sum(x => x.HotWaterUsage)
            }
        };
    }
}
