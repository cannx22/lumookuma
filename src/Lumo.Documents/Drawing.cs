using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Lumo.Documents;

internal sealed class EmbeddedFonts : IFontResolver
{
    public static void Use() { if (GlobalFontSettings.FontResolver is null) GlobalFontSettings.FontResolver = new EmbeddedFonts(); }
    public FontResolverInfo ResolveTypeface(string family, bool bold, bool italic) => new(bold ? "Inter-SemiBold" : "Inter-Regular");
    public byte[] GetFont(string face)
    {
        using var s = typeof(EmbeddedFonts).Assembly.GetManifestResourceStream($"Lumo.Documents.Fonts.{face}.ttf")!;
        var data = new byte[s.Length];
        s.ReadExactly(data);
        return data;
    }
}

internal static class Tr
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    public static string Money(decimal v) => v.ToString("N2", Culture) + " TL";
    public static string Number(double? v, int digits = 3) => v is { } x ? x.ToString("#,##0." + new string('#', digits), Culture) : "-";
    public static string Date(DateTime? utc) => utc is { } d ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), Istanbul).ToString("dd.MM.yyyy", Culture) : "-";
    public static DateTime? Local(DateTime? utc) => utc is { } d ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), Istanbul) : null;
    public static DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Istanbul);
    public static string Date(DateOnly? d) => d?.ToString("dd.MM.yyyy", Culture) ?? "-";
}

internal enum Align { Left, Right, Center }
/// <param name="Width">Kullanılabilir genişliğin payı.</param>
internal sealed record Col(double Width, Align Align = Align.Left);

/// <summary>Yukarıdan aşağı akan basit sayfa düzeni. Yer bitince aynı boyda yeni sayfa açar.</summary>
internal sealed class Flow
{
    private readonly PdfDocument _document;
    private readonly double _width, _height, _margin;
    private XGraphics? _g;
    public double Y { get; private set; }
    public double Left => _margin;
    public double Inner => _width - 2 * _margin;
    public XColor Accent { get; } = XColor.FromArgb(4, 107, 98);
    public static readonly XColor Ink = XColor.FromArgb(22, 28, 28), Soft = XColor.FromArgb(96, 108, 108), Line = XColor.FromArgb(208, 216, 215), Fill = XColor.FromArgb(240, 245, 244);
    public Action? OnNewPage { get; set; }

    public Flow(PdfDocument document, double width, double height, double margin)
    {
        (_document, _width, _height, _margin) = (document, width, height, margin);
        AddPage();
    }

    public XGraphics G => _g!;

    private void AddPage()
    {
        _g?.Dispose();
        var page = _document.AddPage();
        (page.Width, page.Height) = (XUnit.FromPoint(_width), XUnit.FromPoint(_height));
        _g = XGraphics.FromPdfPage(page);
        Y = _margin;
    }

    public void Need(double height)
    {
        if (Y + height <= _height - _margin) return;
        AddPage();
        OnNewPage?.Invoke();
    }

    public void Close() => _g?.Dispose();
    public void Space(double h) => Y += h;
    public void MoveTo(double y) => Y = y;
    public static XFont Font(double size, bool bold = false) => new("Inter", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    public List<string> Wrap(string text, XFont font, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = "";
            foreach (var raw in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var word = raw;
                while (true)
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (G.MeasureString(candidate, font).Width <= width) { line = candidate; break; }
                    if (line.Length > 0) { lines.Add(line); line = ""; continue; }
                    // Satıra sığmayan tek kelime harften bölünür.
                    var n = word.Length - 1;
                    while (n > 1 && G.MeasureString(word[..n], font).Width > width) n--;
                    if (n < 1) { line = word; break; }
                    lines.Add(word[..n]);
                    word = word[n..];
                }
            }
            lines.Add(line);
        }
        return lines;
    }

    public double Text(string text, double x, double y, double width, double size, bool bold = false, XColor? color = null, Align align = Align.Left)
    {
        var font = Font(size, bold);
        var step = size * 1.3;
        var lines = Wrap(text, font, width);
        for (var i = 0; i < lines.Count; i++)
            G.DrawString(lines[i], font, new XSolidBrush(color ?? Ink), new XRect(x, y + i * step, width, step),
                align switch { Align.Right => XStringFormats.CenterRight, Align.Center => XStringFormats.Center, _ => XStringFormats.CenterLeft });
        return lines.Count * step;
    }

    public void Paragraph(string text, double size, bool bold = false, XColor? color = null, Align align = Align.Left)
    {
        var h = Wrap(text, Font(size, bold), Inner).Count * size * 1.3;
        Need(h);
        Text(text, Left, Y, Inner, size, bold, color, align);
        Y += h;
    }

    public void Row(IReadOnlyList<Col> cols, IReadOnlyList<string> cells, double size, bool bold = false, XColor? fill = null, XColor? color = null, double pad = 3, bool rule = true, double? left = null, double? width = null)
    {
        var (x0, total, sum) = (left ?? Left, width ?? Inner, cols.Sum(c => c.Width));
        var font = Font(size, bold);
        var step = size * 1.3;
        var widths = cols.Select(c => total * c.Width / sum).ToList();
        var h = cells.Select((c, i) => Wrap(c, font, widths[i] - 2 * pad).Count).Max() * step + 2 * pad * 0.7;
        Need(h);
        if (fill is { } f) G.DrawRectangle(new XSolidBrush(f), x0, Y, total, h);
        var x = x0;
        for (var i = 0; i < cells.Count; i++)
        {
            Text(cells[i], x + pad, Y + pad * 0.7, widths[i] - 2 * pad, size, bold, color, cols[i].Align);
            x += widths[i];
        }
        Y += h;
        if (rule) G.DrawLine(new XPen(Line, 0.5), x0, Y, x0 + total, Y);
    }

    public void Rule(double thickness = 0.5, bool dashed = false)
    {
        var pen = new XPen(dashed ? Soft : Line, thickness);
        if (dashed) pen.DashStyle = XDashStyle.Dash;
        G.DrawLine(pen, Left, Y, Left + Inner, Y);
    }

    /// <summary>Resmi oranını bozmadan sığdırır, çizilen genişliği döner.</summary>
    public double Image(XImage image, double x, double y, double maxWidth, double maxHeight)
    {
        var scale = Math.Min(maxWidth / image.PointWidth, maxHeight / image.PointHeight);
        G.DrawImage(image, x, y, image.PointWidth * scale, image.PointHeight * scale);
        return image.PointWidth * scale;
    }
}
