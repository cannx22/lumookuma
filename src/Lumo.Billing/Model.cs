namespace Lumo.Billing;

// Sayı tipleri (float alan, double tüketim, decimal para) bilerek eski sistemle aynıdır.
// Değiştirilirse sonuçlar kuruşun altında kayar ve eski/yeni karşılaştırması bozulur.

public enum TermType { Winter = 1, Summer = 2, Reset = 3 }

public enum GasPriceType
{
    /// <summary>Elle girilen birim fiyat kullanılır.</summary>
    Invoiced = 1,
    /// <summary>Birim fiyat = fatura tutarı / tahmini tüketim.</summary>
    Inferred = 2
}

public enum MeterType { Electric = 0, Calorimeter = 1, HotWater = 2, ColdWater = 3, HeatShare = 4 }

/// <summary>Okunamayan veya özel işlem gören kalorimetrenin nasıl faturalanacağı.</summary>
public enum SharingType { None = 1, BuildingAverage = 2, BuildingHighest = 3, BuildingLowest = 4 }

public enum ExtraCostSharing { Equal = 1, FloorArea = 2, Direct = 3 }

public sealed record BillingInput
{
    public required TermType Term { get; init; }
    public GasPriceType GasPriceType { get; init; } = GasPriceType.Invoiced;
    public required BillingParameters Parameters { get; init; }
    public required IReadOnlyList<FlatInput> Flats { get; init; }
    public IReadOnlyList<ExtraCostInput> ExtraCosts { get; init; } = [];
    /// <summary>Hesap anı. İki günden eski okuma "eksik okuma" sayılır.</summary>
    public required DateTime NowUtc { get; init; }
}

public sealed record BillingParameters
{
    /// <summary>Yakıtın alt ısıl değeri (kcal/m³).</summary>
    public int LowerCalorificValue { get; init; }
    /// <summary>Sıcak su sıcaklığı (°C).</summary>
    public int WaterTemperature { get; init; }
    public decimal GasUnitPrice { get; init; }
    public decimal GasInvoiceAmount { get; init; }
    public decimal WaterUnitPrice { get; init; }
    public decimal ServiceFee { get; init; }
    /// <summary>En az ısınma payı: bina ortalamasının yüzdesi (0-100).</summary>
    public int ManipulationRate { get; init; }
    /// <summary>Isınma giderinin alana göre ortak dağıtılan yüzdesi (0-100).</summary>
    public int SharedRate { get; init; }
}

public sealed record FlatInput
{
    public required Guid Id { get; init; }
    public required float FloorArea { get; init; }
    public bool IsIncludedInShared { get; init; } = true;
    public bool IsServiceFeeExempt { get; init; }
    public IReadOnlyList<MeterInput> Meters { get; init; } = [];
}

public sealed record MeterInput
{
    public required Guid Id { get; init; }
    public required MeterType Type { get; init; }
    public double? FirstIndex { get; init; }
    public double? LastIndex { get; init; }
    public DateTime? FirstReadingAt { get; init; }
    public DateTime? LastReadingAt { get; init; }
    public bool IsDefective { get; init; }
    public SharingType Sharing { get; init; } = SharingType.None;
    /// <summary>Sayaca özel en az ısınma payı yüzdesi (0-100). Boşsa binanınki geçerlidir.</summary>
    public int? ManipulationRate { get; init; }
    public bool IsExempt { get; init; }
    /// <summary>Muafiyet üst sınırı. Boş veya 0 ise tam muafiyet.</summary>
    public decimal? ExemptAmount { get; init; }

    public bool IsValid => FirstIndex is { } f && LastIndex is { } l && l - f >= 0d;
    public double UsageOr(double fallback) => IsValid ? LastIndex!.Value - FirstIndex!.Value : fallback;
}

public sealed record ExtraCostInput
{
    public required Guid Id { get; init; }
    public required decimal Amount { get; init; }
    public required ExtraCostSharing Sharing { get; init; }
    public required IReadOnlyList<Guid> FlatIds { get; init; }
}

public sealed record BillingResult
{
    public required BillingSummary Summary { get; init; }
    /// <summary>Hesapta kullanılan gaz birim fiyatı ("Hesaplanan" türünde sonuçtan çıkar).</summary>
    public required decimal GasUnitPrice { get; init; }
    /// <summary>Yalnızca bu döneme giren sayacı olan daireler. Devir döneminde boştur.</summary>
    public required IReadOnlyList<Invoice> Invoices { get; init; }
    /// <summary>Sayacı olmayan dairelere düştüğü için hiçbir faturaya yansımayan ek gider. Ekranda uyarılmalıdır.</summary>
    public decimal UninvoicedExtraCosts { get; init; }
    /// <summary>Üstlenecek daire bulunamadığı için dağıtılamayan muafiyet tutarı. Ekranda uyarılmalıdır.</summary>
    public decimal UndistributedExemptions { get; init; }
}

/// <summary>
/// Alan anlamları döneme göre değişir (eski sistemle aynı): yazın <see cref="WaterHeatingCost"/> gaz faturasının tamamı,
/// <see cref="HeatingCost"/> ise suyu ısıtmanın hesaplanan maliyetidir.
/// </summary>
public sealed record BillingSummary
{
    public decimal WaterHeatingCost { get; init; }
    public decimal WaterHeatingCostPerM3 { get; init; }
    public decimal HeatingCost { get; init; }
    public decimal HeatingCostPerM2 { get; init; }
    public decimal HeatingUnitPrice { get; init; }
    public decimal SharedGasCost { get; init; }
    public decimal SharedWaterCostPerM2 { get; init; }
    public double HotWaterUsage { get; init; }
    public decimal HotWaterCityCost { get; init; }
    public double AverageUsagePerM2 { get; init; }
    public double InvoicedGasUsage { get; init; }
    public float InvoicedFloorArea { get; init; }
}

public sealed record Invoice
{
    public required Guid FlatId { get; init; }
    public decimal Total { get; init; }
    public double MinimumGasUsage { get; init; }
    public double GasUsage { get; init; }
    public decimal GasCost { get; init; }
    /// <summary>Sayaç okumasıyla faturalanan tüketim arasındaki fark. Bina değerine göre faturalanan sayaçta eksi olabilir.</summary>
    public double GasAdjustment { get; init; }
    public decimal GasAdjustmentCost { get; init; }
    public decimal SharedGasCost { get; init; }
    public double HotWaterUsage { get; init; }
    public decimal HotWaterCityCost { get; init; }
    public decimal HotWaterHeatingCost { get; init; }
    public decimal SharedHotWaterCost { get; init; }
    public double ColdWaterUsage { get; init; }
    public decimal ColdWaterCost { get; init; }
    public decimal ServiceFee { get; init; }
    /// <summary>Bu daireden düşülen muafiyet.</summary>
    public decimal ExemptDiscount { get; init; }
    /// <summary>Başka dairelerin muafiyetinden bu daireye düşen pay.</summary>
    public decimal ExemptShare { get; init; }
    public decimal ExtraCostsTotal { get; init; }
    public IReadOnlyList<InvoiceExtraCost> ExtraCosts { get; init; } = [];
    public IReadOnlyList<InvoiceNote> Notes { get; init; } = [];
}

public sealed record InvoiceExtraCost(Guid ExtraCostId, decimal Amount);

public enum NoteCode
{
    HotWaterDefective, ColdWaterDefective, BilledByBuildingAverage, BilledByBuildingLowest, BilledByBuildingHighest,
    BilledByMinimumHeating, CanIncreaseThermostat, EfficientHeating, HighHeatingUsage
}

/// <param name="Rate">Bina ortalamasına göre yüzde (yalnızca verimlilik notlarında).</param>
public sealed record InvoiceNote(NoteCode Code, double? Rate = null);

/// <summary>Dönemin hesaplanmasını engelleyen, kullanıcının düzeltebileceği durum.</summary>
public sealed class BillingException(string code, string message, IReadOnlyList<Guid>? meterIds = null) : Exception(message)
{
    public string Code { get; } = code;
    public IReadOnlyList<Guid> MeterIds { get; } = meterIds ?? [];
}
