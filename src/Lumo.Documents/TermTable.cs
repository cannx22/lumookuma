using Lumo.Billing;
using Lumo.Core.Terms;

namespace Lumo.Documents;

internal sealed record TableColumn(string Title, double Width, bool IsText = false);

/// <summary>Dönemin daire daire dökümü. PDF ve Excel listesi aynı tablodan üretilir. Yalnızca dolu olan sütunlar görünür.</summary>
internal sealed record TermTable(IReadOnlyList<TableColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<object?> Totals)
{
    public static string Text(object? v) => v switch { null => "", decimal m => m.ToString("N2", Tr.Culture), double x => Tr.Number(x, 2), _ => v.ToString()! };

    public static string Initials(string? name) =>
        string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x[..1].ToUpper(Tr.Culture) + "***"));

    public static TermTable Of(TermDto t, bool hideNames)
    {
        var all = t.Invoices;
        var columns = new List<(TableColumn Column, Func<InvoiceDto, object?> Value)>
        {
            (new("Daire", 1, true), i => InvoicePdf.FlatName(i.FlatType, i.FlatNumber)), (new("Ad soyad", 1.6, true), i => hideNames ? Initials(i.OccupantName) : i.OccupantName), (new("Alan (m²)", .8), i => Math.Round((double)i.FloorArea, 2))
        };
        double Usage(InvoiceDto i, MeterType type) => i.Meters.Where(m => m.Type == type).Sum(m => m.Usage);
        void Money(string title, Func<Invoice, decimal> value) { if (all.Any(i => value(i.Detail) != 0)) columns.Add((new(title, 1.1), i => value(i.Detail))); }
        void Meter(string title, MeterType type) { if (all.Any(i => i.Meters.Any(m => m.Type == type))) columns.Add((new(title, .9), i => Usage(i, type))); }
        Meter("Isınma (kWh)", MeterType.Calorimeter);
        Money("Isınma, kendi tüketimi", x => x.GasCost);
        Money("Isınma, pay farkı", x => x.GasAdjustmentCost);
        Money("Isınma, ortak alan", x => x.SharedGasCost);
        Meter("Sıcak su (m³)", MeterType.HotWater);
        Money("Sıcak su, şebeke", x => x.HotWaterCityCost);
        Money("Sıcak su, ısıtma", x => x.HotWaterHeatingCost);
        Money("Sıcak su, ortak kayıp", x => x.SharedHotWaterCost);
        Meter("Soğuk su (m³)", MeterType.ColdWater);
        Money("Soğuk su", x => x.ColdWaterCost);
        Money("Hizmet bedeli", x => x.ServiceFee);
        Money("Bina giderleri", x => x.ExtraCostsTotal);
        Money("Muaf payı", x => x.ExemptShare);
        // Faturadaki muafiyet satırıyla aynı değer: kalemler yan yana toplandığında toplam tutar.
        decimal Rest(InvoiceDto i) => i.Lines.Where(x => x.Label is "Muafiyet indirimi" or "Sıfırın altına düşen tutar").Sum(x => x.Amount);
        if (all.Any(i => Rest(i) != 0)) columns.Add((new("Muafiyet", 1), i => Rest(i)));
        columns.Add((new("Toplam (TL)", 1.2), i => i.Total));
        var rows = all.Select(i => (IReadOnlyList<object?>)columns.Select(c => c.Value(i)).ToList()).ToList();
        var totals = columns.Select((c, n) => n == 0 ? "Toplam" : c.Column.IsText ? null : rows.Select(r => r[n]).ToList() is var v && v.Any(x => x is decimal) ? v.Sum(x => (decimal)x!) : (object?)v.Sum(x => (double)x!)).ToList();
        return new(columns.Select(x => x.Column).ToList(), rows, totals);
    }
}
