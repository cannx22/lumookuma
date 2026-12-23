using Lumo.Core.Common;
using Lumo.Core.Identity;
using Lumo.Core.Resellers;

namespace Lumo.Api.Auth;

/// <summary>Her uç nokta bir erişim kuralı taşımak zorundadır; kuralsız uç nokta 403 döner (ve test bunu yakalar).</summary>
public sealed record AccessRule(string? Permission, bool AllowPasswordChangePending = false);

public static class AccessExtensions
{
    public static RouteHandlerBuilder Require(this RouteHandlerBuilder b, string permission) => b.WithMetadata(new AccessRule(permission));
    public static RouteHandlerBuilder AnyUser(this RouteHandlerBuilder b, bool allowPasswordChangePending = false) => b.WithMetadata(new AccessRule(null, allowPasswordChangePending));

    public static void UseAccessRules(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(); return; }

        // CSRF: tarayıcı başka siteden özel başlık gönderemez (CORS kapalı). Çerez ayrıca SameSite=Strict.
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && ctx.Request.Headers["X-Lumo"] != "1")
            throw new AppException(400, "missing_header", "Geçersiz istek.");

        var endpoint = ctx.GetEndpoint();
        if (endpoint is null || endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null) { await next(); return; }

        var rule = endpoint.Metadata.GetMetadata<AccessRule>() ?? throw AppException.Forbidden();
        var user = ctx.RequestServices.GetRequiredService<CurrentUser>();
        if (user.MustChangePassword && !user.IsActing && !rule.AllowPasswordChangePending)
            throw new AppException(403, "password_change_required", "Devam etmek için önce şifrenizi değiştirin.");
        if (rule.Permission is not null && !user.Has(rule.Permission)) throw AppException.Forbidden();
        // Süresi biten bayi eski verisini görür ama değiştiremez. Şifre değiştirme ve çıkış gibi hesap işlemleri açık kalır.
        if (user.ResellerId is { } reseller && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !ctx.Request.Path.StartsWithSegments("/api/v1/auth")
            && await ctx.RequestServices.GetRequiredService<PackageService>().IsReadOnlyAsync(reseller, ctx.RequestAborted))
            throw new AppException(403, "subscription_expired", "Aboneliğiniz geçerli değil. Kayıtlarınızı görebilirsiniz, değişiklik için aboneliğin yenilenmesi gerekir.");
        await next();
    });
}
