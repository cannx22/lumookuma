using System.Text;
using Lumo.Api.Auth;
using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Properties;
using Lumo.Core.Resellers;
using Lumo.Core.Terms;
using Lumo.Documents;

namespace Lumo.Api.Endpoints;

public sealed class DocumentService(TermService terms, ResellerService resellers, MeterSheetService sheets)
{
    private const int MaxTerms = 60, MaxUpload = 10 * 1024 * 1024;

    public async Task<IResult> TermsAsync(string? ids, string? kind, Guid? invoiceId, CancellationToken ct)
    {
        var wanted = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Guid.TryParse(x, out var g) ? g : throw AppException.NotFound("Dönem")).Distinct().ToList();
        if (wanted.Count == 0) throw AppException.NotFound("Dönem");
        if (wanted.Count > MaxTerms) throw AppException.Rule("too_many", $"Tek seferde en fazla {MaxTerms} dönem alınabilir.");
        var list = await terms.GetManyAsync(wanted, ct);
        if (invoiceId is not null)
        {
            list = list.Select(t => t with { Invoices = t.Invoices.Where(i => i.Id == invoiceId).ToList() }).Where(t => t.Invoices.Count > 0).ToList();
            if (list.Count == 0) throw AppException.NotFound("Fatura");
        }
        var name = $"{(list.Count > 1 && list[0].SiteName is { } site ? site : list[0].BuildingName)} {list[0].Name}";
        if (invoiceId is not null) name += $" daire {list[0].Invoices[0].FlatNumber}";
        if (kind == "excel") return Excel(TermExcel.List(list), name);
        var r = await resellers.GetOwnAsync(ct);
        byte[]? logo = null;
        try { logo = (await resellers.GetLogoAsync(null, ct)).Data; } catch (AppException) { }
        var issuer = new Issuer(r.Name, r.Address, r.ContactPhone, r.Website, logo);
        return kind switch
        {
            "a5" => Pdf(InvoicePdf.A5(list, issuer), name),
            "termal" => Pdf(InvoicePdf.Thermal(list, issuer), name + " fiş"),
            "liste" => Pdf(InvoicePdf.List(list, issuer), name + " liste"),
            _ => throw AppException.NotFound("Belge türü")
        };
    }

    public async Task<IResult> ExportAsync(Guid? buildingId, Guid? siteId, CancellationToken ct)
    {
        var (name, rows) = await sheets.ExportAsync(buildingId, siteId, ct);
        return Excel(MeterExcel.Write(rows), name + " sayaçlar");
    }

    public async Task<SheetResult> ImportAsync(Guid? buildingId, Guid? siteId, bool apply, HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxUpload) throw TooLarge();
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = await request.Body.ReadAsync(buffer, ct)) > 0;)
        {
            if (ms.Length + n > MaxUpload) throw TooLarge();
            ms.Write(buffer, 0, n);
        }
        return await sheets.ImportAsync(buildingId, siteId, MeterExcel.Read(ms.ToArray()), apply, ct);
        static AppException TooLarge() => AppException.Rule("sheet_too_large", "Dosya en fazla 10 MB olabilir.");
    }

    public async Task<IResult> TemplateAsync(Guid id, TemplateRequest r, PropertyService properties, CancellationToken ct)
    {
        var b = await properties.GetAsync(id, ct);
        var method = Enum.TryParse<ReadingMethod>(r.Method, true, out var m) ? m : ReadingMethod.Modem;
        var counts = new Dictionary<MeterType, int> { [MeterType.Calorimeter] = r.Calorimeter, [MeterType.HotWater] = r.HotWater, [MeterType.ColdWater] = r.ColdWater, [MeterType.Electric] = r.Electric, [MeterType.HeatShare] = r.HeatShare };
        return Excel(MeterExcel.Template(b.Name, new(r.Floors, r.FlatsPerFloor, r.FlatArea, method, counts)), b.Name + " şablon");
    }

    private static IResult Pdf(byte[] data, string name) => Results.File(data, "application/pdf", FileName(name, "pdf"));
    private static IResult Excel(byte[] data, string name) => Results.File(data, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileName(name, "xlsx"));
    private static string FileName(string name, string ext)
    {
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsLetterOrDigit(c) || c is '-' or '.' ? c : ' ');
        return string.Join('-', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) + "." + ext;
    }
}

public sealed class TemplateRequest
{
    public int Floors { get; set; }
    public int FlatsPerFloor { get; set; }
    public float FlatArea { get; set; } = 100;
    public string? Method { get; set; }
    public int Calorimeter { get; set; }
    public int HotWater { get; set; }
    public int ColdWater { get; set; }
    public int Electric { get; set; }
    public int HeatShare { get; set; }
}

public static class DocumentEndpoints
{
    public static void MapDocuments(this RouteGroupBuilder api)
    {
        api.MapGet("/terms/file", (string? ids, string? kind, Guid? invoiceId, DocumentService s, CancellationToken ct) => s.TermsAsync(ids, kind, invoiceId, ct)).Require(Permissions.TermsView);
        api.MapGet("/buildings/{id:guid}/meters/excel", (Guid id, DocumentService s, CancellationToken ct) => s.ExportAsync(id, null, ct)).Require(Permissions.BuildingsView);
        api.MapGet("/sites/{id:guid}/meters/excel", (Guid id, DocumentService s, CancellationToken ct) => s.ExportAsync(null, id, ct)).Require(Permissions.BuildingsView);
        api.MapPost("/buildings/{id:guid}/meters/excel", (Guid id, bool? apply, HttpRequest r, DocumentService s, CancellationToken ct) => s.ImportAsync(id, null, apply ?? false, r, ct)).Require(Permissions.MetersImport);
        api.MapPost("/sites/{id:guid}/meters/excel", (Guid id, bool? apply, HttpRequest r, DocumentService s, CancellationToken ct) => s.ImportAsync(null, id, apply ?? false, r, ct)).Require(Permissions.MetersImport);
        api.MapPost("/buildings/{id:guid}/meters/template", (Guid id, TemplateRequest r, DocumentService s, PropertyService p, CancellationToken ct) => s.TemplateAsync(id, r, p, ct)).Require(Permissions.MetersImport);
    }
}
