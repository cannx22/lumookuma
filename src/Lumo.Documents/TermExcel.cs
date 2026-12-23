using ClosedXML.Excel;
using Lumo.Core.Terms;

namespace Lumo.Documents;

public static class TermExcel
{
    /// <summary>Her bina ayrı sayfada, faturaların daire daire dökümü.</summary>
    public static byte[] List(IReadOnlyList<TermDto> terms)
    {
        using var book = new XLWorkbook();
        foreach (var t in terms)
        {
            var sheet = book.AddWorksheet(SheetName(book, t.BuildingName));
            var table = TermTable.Of(t, false);
            var n = table.Columns.Count;
            sheet.Cell(1, 1).Value = $"{InvoicePdf.BuildingName(t)} tüketim ve gider listesi";
            sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
            sheet.Cell(2, 1).Value = $"{t.Name}, {InvoicePdf.TermName(t.Type)}, {Tr.Date(t.StartsAt)} - {Tr.Date(t.EndsAt)}, son ödeme {Tr.Date(t.DueDate)}";
            for (var c = 0; c < n; c++) sheet.Cell(4, c + 1).Value = table.Columns[c].Title;
            Head(sheet.Range(4, 1, 4, n));
            var row = 5;
            foreach (var r in table.Rows) Write(sheet, row++, r);
            Write(sheet, row, table.Totals);
            sheet.Range(row, 1, row, n).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
            sheet.SheetView.FreezeRows(4);
            sheet.Columns(1, n).AdjustToContents(4, row, 10, 40);
            sheet.PageSetup.SetPageOrientation(XLPageOrientation.Landscape).FitToPages(1, 0);
        }
        return Save(book);
    }

    internal static void Head(IXLRange range) => range.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#046B62")).Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Center);

    private static void Write(IXLWorksheet sheet, int row, IReadOnlyList<object?> values)
    {
        for (var c = 0; c < values.Count; c++)
        {
            var cell = sheet.Cell(row, c + 1);
            if (values[c] is decimal m) { cell.Value = m; cell.Style.NumberFormat.Format = "#,##0.00"; }
            else if (values[c] is double d) { cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.###"; }
            else Text(cell, values[c]?.ToString());
        }
    }

    /// <summary>Kullanıcının yazdığı metin Excel'de asla formül olarak çalışmaz.</summary>
    internal static void Text(IXLCell cell, string? value)
    {
        cell.Style.NumberFormat.Format = "@";
        cell.SetValue(value ?? "");
        if (value is { Length: > 0 } && value[0] is '=' or '+' or '-' or '@') cell.Style.IncludeQuotePrefix = true;
    }

    internal static string SheetName(XLWorkbook book, string name)
    {
        var clean = new string(name.Where(c => !@"[]:*?/\".Contains(c)).ToArray()).Trim(' ', '\'');
        clean = clean.Length == 0 ? "Bina" : clean[..Math.Min(clean.Length, 27)];
        var unique = clean;
        for (var i = 2; book.Worksheets.Any(x => string.Equals(x.Name, unique, StringComparison.OrdinalIgnoreCase)); i++) unique = $"{clean} {i}";
        return unique;
    }

    internal static byte[] Save(XLWorkbook book)
    {
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return ms.ToArray();
    }
}
