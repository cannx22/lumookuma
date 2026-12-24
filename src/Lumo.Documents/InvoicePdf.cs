using Lumo.Billing;
using Lumo.Core.Properties;
using Lumo.Core.Terms;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Lumo.Documents;

public sealed record Issuer(string Name, string? Address, string? Phone, string? Website, byte[]? Logo);

public static class InvoicePdf
{
    private const double Mm = 72 / 25.4;
    private static readonly Col[] MeterCols = [new(2.1), new(1.2), new(1.5, Align.Right), new(1.5, Align.Right), new(1.7, Align.Right)];

    internal static string TermName(TermType t) => t switch { TermType.Winter => "Kış dönemi", TermType.Summer => "Yaz dönemi", _ => "Devir dönemi" };
    internal static string MeterName(MeterType t) => t switch { MeterType.Calorimeter => "Kalorimetre", MeterType.HotWater => "Sıcak su", MeterType.ColdWater => "Soğuk su", MeterType.Electric => "Elektrik", _ => "Isı pay ölçer" };
    internal static string Unit(MeterType t) => t switch { MeterType.Calorimeter or MeterType.Electric => "kWh", MeterType.HotWater or MeterType.ColdWater => "m³", _ => "" };
    internal static string FlatName(FlatType t, string number) => (t switch { FlatType.Shop => "Dükkan ", FlatType.Caretaker => "Kapıcı dairesi ", _ => "Daire " }) + number;
    internal static string BuildingName(TermDto t) => t.SiteName is null ? t.BuildingName : $"{t.SiteName}, {t.BuildingName}";
    private static string Masked(string number) => number.Length > 4 ? "***" + number[^4..] : number;

    private static byte[] Save(PdfDocument d)
    {
        // Hiç fatura yoksa bile geçerli bir dosya üretilir.
        if (d.PageCount == 0) d.AddPage();
        using var ms = new MemoryStream();
        d.Save(ms);
        return ms.ToArray();
    }

    private static PdfDocument New(string title)
    {
        EmbeddedFonts.Use();
        var d = new PdfDocument();
        d.Info.Title = title;
        return d;
    }

    private static XImage? Load(byte[]? logo)
    {
        if (logo is null) return null;
        // Bozuk veya desteklenmeyen logo faturayı engellemez.
        try { return XImage.FromStream(new MemoryStream(logo, 0, logo.Length, false, true)); }
        catch (Exception) { return null; }
    }

    /// <summary>Her daire için ayrı A5 sayfa.</summary>
    public static byte[] A5(IReadOnlyList<TermDto> terms, Issuer issuer)
    {
        var d = New("Faturalar");
        using var logo = Load(issuer.Logo);
        foreach (var t in terms)
            foreach (var i in t.Invoices) A5(d, t, i, issuer, logo);
        return Save(d);
    }

    private static void A5(PdfDocument d, TermDto t, InvoiceDto i, Issuer issuer, XImage? logo)
    {
        var f = new Flow(d, 148 * Mm, 210 * Mm, 8 * Mm);
        f.OnNewPage = () => { f.Paragraph($"{FlatName(i.FlatType, i.FlatNumber)}, {t.Name} (devam)", 8, true, Flow.Soft); f.Space(4); };
        var top = f.Y;
        var textLeft = f.Left;
        if (logo is not null) textLeft += f.Image(logo, f.Left, top, 78, 34) + 8;
        var w = f.Inner * 0.62 - (textLeft - f.Left);
        var h = f.Text(issuer.Name, textLeft, top, w, 9.5, true);
        h += f.Text(string.Join("\n", new[] { issuer.Address, issuer.Phone }.Where(x => !string.IsNullOrWhiteSpace(x))), textLeft, top + h, w, 7, color: Flow.Soft);
        var rx = f.Left + f.Inner * 0.62;
        var rh = f.Text("Isınma ve su gideri\npaylaşım bildirimi", rx, top, f.Inner * 0.38, 9.5, true, f.Accent, Align.Right);
        rh += f.Text(t.Name, rx, top + rh, f.Inner * 0.38, 7.5, color: Flow.Soft, align: Align.Right);
        f.MoveTo(top + Math.Max(Math.Max(h, rh), logo is null ? 0 : 36) + 6);

        // Kime ve ne kadar: faturanın en önemli kısmı.
        var box = f.Y;
        var half = f.Inner * 0.56;
        var lh = 7d;
        var leftText = new List<(string, double, bool, XColor)>
        {
            (BuildingName(t), 8, false, Flow.Soft), ($"{FlatName(i.FlatType, i.FlatNumber)}{(i.OccupantName is null ? "" : $", {i.OccupantName}")}", 11, true, Flow.Ink),
            ($"Abone no {i.SubscriberNo}, {Tr.Number(i.FloorArea, 1)} m²{(i.Phone is null ? "" : $", {i.Phone}")}", 7.5, false, Flow.Soft)
        };
        var measured = leftText.Sum(x => f.Wrap(x.Item1, Flow.Font(x.Item2, x.Item3), half - 14).Count * x.Item2 * 1.3) + 14;
        var boxHeight = Math.Max(measured, 50);
        f.G.DrawRoundedRectangle(new XSolidBrush(Flow.Fill), f.Left, box, f.Inner, boxHeight, 8, 8);
        foreach (var (text, size, bold, color) in leftText) lh += f.Text(text, f.Left + 8, box + lh, half - 14, size, bold, color);
        var ax = f.Left + half;
        var aw = f.Inner - half - 8;
        f.Text("Ödenecek tutar", ax, box + 6, aw, 7.5, color: Flow.Soft, align: Align.Right);
        f.Text(Tr.Money(i.Total), ax, box + 16, aw, 15, true, f.Accent, Align.Right);
        f.Text($"Son ödeme {Tr.Date(t.DueDate)}", ax, box + 36, aw, 8, true, align: Align.Right);
        f.MoveTo(box + boxHeight + 5);
        f.Paragraph($"Dönem {Tr.Date(t.StartsAt)} - {Tr.Date(t.EndsAt)}, {TermName(t.Type).ToLower(Tr.Culture)}. Fatura tarihi {Tr.Date(t.BillDate)}.", 7.5, color: Flow.Soft);
        f.Space(6);

        f.Row(MeterCols, ["Sayaç", "No", "İlk endeks", "Son endeks", "Tüketim"], 7.5, true, Flow.Fill);
        foreach (var m in i.Meters) f.Row(MeterCols, MeterCells(m), 7.5);
        if (i.Meters.Any(m => m.CarriedUsage > 0)) f.Paragraph("Bu dönemde değişen sayacın eski cihazdaki tüketimi de dahildir.", 6.5, color: Flow.Soft);
        f.Space(8);

        foreach (var g in i.Lines.GroupBy(x => x.Group))
        {
            var rows = g.ToList();
            f.Need(rows.Count * 13 + 14);
            f.Row([new(3), new(1.3, Align.Right)], [g.Key, rows.Count > 1 ? Tr.Money(rows.Sum(x => x.Amount)) : ""], 8, true, Flow.Fill, rule: false);
            foreach (var x in rows) f.Row([new(3), new(1.3, Align.Right)], [x.Label, Tr.Money(x.Amount)], 7.5);
            f.Space(3);
        }
        f.Row([new(3), new(1.5, Align.Right)], ["Toplam", Tr.Money(i.Total)], 9.5, true, f.Accent, XColors.White, 5, false);
        f.Space(8);

        if (i.Notes.Count > 0 || t.Description is not null || t.Reminder is not null)
        {
            foreach (var n in i.Notes) f.Paragraph("• " + n, 7);
            if (t.Description is not null) f.Paragraph(t.Description, 7);
            if (t.Reminder is not null) f.Paragraph(t.Reminder, 7, true);
            f.Space(6);
        }
        f.Paragraph("Dönem bilgileri", 7, true, Flow.Soft);
        var facts = string.Join(", ", Facts(t));
        f.Paragraph(char.ToUpper(facts[0], Tr.Culture) + facts[1..] + ".", 6.5, color: Flow.Soft);
        f.Close();
    }

    private static string[] MeterCells(InvoiceMeterDto m) =>
    [
        MeterName(m.Type) + (m.IsDefective ? " (okunamadı)" : "") + (m.IsExempt ? m.ExemptAmount > 0 ? $" (muaf, en çok {Tr.Money(m.ExemptAmount.Value)})" : " (muaf)" : ""), Masked(m.Number),
        $"{Tr.Number(m.FirstIndex)}\n{Tr.Date(m.FirstReadingAt)}", $"{Tr.Number(m.LastIndex)}\n{Tr.Date(m.LastReadingAt)}", $"{Tr.Number(m.Usage)} {Unit(m.Type)}"
    ];

    private static IEnumerable<string> Facts(TermDto t)
    {
        var (s, p) = (t.Summary, t.Parameters);
        yield return $"gaz faturası {Tr.Money(p.GasInvoiceAmount)}";
        if (t.WaterInvoiceAmount > 0) yield return $"su faturası {Tr.Money(t.WaterInvoiceAmount.Value)}";
        yield return $"gaz birim fiyatı {Tr.Money(t.GasUnitPrice)}/m³";
        yield return $"su birim fiyatı {Tr.Money(p.WaterUnitPrice)}/m³";
        yield return $"faturalanan alan {Tr.Number(s.InvoicedFloorArea, 1)} m²";
        if (t.Type == TermType.Winter)
        {
            yield return $"suyu ısıtma gideri {Tr.Money(s.WaterHeatingCost)}";
            yield return $"toplam ısınma tüketimi {Tr.Number(s.InvoicedGasUsage, 1)} kWh, ortalama {Tr.Number(s.AverageUsagePerM2, 2)} kWh/m²";
            yield return $"ısınma birim gideri {Tr.Money(s.HeatingUnitPrice)}/kWh, alan başına {Tr.Money(s.HeatingCostPerM2)}/m²";
            yield return $"ortak alan oranı %{p.SharedRate}, en az ısınma payı %{p.ManipulationRate}";
        }
        yield return $"sıcak su {Tr.Number(s.HotWaterUsage, 1)} m³, {p.WaterTemperature} °C";
        if (s.WaterHeatingCostPerM3 > 0) yield return $"suyu ısıtma birim gideri {Tr.Money(s.WaterHeatingCostPerM3)}/m³";
        yield return $"alt ısıl değer {Tr.Number(p.LowerCalorificValue)} kcal/m³";
    }

    /// <summary>80 mm termal yazıcı fişi. Her fişin boyu içeriği kadardır.</summary>
    public static byte[] Thermal(IReadOnlyList<TermDto> terms, Issuer issuer)
    {
        var d = New("Fişler");
        using var logo = Load(issuer.Logo);
        foreach (var t in terms)
            foreach (var i in t.Invoices)
            {
                // Önce ölçülür, sonra tam boyunda çizilir.
                double height;
                using (var probe = new PdfDocument()) height = Receipt(probe, t, i, issuer, logo, 14000);
                Receipt(d, t, i, issuer, logo, height + 6 * Mm);
            }
        return Save(d);
    }

    private static double Receipt(PdfDocument d, TermDto t, InvoiceDto i, Issuer issuer, XImage? logo, double height)
    {
        var f = new Flow(d, 80 * Mm, height, 4 * Mm);
        Col[] two = [new(2), new(1.2, Align.Right)];
        if (logo is not null)
        {
            var width = Math.Min(110, 40.0 * logo.PointWidth / logo.PointHeight);
            f.Image(logo, f.Left + (f.Inner - width) / 2, f.Y, 110, 40);
            f.Space(44);
        }
        f.Paragraph(issuer.Name, 10, true, align: Align.Center);
        f.Paragraph("Isınma ve su gideri paylaşım bildirimi", 8, align: Align.Center);
        f.Paragraph(t.Name, 8, align: Align.Center);
        Cut();
        f.Paragraph(BuildingName(t), 8.5);
        f.Paragraph($"{FlatName(i.FlatType, i.FlatNumber)}{(i.OccupantName is null ? "" : $", {i.OccupantName}")}", 10.5, true);
        f.Paragraph($"Abone no {i.SubscriberNo}", 8.5);
        f.Paragraph($"Dönem {Tr.Date(t.StartsAt)} - {Tr.Date(t.EndsAt)}", 8.5);
        Cut();
        f.Paragraph("Ödenecek tutar", 9, align: Align.Center);
        f.Paragraph(Tr.Money(i.Total), 17, true, align: Align.Center);
        f.Paragraph($"Son ödeme {Tr.Date(t.DueDate)}", 9, true, align: Align.Center);
        Cut();
        foreach (var m in i.Meters)
        {
            f.Row(two, [$"{MeterName(m.Type)} {Masked(m.Number)}{(m.IsDefective ? " (okunamadı)" : "")}", $"{Tr.Number(m.Usage)} {Unit(m.Type)}"], 8.5, true, pad: 0.5, rule: false);
            f.Paragraph($"{Tr.Number(m.FirstIndex)} → {Tr.Number(m.LastIndex)}  ({Tr.Date(m.LastReadingAt)})", 8);
            f.Space(2);
        }
        Cut();
        foreach (var g in i.Lines.GroupBy(x => x.Group))
        {
            f.Paragraph(g.Key, 8.5, true);
            foreach (var x in g) f.Row(two, [x.Label, Tr.Money(x.Amount)], 8.5, pad: 0.5, rule: false);
            f.Space(3);
        }
        Cut();
        f.Row(two, ["Toplam", Tr.Money(i.Total)], 10.5, true, pad: 0.5, rule: false);
        if (i.Notes.Count > 0 || t.Reminder is not null || t.Description is not null)
        {
            Cut();
            foreach (var n in i.Notes) f.Paragraph(n, 7.5);
            if (t.Description is not null) f.Paragraph(t.Description, 7.5);
            if (t.Reminder is not null) f.Paragraph(t.Reminder, 7.5, true);
        }
        f.Close();
        return f.Y;

        void Cut() { f.Space(5); f.Rule(0.7, true); f.Space(5); }
    }

    /// <summary>Panoya asılan bina tüketim listesi (A4 yatay). KVKK gereği ad yerine baş harfler yazılır.</summary>
    public static byte[] List(IReadOnlyList<TermDto> terms, Issuer issuer)
    {
        var d = New("Tüketim listesi");
        using var logo = Load(issuer.Logo);
        foreach (var t in terms)
        {
            var table = TermTable.Of(t, true);
            var cols = table.Columns.Select(c => new Col(c.Width, c.IsText ? Align.Left : Align.Right)).ToList();
            var f = new Flow(d, 297 * Mm, 210 * Mm, 9 * Mm);
            f.OnNewPage = Head;
            // Bayinin logosu ve adı sağ üstte; başlık satırlarının yanında durur.
            var (top, side) = (f.Y, f.Inner * 0.3);
            var logoWidth = logo is null ? 0 : Math.Min(90, 26.0 * logo.PointWidth / logo.PointHeight);
            if (logo is not null) f.Image(logo, f.Left + f.Inner - logoWidth, top, 90, 26);
            f.Text(issuer.Name, f.Left + f.Inner - side, top + 4, side - (logo is null ? 0 : logoWidth + 6), 9.5, true, align: Align.Right);
            f.Paragraph($"{BuildingName(t)} tüketim ve gider listesi", 13, true);
            f.Paragraph($"{t.Name}, {TermName(t.Type).ToLower(Tr.Culture)}, {Tr.Date(t.StartsAt)} - {Tr.Date(t.EndsAt)}. Son ödeme {Tr.Date(t.DueDate)}", 8, color: Flow.Soft);
            f.Space(6);
            Head();
            foreach (var row in table.Rows) f.Row(cols, row.Select(TermTable.Text).ToList(), 7);
            f.Row(cols, table.Totals.Select(TermTable.Text).ToList(), 7, true, Flow.Fill);
            f.Close();
            void Head() => f.Row(cols, table.Columns.Select(c => c.Title).ToList(), 6.8, true, Flow.Fill);
        }
        return Save(d);
    }
}
