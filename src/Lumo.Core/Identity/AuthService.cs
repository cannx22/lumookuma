using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Email;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Identity;

public sealed record AppSettings(string PublicUrl);

public sealed record SwitchTarget(Guid Id, string Name, int CityId, bool IsActive);

/// <summary>
/// Oturum işlemleri kapsam belirlenmeden önce çalışır; bu yüzden sorgu filtrelerini bilerek kapatan TEK yer burasıdır.
/// </summary>
public sealed class AuthService(AppDb db, AccessScope scope, CurrentUser current, TimeProvider clock, IEmailSender email, AppSettings settings)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PersistentLife = TimeSpan.FromDays(30);
    private static readonly TimeSpan ShortLife = TimeSpan.FromHours(12);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<(string Token, bool Persistent, DateTime ExpiresAt)> LoginAsync(string? mail, string? password, bool remember, string? userAgent, CancellationToken ct)
    {
        var address = (mail ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Email == address && x.DeletedAt == null, ct);
        var reseller = await ResellerAsync(user?.ResellerId, ct);
        var valid = Passwords.Verify(password ?? "", user?.PasswordHash);
        var now = Now;
        var locked = user?.LockedUntil > now;

        if (user is not null && !valid && !locked)
        {
            await db.Users.IgnoreQueryFilters().Where(x => x.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LockedUntil, x => x.FailedLogins + 1 >= MaxFailures ? now + LockTime : null)
                .SetProperty(x => x.FailedLogins, x => x.FailedLogins + 1 >= MaxFailures ? 0 : x.FailedLogins + 1), ct);
        }

        if (user is null || !valid || locked)
            throw new AppException(401, "invalid_login", "E-posta veya şifre hatalı. Art arda 5 hatalı denemede hesap 15 dakika kilitlenir.");
        if (user.IsActive && reseller is { Approved: false })
            throw new AppException(403, "pending_approval", "Başvurunuz alındı, henüz onaylanmadı. Onaylandığında bu e-posta ve şifreyle giriş yapabilirsiniz.");
        if (!CanSignIn(user, reseller))
            throw new AppException(403, "account_disabled", "Hesabınız kullanıma kapalı. Lütfen yöneticinizle görüşün.");

        await db.Users.IgnoreQueryFilters().Where(x => x.Id == user.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.FailedLogins, 0).SetProperty(x => x.LockedUntil, (DateTime?)null).SetProperty(x => x.LastLoginAt, now), ct);
        await db.Sessions.Where(x => x.UserId == user.Id && x.ExpiresAt < now).ExecuteDeleteAsync(ct);

        var (token, hash) = Passwords.NewToken();
        var session = new Session
        {
            UserId = user.Id, TokenHash = hash, Persistent = remember, ExpiresAt = now + (remember ? PersistentLife : ShortLife),
            UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        return (token, remember, session.ExpiresAt);
    }

    /// <summary>Anahtarı doğrular, kullanıcıyı ve bayi kapsamını belirler. Uygun değilse kapsam kapalı kalır.</summary>
    public async Task<bool> AuthenticateAsync(string token, CancellationToken ct)
    {
        if (token.Length != 64) return false;
        var hash = Passwords.HashToken(token);
        var now = Now;
        var s = await db.Sessions.IgnoreQueryFilters().AsNoTracking()
            .Include(x => x.User).ThenInclude(x => x.Role).ThenInclude(x => x.Permissions)
            .FirstOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now, ct);
        if (s is null || s.User.DeletedAt is not null) return false;
        var own = await ResellerAsync(s.User.ResellerId, ct);
        if (!CanSignIn(s.User, own)) return false;

        var user = s.User;
        var granted = user.Role.Permissions.Select(x => x.Permission).ToHashSet();
        if (user.Kind == UserKind.Reseller)
        {
            var allowed = user.Role.IsSystem ? Permissions.ForReseller : granted.Where(Permissions.ForReseller.Contains).ToHashSet();
            scope.UseReseller(user.ResellerId!.Value, user.Id);
            current.Set(s, allowed, user.Role.IsSystem, own, acting: false, canSwitch: false);
        }
        else
        {
            var allowed = user.Role.IsSystem ? Permissions.ForAdmin : granted.Where(Permissions.ForAdmin.Contains).ToHashSet();
            var acting = s.ActingResellerId is { } rid && allowed.Contains(Permissions.ResellersSwitch)
                ? await ResellerAsync(rid, ct)
                : null;
            if (acting is not null)
            {
                scope.UseReseller(acting.Id, user.Id);
                current.Set(s, Permissions.ForReseller, true, acting, acting: true, canSwitch: true);
            }
            else
            {
                scope.UseAll(user.Id);
                current.Set(s, allowed, user.Role.IsSystem, null, acting: false, canSwitch: allowed.Contains(Permissions.ResellersSwitch));
            }
        }

        var life = s.Persistent ? PersistentLife : ShortLife;
        if (s.ExpiresAt - now < life * 0.9)
            await db.Sessions.Where(x => x.Id == s.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, now + life), ct);
        return true;
    }

    /// <summary>Her istekte okunur; bu yüzden logonun kendisi değil yalnızca tarihi alınır.</summary>
    private Task<ResellerIdentity?> ResellerAsync(Guid? id, CancellationToken ct) => id is null ? Task.FromResult<ResellerIdentity?>(null)
        : db.Resellers.IgnoreQueryFilters().Where(x => x.Id == id && x.DeletedAt == null).Select(x => new ResellerIdentity(x.Id, x.Name, x.IsActive, x.ApprovedAt != null, x.LogoUpdatedAt)).FirstOrDefaultAsync(ct);

    private static bool CanSignIn(User u, ResellerIdentity? r) => u.IsActive && u.Kind switch
    {
        UserKind.Admin => u.ResellerId is null,
        UserKind.Reseller => r is { IsActive: true, Approved: true },
        _ => false
    };

    public Task LogoutAsync(CancellationToken ct) => db.Sessions.Where(x => x.Id == current.SessionId).ExecuteDeleteAsync(ct);

    public async Task ChangePasswordAsync(string? oldPassword, string? newPassword, CancellationToken ct)
    {
        var hash = await db.Users.IgnoreQueryFilters().Where(x => x.Id == current.UserId).Select(x => x.PasswordHash).FirstAsync(ct);
        var v = new Validator();
        v.Check(Passwords.Verify(oldPassword ?? "", hash), "currentPassword", "Mevcut şifre hatalı.");
        Passwords.Check(v, "newPassword", newPassword);
        v.Check(oldPassword != newPassword, "newPassword", "Yeni şifre mevcut şifreyle aynı olamaz.");
        v.ThrowIfInvalid();
        await SetPasswordAsync(current.UserId, newPassword!, mustChange: false, keepSession: current.SessionId, ct);
    }

    /// <summary>Şifreyi yazar; kullanıcının diğer tüm oturumlarını ve açık sıfırlama bağlantılarını kapatır.</summary>
    internal async Task SetPasswordAsync(Guid userId, string password, bool mustChange, Guid? keepSession, CancellationToken ct)
    {
        var hash = Passwords.Hash(password);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Users.IgnoreQueryFilters().Where(x => x.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.PasswordHash, hash).SetProperty(x => x.MustChangePassword, mustChange)
            .SetProperty(x => x.FailedLogins, 0).SetProperty(x => x.LockedUntil, (DateTime?)null), ct);
        await db.Sessions.Where(x => x.UserId == userId && x.Id != keepSession).ExecuteDeleteAsync(ct);
        await db.PasswordResetTokens.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Hesap olsun olmasın aynı yanıt verilir.</summary>
    public async Task ForgotPasswordAsync(string? mail, CancellationToken ct)
    {
        var address = (mail ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Email == address && x.DeletedAt == null, ct);
        if (user is null || !email.IsConfigured || !CanSignIn(user, await ResellerAsync(user.ResellerId, ct))) return;
        var recent = Now.AddMinutes(-2);
        if (await db.PasswordResetTokens.AnyAsync(x => x.UserId == user.Id && x.CreatedAt > recent, ct)) return;

        var link = NewPasswordLink(user.Id, TimeSpan.FromHours(1));
        await db.SaveChangesAsync(ct);
        email.Enqueue(new(user.Email, "Şifre yenileme",
            $"Merhaba {user.FullName},\n\nYeni şifre belirlemek için bağlantı (1 saat geçerlidir):\n{link}\n\nBu isteği siz yapmadıysanız bu e-postayı dikkate almayın."));
    }

    internal string NewPasswordLink(Guid userId, TimeSpan life)
    {
        var (token, hash) = Passwords.NewToken();
        db.PasswordResetTokens.Add(new PasswordResetToken { UserId = userId, TokenHash = hash, ExpiresAt = Now + life });
        return $"{settings.PublicUrl.TrimEnd('/')}/sifre-belirle#{token}";
    }

    internal void SendWelcome(User user)
    {
        if (!email.IsConfigured) return;
        var link = NewPasswordLink(user.Id, TimeSpan.FromDays(3));
        email.Enqueue(new(user.Email, "Hesabınız oluşturuldu",
            $"Merhaba {user.FullName},\n\nHesabınız oluşturuldu. Şifrenizi belirlemek için bağlantı (3 gün geçerlidir):\n{link}\n\nGiriş adresi: {settings.PublicUrl}"));
    }

    internal void SendApproved(Reseller r)
    {
        if (email.IsConfigured)
            email.Enqueue(new(r.ContactEmail, "Hesabınız onaylandı", $"Merhaba {r.ContactName},\n\n{r.Name} hesabı onaylandı. Kayıt olurken belirlediğiniz şifreyle giriş yapabilirsiniz:\n{settings.PublicUrl}"));
    }

    /// <summary>Bayi açabilen yöneticilere yeni başvuruyu bildirir.</summary>
    internal async Task NotifyAdminsAsync(Reseller r, CancellationToken ct)
    {
        if (!email.IsConfigured) return;
        var admins = await db.Users.Where(x => x.Kind == UserKind.Admin && x.IsActive && (x.Role.IsSystem || x.Role.Permissions.Any(p => p.Permission == Permissions.ResellersCreate))).Select(x => x.Email).ToListAsync(ct);
        foreach (var to in admins)
            email.Enqueue(new(to, "Yeni bayi başvurusu", $"{r.Name} hesap açmak istiyor.\nYetkili: {r.ContactName}, {r.ContactPhone}\n\nOnaylamak için: {settings.PublicUrl.TrimEnd('/')}/bayiler"));
    }

    public async Task ResetPasswordAsync(string? token, string? newPassword, CancellationToken ct)
    {
        var v = new Validator();
        Passwords.Check(v, "newPassword", newPassword);
        v.ThrowIfInvalid();
        var hash = Passwords.HashToken(token ?? "");
        var now = Now;
        var userId = await db.PasswordResetTokens.IgnoreQueryFilters().Where(x => x.TokenHash == hash && x.ExpiresAt > now && x.UsedAt == null)
            .Select(x => (Guid?)x.UserId).FirstOrDefaultAsync(ct);
        // Tek kullanımlık: aynı anda gelen iki istekten yalnızca biri satırı güncelleyebilir.
        if (userId is null || await db.PasswordResetTokens.Where(x => x.TokenHash == hash && x.UsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UsedAt, now), ct) != 1)
            throw AppException.Rule("invalid_token", "Bağlantının süresi dolmuş veya daha önce kullanılmış. Yeni bağlantı isteyin.");
        await SetPasswordAsync(userId.Value, newPassword!, mustChange: false, keepSession: null, ct);
    }

    /// <summary>Geçiş işlemleri yöneticinin kendi adına yapılır: o sırada hesabında olduğu bayinin kapsamında çalışmaz, o bayinin kayıtlarına başka bayinin adı yazılmaz.</summary>
    private void RequireSwitch()
    {
        if (!current.CanSwitch) throw AppException.Forbidden();
        scope.UseAll(current.UserId);
    }

    public async Task<IReadOnlyList<SwitchTarget>> SwitchTargetsAsync(CancellationToken ct)
    {
        RequireSwitch();
        return await db.Resellers.Where(x => x.ApprovedAt != null).OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new SwitchTarget(x.Id, x.Name, x.CityId, x.IsActive)).ToListAsync(ct);
    }

    public async Task SwitchResellerAsync(Guid resellerId, CancellationToken ct)
    {
        RequireSwitch();
        var name = await db.Resellers.Where(x => x.Id == resellerId && x.ApprovedAt != null).Select(x => x.Name).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Bayi");
        db.Audit("reseller.switch", resellerId, name, resellerId);
        await db.SaveChangesAsync(ct);
        await db.Sessions.Where(x => x.Id == current.SessionId).ExecuteUpdateAsync(s => s.SetProperty(x => x.ActingResellerId, resellerId), ct);
    }

    public Task EndSwitchAsync(CancellationToken ct) =>
        db.Sessions.Where(x => x.Id == current.SessionId).ExecuteUpdateAsync(s => s.SetProperty(x => x.ActingResellerId, (Guid?)null), ct);

    /// <summary>İlk kurulum: hiç sistem yöneticisi yoksa ortam değişkenlerindeki bilgilerle oluşturur.</summary>
    public async Task EnsureFirstAdminAsync(string? mail, string? password, CancellationToken ct)
    {
        if (await db.Users.IgnoreQueryFilters().AnyAsync(x => x.Kind == UserKind.Admin && x.DeletedAt == null, ct)) return;
        var v = new Validator();
        var address = v.Email("ADMIN_EMAIL", mail);
        Passwords.Check(v, "ADMIN_PASSWORD", password);
        try { v.ThrowIfInvalid(); }
        catch (AppException ex)
        {
            throw new InvalidOperationException("İlk yönetici oluşturulamadı. " + string.Join(" ", ex.Fields!.Select(x => $"{x.Key}: {x.Value}")));
        }
        scope.UseAll();
        db.Users.Add(new User
        {
            Kind = UserKind.Admin, Email = address, FullName = "Sistem Yöneticisi", PasswordHash = Passwords.Hash(password!),
            MustChangePassword = true, Role = new Role { Name = "Yönetici", IsSystem = true }
        });
        await db.SaveChangesAsync(ct);
    }
}
