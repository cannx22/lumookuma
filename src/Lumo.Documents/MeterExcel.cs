using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Metering;
using Lumo.Core.Properties;

namespace Lumo.Documents;

/// <param name="Meters">Her dairede hangi tipten kaç sayaç olacağı.</param>
public sealed record TemplateOptions(int Floors, int FlatsPerFloor, float FlatArea, ReadingMethod Method, IReadOnlyDictionary<MeterType, int> Meters);

/// <summary>Daire ve sayaç listesinin Excel hali. Sütunlar ve kodlar eski programın dosyalarıyla uyumludur.</summary>
public static class MeterExcel
{
    private const string Block = "BLOK", Flat = "DAİRE NO", Name = "AD SOYAD", Email = "E-POSTA", Phone = "TELEFON", Area = "ALAN", Floor = "KAT", RoomCol = "ODA", Protocol = "PROTOKOL", Type = "SAYAÇ TİPİ",
        Meter = "SAYAÇ NO", Installed = "MONTAJ TARİHİ", FirstAt = "İLK OKUMA TARİHİ", LastAt = "SON OKUMA TARİHİ", First = "İLK ENDEKS", Last = "SON ENDEKS";

    private static readonly (string Title, string[] Aliases)[] Columns =
    [
        (Block, ["BLOK ADI", "BLOCK", "BLOCK NAME"]), (Flat, ["DAİRE NUMARASI", "DAİRE", "FLAT", "FLAT NO", "FLAT NUMBER"]), (Name, ["ADI SOYADI", "AD", "NAME", "FULL NAME", "NAME SURNAME"]),
        (Email, ["EMAIL", "MAIL"]), (Phone, ["TEL", "PHONE", "PHONE NUMBER", "GSM"]), (Area, ["METREKARE", "M2", "AREA", "SQUARE METER"]), (Floor, ["KAT NO", "FLOOR", "FLOOR NUMBER"]), (RoomCol, ["ROOM"]),
        (Protocol, ["PROTOCOL", "PROTOKOL TİPİ", "PROTOCOL TYPE", "OKUMA ŞEKLİ"]), (Type, ["METER TYPE", "SAYAÇ TÜRÜ"]), (Meter, ["METER NO", "METER NUMBER", "SAYAÇ NUMARASI"]),
        (Installed, ["INSTALLATION DATE", "KURULUM TARİHİ"]), (FirstAt, ["FIRST READING DATE", "BAŞLANGIÇ TARİHİ"]), (LastAt, ["LAST READING DATE", "BİTİŞ TARİHİ"]),
        (First, ["FIRST INDEX", "BAŞLANGIÇ ENDEKSİ"]), (Last, ["LAST INDEX", "BİTİŞ ENDEKSİ"])
    ];
    private static readonly Dictionary<string, string> ByAlias = Columns.SelectMany(c => c.Aliases.Prepend(c.Title).Select(a => (Key: Key(a), c.Title))).ToDictionary(x => x.Key, x => x.Title);

    /// <summary>Türkçe harf, boşluk ve noktalama farkı başlığı veya değeri tanınmaz yapmaz.</summary>
    private static string Key(string s) => new(SearchFold.Fold(s).Where(char.IsAsciiLetterOrDigit).ToArray());

    private static readonly string[] RoomNames = ["Oturma odası", "Salon", "Mutfak", "Antre", "Çocuk odası 1", "Çocuk odası 2", "Banyo 1", "Banyo 2", "Giyinme odası", "Yatak odası", "Çalışma odası"];

    /// <summary>Eski programın sayaç tipi kodları.</summary>
    private static int TypeCode(MeterType t) => t switch { MeterType.Electric => 2, MeterType.Calorimeter => 4, MeterType.HotWater => 6, MeterType.ColdWater => 7, _ => 8 };

    public static byte[] Write(IReadOnlyList<SheetExportRow> rows)
    {
        using var book = new XLWorkbook();
        var sheet = Start(book);
        var n = 2;
        foreach (var r in rows)
        {
            var (f, m) = (r.Flat, r.Meter);
            Put(sheet, n, Block, r.Block); Put(sheet, n, Flat, f.Number); Put(sheet, n, Name, f.OccupantName); Put(sheet, n, Email, f.Email); Put(sheet, n, Phone, f.Phone);
            Put(sheet, n, Area, Math.Round((double)f.FloorArea, 2)); Put(sheet, n, Floor, f.Floor);
            if (m is not null)
            {
                Put(sheet, n, RoomCol, m.Room is { } room ? RoomNames[(int)room] : null); Put(sheet, n, Protocol, m.Method == ReadingMethod.Manual ? 1 : 2); Put(sheet, n, Type, TypeCode(m.Type)); Put(sheet, n, Meter, m.Number);
                Put(sheet, n, Installed, m.InstalledOn?.ToDateTime(TimeOnly.MinValue)); Put(sheet, n, FirstAt, Tr.Local(m.TermFirstReadingAt)); Put(sheet, n, LastAt, Tr.Local(m.TermLastReadingAt));
                Put(sheet, n, First, m.FirstIndex); Put(sheet, n, Last, m.LastIndex);
            }
            if (r.IsDefective) sheet.Range(n, 1, n, Columns.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F7D9E3");
            n++;
        }
        return Finish(book, sheet, n);
    }

    public static byte[] Template(string block, TemplateOptions o)
    {
        var v = new Validator();
        v.Check(o.Floors is > 0 and <= 100, "floors", "1 ile 100 arasında olmalıdır.");
        v.Check(o.FlatsPerFloor is > 0 and <= 50, "flatsPerFloor", "1 ile 50 arasında olmalıdır.");
        v.Check(o.FlatArea is > 0 and <= 100_000, "flatArea", "Sıfırdan büyük bir alan girin.");
        v.Check(o.Meters.Count > 0 && o.Meters.All(x => Enum.IsDefined(x.Key) && x.Value is >= 0 and <= 10), "meters", "Her tip için en fazla 10 sayaç seçilebilir.");
        v.Check((long)o.Floors * o.FlatsPerFloor * Math.Max(1, o.Meters.Values.Sum()) <= MeterSheetService.MaxRows, "floors", "Şablon çok büyük. Daha az kat veya daire seçin.");
        v.ThrowIfInvalid();
        using var book = new XLWorkbook();
        var sheet = Start(book);
        var n = 2;
        for (var i = 0; i < o.Floors * o.FlatsPerFloor; i++)
        {
            var types = o.Meters.OrderBy(x => x.Key).SelectMany(x => Enumerable.Repeat((MeterType?)x.Key, x.Value)).DefaultIfEmpty(null);
            foreach (var type in types)
            {
                Put(sheet, n, Block, block); Put(sheet, n, Flat, i + 1); Put(sheet, n, Area, (double)o.FlatArea); Put(sheet, n, Floor, i / o.FlatsPerFloor + 1);
                if (type is not null) { Put(sheet, n, Protocol, o.Method == ReadingMethod.Manual ? 1 : 2); Put(sheet, n, Type, TypeCode(type.Value)); }
                n++;
            }
        }
        return Finish(book, sheet, n);
    }

    private static IXLWorksheet Start(XLWorkbook book)
    {
        var sheet = book.AddWorksheet("Sayaçlar");
        for (var c = 0; c < Columns.Length; c++) sheet.Cell(1, c + 1).Value = Columns[c].Title;
        TermExcel.Head(sheet.Range(1, 1, 1, Columns.Length));
        return sheet;
    }

    private static void Put(IXLWorksheet sheet, int row, string column, object? value)
    {
        var cell = sheet.Cell(row, Array.FindIndex(Columns, c => c.Title == column) + 1);
        switch (value)
        {
            case null: break;
            case string s: TermExcel.Text(cell, s); break;
            case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = d.TimeOfDay == TimeSpan.Zero ? "dd.mm.yyyy" : "dd.mm.yyyy hh:mm"; break;
            default: cell.Value = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
        }
    }

    private static byte[] Finish(XLWorkbook book, IXLWorksheet sheet, int end)
    {
        sheet.SheetView.FreezeRows(1);
        // Boş şablonda da numara başındaki sıfırlar kaybolmasın.
        sheet.Range(2, 11, Math.Max(end, 2), 11).Style.NumberFormat.Format = "@";
        sheet.Columns(1, Columns.Length).AdjustToContents(1, Math.Min(end, 200), 11, 40);
        var help = book.AddWorksheet("Açıklama");
        string[] lines =
        [
            "Zorunlu sütunlar: DAİRE NO. Yeni sayaçta ayrıca PROTOKOL, SAYAÇ TİPİ ve SAYAÇ NO.", "PROTOKOL: 1 = elle girilir, 2 = modemle okunur.",
            "SAYAÇ TİPİ: 2 = elektrik, 4 = kalorimetre, 6 = sıcak su, 7 = soğuk su, 8 = ısı pay ölçer.", "ODA: " + string.Join(", ", RoomNames) + ".",
            "Bir dairede birden çok sayaç varsa her sayaç ayrı satırdır.", "Boş bırakılan hücre kayıtlı bilgiyi değiştirmez.", "Sayaç, numarasıyla bulunur: numara kayıtlıysa güncellenir, değilse eklenir.",
            "Renkli satırlar son denemede okunamayan sayaçlardır."
        ];
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Column(1).Width = 110;
        return TermExcel.Save(book);
    }

    public static IReadOnlyList<SheetRow> Read(byte[] data)
    {
        XLWorkbook book;
        try
        {
            // Küçük dosyadan çıkan dev içerik belleği doldurmasın.
            using (var zip = new ZipArchive(new MemoryStream(data)))
                if (zip.Entries.Sum(x => x.Length) > 150_000_000) throw AppException.Rule("sheet_too_large", "Dosya çok büyük.");
            book = new XLWorkbook(new MemoryStream(data));
        }
        catch (AppException) { throw; }
        catch (Exception) { throw AppException.Rule("not_excel", "Dosya açılamadı. Excel'de \".xlsx\" olarak kaydedip yeniden deneyin."); }
        using (book)
        {
            foreach (var sheet in book.Worksheets)
            {
                var (header, map) = FindHeader(sheet);
                if (header == 0) continue;
                var last = sheet.LastRowUsed()?.RowNumber() ?? header;
                if (last - header > MeterSheetService.MaxRows * 2) throw AppException.Rule("too_many_rows", $"Tek dosyada en fazla {MeterSheetService.MaxRows} satır aktarılabilir.");
                return Enumerable.Range(header + 1, last - header).Select(n => ReadRow(sheet.Row(n), n, map)).OfType<SheetRow>().ToList();
            }
        }
        throw AppException.Rule("no_header", "Dosyada \"DAİRE NO\" başlığı bulunamadı. İndirilen şablonu kullanın.");
    }

    private static (int Row, Dictionary<string, int> Map) FindHeader(IXLWorksheet sheet)
    {
        for (var n = 1; n <= 10; n++)
        {
            var map = new Dictionary<string, int>();
            foreach (var cell in sheet.Row(n).CellsUsed())
                if (cell.Value.IsText && ByAlias.TryGetValue(Key(cell.Value.GetText()), out var title)) map.TryAdd(title, cell.Address.ColumnNumber);
            if (map.ContainsKey(Flat) && map.Count >= 2) return (n, map);
        }
        return (0, []);
    }

    private static SheetRow? ReadRow(IXLRow row, int n, Dictionary<string, int> map)
    {
        var errors = new List<string>();
        XLCellValue Raw(string column)
        {
            if (!map.TryGetValue(column, out var c)) return Blank.Value;
            // Formüllü hücrede Excel'in kaydettiği son değer kullanılır, formül çalıştırılmaz.
            var cell = row.Cell(c);
            return cell.HasFormula ? cell.CachedValue : cell.Value;
        }
        string? Text(string column)
        {
            var v = Raw(column);
            var s = v.IsNumber ? v.GetNumber().ToString("0.############", CultureInfo.InvariantCulture) : v.IsBlank || v.IsError ? "" : v.ToString(CultureInfo.InvariantCulture);
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }
        double? Number(string column)
        {
            var v = Raw(column);
            if (v.IsNumber) return v.GetNumber();
            if (Text(column) is not { } s) return null;
            // "1.234,5" ve "1234.5" ikisi de anlaşılır.
            if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,3}\.\d{3}$"))
            {
                // Metin hücresindeki "9.000" dokuz da dokuz bin de olabilir; tahmin edilmez.
                errors.Add($"{column} iki türlü okunabiliyor: \"{s}\". Hücreyi sayı biçimine çevirin veya ondalık için virgül kullanın.");
                return null;
            }
            if (s.Contains(',')) s = s.Replace(".", "").Replace(',', '.');
            if (double.TryParse(s.Replace(" ", ""), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) return d;
            errors.Add($"{column} sayı değil: \"{Short(s)}\".");
            return null;
        }
        int? Whole(string column)
        {
            if (Number(column) is not { } d) return null;
            if (d == Math.Floor(d) && Math.Abs(d) < 1_000_000) return (int)d;
            errors.Add($"{column} tam sayı olmalıdır.");
            return null;
        }
        DateTime? Date(string column)
        {
            var v = Raw(column);
            if (v.IsDateTime) return v.GetDateTime();
            if (v.IsNumber && v.GetNumber() is > 20000 and < 100000 and var serial) return DateTime.FromOADate(serial);
            if (Text(column) is not { } s) return null;
            string[] formats = ["d.M.yyyy", "d.M.yyyy H:mm", "d.M.yyyy H:mm:ss", "d/M/yyyy", "d/M/yyyy H:mm", "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss"];
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
            errors.Add($"{column} tarih değil: \"{Short(s)}\". Örnek: 31.12.2026");
            return null;
        }
        DateTime? Moment(string column)
        {
            if (Date(column) is not { } d) return null;
            // Yalnızca gün yazıldıysa o günün sonu, bugünse şu an kabul edilir.
            var utc = Tr.Utc(d.TimeOfDay == TimeSpan.Zero ? d.AddDays(1).AddSeconds(-1) : d);
            return d.TimeOfDay == TimeSpan.Zero && utc > DateTime.UtcNow && Tr.Utc(d) <= DateTime.UtcNow ? DateTime.UtcNow : utc;
        }
        T? Code<T>(string column, params (T Value, string[] Names)[] known) where T : struct
        {
            if (Text(column) is not { } s) return null;
            foreach (var (value, names) in known) if (names.Any(x => Key(x) == Key(s))) return value;
            errors.Add($"{column} tanınmadı: \"{Short(s)}\".");
            return null;
        }

        if (map.Keys.All(c => Text(c) is null)) return null;
        var type = Code<MeterType>(Type, (MeterType.Electric, ["2", "Elektrik"]), (MeterType.Calorimeter, ["4", "Kalorimetre", "Isı"]), (MeterType.HotWater, ["6", "Sıcak su"]), (MeterType.ColdWater, ["7", "Soğuk su"]), (MeterType.HeatShare, ["8", "Isı pay ölçer"]));
        var method = Code<ReadingMethod>(Protocol, (ReadingMethod.Manual, ["1", "M-Bus", "Elle", "Manuel"]), (ReadingMethod.Modem, ["2", "Standart M-Bus", "Modem", "Modemle"]));
        // Eski dosyalarda bu sütun oda numarası da olabilir; tanınmayan oda aktarımı durdurmaz.
        var room = Text(RoomCol) is { } roomText && Array.FindIndex(RoomNames, x => Key(x) == Key(roomText)) is >= 0 and var i ? (Room?)i : null;
        var number = Text(Meter);
        // Şablonda doldurulmamış sayaç satırı yalnızca daireyi ekler.
        return new(n, Text(Block), Text(Flat), Text(Name), Text(Email), Text(Phone), (float?)Number(Area), Whole(Floor), room, method, type, number,
            Date(Installed) is { } installed ? DateOnly.FromDateTime(installed) : null, Moment(FirstAt), Moment(LastAt), Number(First), Number(Last), errors);
    }

    private static string Short(string s) => s.Length > 30 ? s[..30] + "…" : s;
}
