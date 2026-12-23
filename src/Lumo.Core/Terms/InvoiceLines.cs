using Lumo.Billing;

namespace Lumo.Core.Terms;

public sealed record InvoiceLine(string Group, string Label, decimal Amount);

public static class InvoiceLines
{
    public const string Heating = "Isınma", HotWater = "Sıcak su", ColdWater = "Soğuk su", Other = "Diğer giderler";

    /// <summary>
    /// Faturanın kalemleri; toplamları her zaman faturanın toplamını verir. Tutar sınırlı muafiyette hesap, kalemleri zaten indirimli yazar.
    /// Bu yüzden muafiyet satırı indirimin tamamı değil, kalemlerden düşülmemiş kısmıdır.
    /// </summary>
    public static IReadOnlyList<InvoiceLine> Of(Invoice i, TermType term, IReadOnlyList<TermExtraCost> costs)
    {
        var lines = new List<InvoiceLine>();
        void Add(string group, string label, decimal amount, bool always = false) { if (always || amount != 0) lines.Add(new(group, label, amount)); }
        if (term == TermType.Winter)
        {
            Add(Heating, "Kendi tüketiminiz", i.GasCost, true);
            Add(Heating, i.GasAdjustmentCost < 0 ? "Bina değerine göre düzeltme" : "En az ısınma payı farkı", i.GasAdjustmentCost);
            Add(Heating, "Ortak alan payı", i.SharedGasCost, true);
        }
        Add(HotWater, "Şebeke suyu", i.HotWaterCityCost);
        Add(HotWater, "Suyun ısıtılması", i.HotWaterHeatingCost);
        Add(HotWater, "Ortak kayıp payı", i.SharedHotWaterCost);
        Add(ColdWater, "Şebeke suyu", i.ColdWaterCost);
        Add(Other, "Hizmet bedeli", i.ServiceFee);
        foreach (var x in i.ExtraCosts) Add(Other, costs.FirstOrDefault(c => c.Id == x.ExtraCostId)?.Description ?? "Ek gider", x.Amount);
        Add(Other, "Muaf dairelerden düşen pay", i.ExemptShare);
        var rest = i.Total - lines.Sum(x => x.Amount);
        if (Math.Abs(rest) >= 0.005m) Add(Other, rest < 0 ? "Muafiyet indirimi" : "Sıfırın altına düşen tutar", rest);
        return lines;
    }
}
