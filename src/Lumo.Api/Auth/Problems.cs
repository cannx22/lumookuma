using Lumo.Core.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lumo.Api.Auth;

public static class Problems
{
    public static Task WriteAsync(HttpContext ctx, int status, string code, string message, IReadOnlyDictionary<string, string>? fields = null)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { status, code, message, fields }, ctx.RequestAborted);
    }

    /// <summary>Aynı anda gelen iki istekte uygulama kontrolü yetmez; son sözü veritabanının tekillik kuralı söyler.</summary>
    private static readonly Dictionary<string, (string Field, string Message)> Unique = new()
    {
        ["ix_users_email"] = ("email", "Bu e-posta adresi kullanılamaz."),
        ["ix_roles_reseller_id_name"] = ("name", "Bu isimde bir rol zaten var."),
        ["ix_sites_reseller_id_name"] = ("name", "Bu isimde bir siteniz zaten var."),
        ["ix_buildings_reseller_id_site_id_name"] = ("name", "Bu isimde bir bina zaten var."),
        ["ix_flats_building_id_sort_key"] = ("number", "Bu binada aynı numaralı bir daire var."),
        ["ix_meters_building_id_number"] = ("number", "Bu numara binadaki başka bir sayaçta kayıtlı."),
        ["ix_modems_imei"] = ("imei", "Bu IMEI başka bir hesapta kayıtlı. Numarayı kontrol edin, doğruysa sağlayıcınızla görüşün."),
        ["ix_reading_jobs_open_meter"] = ("", "Bu sayaç zaten okuma sırasında."),
        ["ix_terms_pending"] = ("", "Bu binada onay bekleyen bir dönem zaten var."),
        ["ix_resellers_name"] = ("name", "Bu isimde bir bayi zaten var."),
    };

    public static void UseProblems(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        try { await next(); }
        catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
        {
            ctx.Response.Clear();
            switch (ex)
            {
                case AppException a:
                    await WriteAsync(ctx, a.Status, a.Code, a.Message, a.Fields);
                    break;
                case DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg }:
                    var (field, message) = Unique.GetValueOrDefault(pg.ConstraintName ?? "", ("", "Bu kayıt zaten var."));
                    await WriteAsync(ctx, 409, "duplicate", message, field == "" ? null : new Dictionary<string, string> { [field] = message });
                    break;
                case DbUpdateConcurrencyException:
                    await WriteAsync(ctx, 409, "changed", "Kayıt az önce değişti. Lütfen tekrar deneyin.");
                    break;
                case BadHttpRequestException b:
                    await WriteAsync(ctx, b.StatusCode, "bad_request", "Gönderilen bilgiler okunamadı.");
                    break;
                default:
                    var id = ctx.TraceIdentifier;
                    ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lumo.Api").LogError(ex, "Beklenmeyen hata {TraceId}", id);
                    await WriteAsync(ctx, 500, "unexpected", $"Beklenmeyen bir hata oluştu. Destek kodu: {id}");
                    break;
            }
        }
    });
}
