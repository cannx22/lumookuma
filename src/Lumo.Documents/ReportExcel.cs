using ClosedXML.Excel;
using Lumo.Core.Metering;

namespace Lumo.Documents;

public static class ReportExcel
{
    public static byte[] Buildings(IReadOnlyList<BuildingReportRow> rows, DateOnly? from, DateOnly? to)
    {
        using var book = new XLWorkbook();
        var s = book.AddWorksheet("Binalar");
        s.Cell(1, 1).Value = "Bina raporu";
        s.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        s.Cell(2, 1).Value = $"Fatura tarihi: {(from is null ? "başlangıç" : Tr.Date(from))} - {(to is null ? "bugün" : Tr.Date(to))}, onaylı dönemler";
        string[] titles = ["Site", "Bina", "Dönem", "Gaz faturaları (TL)", "Kesilen fatura (TL)", "Isınma (kWh)", "Sıcak su (m³)", "Soğuk su (m³)"];
        for (var c = 0; c < titles.Length; c++) s.Cell(4, c + 1).Value = titles[c];
        TermExcel.Head(s.Range(4, 1, 4, titles.Length));
        var n = 5;
        foreach (var r in rows)
        {
            TermExcel.Text(s.Cell(n, 1), r.SiteName);
            TermExcel.Text(s.Cell(n, 2), r.BuildingName);
            Numbers(n++, r.Terms, r.GasInvoices, r.InvoiceTotal, r.Heating, r.HotWater, r.ColdWater);
        }
        s.Cell(n, 1).Value = "Toplam";
        Numbers(n, rows.Sum(x => x.Terms), rows.Sum(x => x.GasInvoices), rows.Sum(x => x.InvoiceTotal), rows.Sum(x => x.Heating), rows.Sum(x => x.HotWater), rows.Sum(x => x.ColdWater));
        s.Range(n, 1, n, titles.Length).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        s.SheetView.FreezeRows(4);
        s.Columns(1, titles.Length).AdjustToContents(4, n, 12, 40);
        return TermExcel.Save(book);

        void Numbers(int row, int terms, decimal gas, decimal total, params double[] usage)
        {
            s.Cell(row, 3).Value = terms;
            s.Cell(row, 4).Value = gas;
            s.Cell(row, 5).Value = total;
            s.Range(row, 4, row, 5).Style.NumberFormat.Format = "#,##0.00";
            for (var i = 0; i < usage.Length; i++) s.Cell(row, 6 + i).Value = usage[i];
            s.Range(row, 6, row, 8).Style.NumberFormat.Format = "#,##0.###";
        }
    }
}
