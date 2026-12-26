using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Locations;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Resellers;

public sealed record ResellerListItem(Guid Id, string Name, ResellerType Type, bool IsActive, int CityId, int? DistrictId, string Address, string ContactName, string ContactEmail, string ContactPhone,
    int Buildings, int Flats, int Meters, int Modems, DateTime CreatedAt);
public sealed record SmtpDto(string? Host, int? Port, string? UserName, bool HasPassword, bool UseSsl, string? FromAddress);
public sealed record SmsDto(string? Header, string? UserCode, bool HasPassword);
public sealed record ResellerDto(Guid Id, string Name, ResellerType Type, AccountType AccountType, Guid? ParentId, bool IsActive, int CityId, int? DistrictId, string Address,
    string? Website, string? MinistryDocumentNo, string ContactName, string ContactEmail, string ContactPhone, SmtpDto Smtp, SmsDto Sms, bool HasLogo);

/// <summary>Şifre alanı boş gelirse kayıtlı şifre korunur; sunucu bilgisi tamamen silinirse şifre de silinir.</summary>
public sealed record SaveSmtp(string? Host, int? Port, string? UserName, string? Password, bool UseSsl, string? FromAddress);
public sealed record SaveSms(string? Header, string? UserCode, string? Password);
public record SaveProfile(int CityId, int? DistrictId, string? Address, string? Website, string? MinistryDocumentNo,
    string? ContactName, string? ContactEmail, string? ContactPhone, SaveSmtp? Smtp, SaveSms? Sms);
public sealed record SaveReseller(string? Name, ResellerType Type, AccountType AccountType, Guid? ParentId, bool IsActive,
    int CityId, int? DistrictId, string? Address, string? Website, string? MinistryDocumentNo,
    string? ContactName, string? ContactEmail, string? ContactPhone, SaveSmtp? Smtp, SaveSms? Sms)
    : SaveProfile(CityId, DistrictId, Address, Website, MinistryDocumentNo, ContactName, ContactEmail, ContactPhone, Smtp, Sms);
/// <summary>Firmanın kendi doldurduğu hesap formu.</summary>
public sealed record SignUp(string? Name, int CityId, int? DistrictId, string? Address, string? ContactName, string? ContactEmail, string? ContactPhone, string? Password);
public sealed record CreatedReseller(Guid Id, string AdminEmail, string TemporaryPassword);

public sealed class ResellerService(AppDb db, AccessScope scope, CurrentUser current, AuthService auth, SecretBox secrets, TimeProvider clock)
{
    public async Task<Page<ResellerListItem>> ListAsync(PageQuery q, int? cityId, bool pending, CancellationToken ct)
    {
        var query = db.Resellers.Where(x => x.ApprovedAt == null == pending);
        if (q.Term.Length > 0) query = query.Where(x => x.SearchText.Contains(q.Term));
        if (cityId is not null) query = query.Where(x => x.CityId == cityId);
        return new(await query.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip(q.Skip).Take(q.Take)
            .Select(x => new ResellerListItem(x.Id, x.Name, x.Type, x.IsActive, x.CityId, x.DistrictId, x.Address, x.ContactName, x.ContactEmail, x.ContactPhone,
                db.Buildings.Count(b => b.ResellerId == x.Id), db.Flats.Count(f => f.ResellerId == x.Id), db.Meters.Count(m => m.ResellerId == x.Id), db.Modems.Count(m => m.ResellerId == x.Id), x.CreatedAt)).ToListAsync(ct), await query.CountAsync(ct));
    }

    public async Task<ResellerDto> GetAsync(Guid id, CancellationToken ct) => ToDto(await FindAsync(id, ct));
    public Task<ResellerDto> GetOwnAsync(CancellationToken ct) => GetAsync(OwnId, ct);
    private Guid OwnId => current.ResellerId ?? throw AppException.NotFound("Bayi");

    /// <summary>Bayi, "Yönetici" rolü ve ilk kullanıcı tek işlemde oluşur; biri başarısızsa hiçbiri kalmaz.</summary>
    public async Task<CreatedReseller> CreateAsync(SaveReseller input, CancellationToken ct)
    {
        var password = Passwords.Generate();
        var (reseller, user) = await AddAsync(input, password, mustChange: true, ct);
        reseller.ApprovedAt = clock.GetUtcNow().UtcDateTime;
        db.Audit("reseller.create", reseller.Id, reseller.Name, reseller.Id);
        auth.SendWelcome(user);
        await db.SaveChangesAsync(ct);
        return new(reseller.Id, user.Email, password);
    }

    /// <summary>Firma hesabını kendisi açar. Yönetici onaylayana kadar giriş yapılamaz ve bayi listelerinde görünmez.</summary>
    public async Task SignUpAsync(SignUp input, CancellationToken ct)
    {
        var v = new Validator();
        Passwords.Check(v, "password", input.Password);
        // Oturum yoktur: yeni bayi ve ilk kullanıcısı yazılabilsin diye kapsam yalnız bu istek için açılır, hiçbir kayıt geri döndürülmez.
        scope.UseAll();
        var (reseller, _) = await AddAsync(new(input.Name, ResellerType.Main, AccountType.LimitedCompany, null, true, input.CityId, input.DistrictId, input.Address, null, null,
            input.ContactName, input.ContactEmail, input.ContactPhone, null, null), input.Password, mustChange: false, ct, v);
        db.Audit("reseller.apply", reseller.Id, reseller.Name, reseller.Id);
        await db.SaveChangesAsync(ct);
        await auth.NotifyAdminsAsync(reseller, ct);
    }

    public async Task ApproveAsync(Guid id, CancellationToken ct)
    {
        var reseller = await FindAsync(id, ct);
        if (reseller.ApprovedAt is not null) throw AppException.Conflict("already_approved", "Bu bayi zaten onaylanmış.");
        if (await db.Resellers.AnyAsync(x => x.Name == reseller.Name && x.ApprovedAt != null, ct))
            throw AppException.Conflict("name_taken", "Bu isimde bir bayi zaten var. Önce \"Düzenle\" ile başvurunun adını değiştirin.");
        reseller.ApprovedAt = clock.GetUtcNow().UtcDateTime;
        db.Audit("reseller.approve", id, reseller.Name, id);
        await db.SaveChangesAsync(ct);
        auth.SendApproved(reseller);
    }

    /// <summary>
    /// Bayinin yetkilisine geçici şifre verir; açık oturumları kapanır, ilk girişte kendi şifresini belirler.
    /// Yetkili: "Yönetici" rolündeki kullanıcı; birden çoksa iletişim e-postasıyla eşleşen, yoksa ilk açılan.
    /// </summary>
    public async Task<CreatedReseller> ResetPasswordAsync(Guid id, CancellationToken ct)
    {
        var reseller = await FindAsync(id, ct);
        if (reseller.ApprovedAt is null) throw AppException.Conflict("pending_approval", "Bu başvuru henüz onaylanmadı. Önce başvuruyu onaylayın.");
        var user = await Managers(id)
            .OrderByDescending(x => x.Email == reseller.ContactEmail).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id).FirstOrDefaultAsync(ct)
            ?? throw AppException.Conflict("no_manager", "Bu bayinin açık bir yönetici kullanıcısı yok. Bayi hesabına geçip Kullanıcılar sayfasından bir yönetici açın.");
        var password = Passwords.Generate();
        db.Audit("reseller.reset-password", id, $"{reseller.Name}, {user.Email}", id);
        await db.SaveChangesAsync(ct);
        await auth.SetPasswordAsync(user.Id, password, mustChange: true, keepSession: null, ct);
        return new(id, user.Email, password);
    }

    private async Task<(Reseller, User)> AddAsync(SaveReseller input, string? password, bool mustChange, CancellationToken ct, Validator? checks = null)
    {
        var reseller = new Reseller { Name = "", Address = "", ContactName = "", ContactEmail = "", ContactPhone = "" };
        await ApplyAsync(reseller, input, ct, checks);
        var v = new Validator();
        v.Check(!await db.Users.IgnoreQueryFilters().AnyAsync(x => x.Email == reseller.ContactEmail && x.DeletedAt == null, ct), "contactEmail", "Bu e-posta adresi başka bir kullanıcıya ait.");
        v.ThrowIfInvalid();
        var role = new Role { ResellerId = reseller.Id, Name = "Yönetici", IsSystem = true };
        var user = new User
        {
            Kind = UserKind.Reseller, ResellerId = reseller.Id, RoleId = role.Id, FullName = reseller.ContactName, Email = reseller.ContactEmail,
            Phone = reseller.ContactPhone, PasswordHash = Passwords.Hash(password!), MustChangePassword = mustChange
        };
        db.AddRange(reseller, role, user);
        return (reseller, user);
    }

    public async Task UpdateAsync(Guid id, SaveReseller input, CancellationToken ct)
    {
        var reseller = await FindAsync(id, ct);
        await ApplyAsync(reseller, input, ct);
        var login = await SyncManagerAsync(reseller, current.Has(Permissions.ResellersResetPassword), ct);
        db.Audit("reseller.update", id, login is null ? reseller.Name : $"{reseller.Name}, giriş e-postası: {login}", id);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Yetkili kişi, bayi yöneticisinin kullanıcı hesabıdır: ad, telefon ve giriş e-postası birlikte değişir. Giriş e-postası değiştiyse yeni adresi döner.
    /// Giriş adresini değiştirmek hesabı ele geçirmeye yarayabileceğinden ("şifremi unuttum") düzenleme yetkisi tek başına yetmez.
    /// </summary>
    private async Task<string?> SyncManagerAsync(Reseller reseller, bool allowed, CancellationToken ct)
    {
        var (mail, old) = (reseller.ContactEmail, db.Entry(reseller).Property(x => x.ContactEmail).OriginalValue);
        var v = new Validator();
        v.Check(allowed || mail == old, "contactEmail", "Bu adres aynı zamanda giriş e-postasıdır, değiştirmek için yetkiniz yok.");
        v.ThrowIfInvalid();
        var user = await Managers(reseller.Id).OrderByDescending(x => x.Email == mail).ThenByDescending(x => x.Email == old).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (user is null) return null;
        (user.FullName, user.Phone) = (reseller.ContactName, reseller.ContactPhone);
        if (!allowed || user.Email == mail) return null;
        // E-posta tüm sistemde tekil olduğundan bu kontrol bilerek kapsam dışına bakar; sahibini açıklamaz.
        v.Check(!await db.Users.IgnoreQueryFilters().AnyAsync(x => x.Email == mail && x.DeletedAt == null, ct), "contactEmail", "Bu e-posta adresi kullanılamaz.");
        v.ThrowIfInvalid();
        user.Email = mail;
        // Eski adrese gitmiş şifre yenileme bağlantıları geçersiz olur.
        db.PasswordResetTokens.RemoveRange(await db.PasswordResetTokens.Where(x => x.UserId == user.Id).ToListAsync(ct));
        return mail;
    }

    private IQueryable<User> Managers(Guid resellerId) => db.Users.Where(x => x.ResellerId == resellerId && x.Role.IsSystem && x.IsActive);

    public async Task UpdateOwnAsync(SaveProfile input, CancellationToken ct)
    {
        var reseller = await FindAsync(OwnId, ct);
        var v = new Validator();
        ApplyProfile(reseller, input, v);
        v.ThrowIfInvalid();
        var login = await SyncManagerAsync(reseller, current.IsFullAccess, ct);
        db.Audit("profile.update", reseller.Id, login is null ? null : $"Giriş e-postası: {login}");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Bayi ve kullanıcıları birlikte kapatılır; kayıtlar geçmiş için saklanır.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var reseller = await FindAsync(id, ct);
        if (await db.Resellers.AnyAsync(x => x.ParentId == id, ct))
            throw AppException.Conflict("has_children", "Bu bayiye bağlı alt bayiler var. Önce onları başka bir bayiye bağlayın.");
        if (await db.Buildings.CountAsync(x => x.ResellerId == id, ct) is > 0 and var buildings)
            throw AppException.Conflict("has_buildings", $"Bu bayinin {buildings} binası var. Bayi silinirse okumalar durur; önce binaları silin veya bayiyi pasif yapın.");
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        (reseller.DeletedAt, reseller.IsActive) = (now, false);
        foreach (var modem in await db.Modems.Where(x => x.ResellerId == id).ToListAsync(ct)) (modem.DeletedAt, modem.ConnectionId, modem.HeartbeatAt) = (now, null, null);
        db.Audit(reseller.ApprovedAt is null ? "reseller.reject" : "reseller.delete", id, reseller.Name, id);
        await db.SaveChangesAsync(ct);
        await db.Sessions.IgnoreQueryFilters().Where(x => x.User.ResellerId == id || x.ActingResellerId == id).ExecuteDeleteAsync(ct);
        await db.Users.Where(x => x.ResellerId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, now).SetProperty(x => x.IsActive, false), ct);
        await tx.CommitAsync(ct);
    }

    public async Task<(byte[] Data, string Type)> GetLogoAsync(Guid? id, CancellationToken ct)
    {
        var rid = id ?? OwnId;
        var logo = await db.Resellers.Where(x => x.Id == rid).Select(x => new { x.Logo, x.LogoContentType }).FirstOrDefaultAsync(ct);
        return logo?.Logo is null ? throw AppException.NotFound("Logo") : (logo.Logo, logo.LogoContentType!);
    }

    public async Task SetLogoAsync(Guid? id, byte[]? data, CancellationToken ct)
    {
        var reseller = await FindAsync(id ?? OwnId, ct);
        reseller.LogoUpdatedAt = data is null ? null : clock.GetUtcNow().UtcDateTime;
        if (data is null) (reseller.Logo, reseller.LogoContentType) = (null, null);
        else
        {
            var type = data switch
            {
                [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
                [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
                _ => throw AppException.Rule("invalid_image", "Logo PNG veya JPEG olmalıdır.")
            };
            if (data.Length > 1024 * 1024) throw AppException.Rule("image_too_large", "Logo en fazla 1 MB olabilir.");
            (reseller.Logo, reseller.LogoContentType) = (data, type);
        }
        db.Audit("reseller.logo", reseller.Id, null, reseller.Id);
        await db.SaveChangesAsync(ct);
    }

    private async Task<Reseller> FindAsync(Guid id, CancellationToken ct) =>
        await db.Resellers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Bayi");

    private async Task ApplyAsync(Reseller r, SaveReseller input, CancellationToken ct, Validator? checks = null)
    {
        // "checks" yalnız başvuruda gelir. Orada ad çakışması söylenmez (kayıtlı firmalar öğrenilmesin); yönetici onaylarken denetlenir.
        var v = checks ?? new Validator();
        r.Name = v.Required("name", input.Name, 100, 3);
        v.Check(Enum.IsDefined(input.Type), "type", "Bayi tipi seçin.");
        v.Check(Enum.IsDefined(input.AccountType), "accountType", "Hesap tipi seçin.");
        ApplyProfile(r, input, v);
        if (input.ParentId is { } parent)
        {
            var seen = new HashSet<Guid> { r.Id };
            Guid? next = parent;
            while (next is { } p && seen.Add(p))
                next = (await db.Resellers.Where(x => x.Id == p).Select(x => new { x.ParentId }).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Üst bayi")).ParentId;
            v.Check(next is null, "parentId", "Bir bayi kendisine veya kendi alt bayisine bağlanamaz.");
        }
        v.ThrowIfInvalid();
        v.Check(checks is not null || !await db.Resellers.AnyAsync(x => x.Name == r.Name && x.Id != r.Id && x.ApprovedAt != null, ct), "name", "Bu isimde bir bayi zaten var.");
        v.ThrowIfInvalid();
        (r.Type, r.AccountType, r.ParentId, r.IsActive) = (input.Type, input.AccountType, input.ParentId, input.IsActive);
    }

    private void ApplyProfile(Reseller r, SaveProfile input, Validator v)
    {
        v.Check(Turkiye.Find(input.CityId) is not null, "cityId", "İl seçin.");
        v.Check(Turkiye.Find(input.CityId) is null || Turkiye.IsValid(input.CityId, input.DistrictId), "districtId", "Seçilen ilçe bu ile ait değil.");
        v.Check(input.DistrictId is not null, "districtId", "İlçe seçin.");
        (r.CityId, r.DistrictId) = (input.CityId, input.DistrictId);
        r.Address = v.Required("address", input.Address, 500, 5);
        r.Website = v.Optional("website", input.Website, 200);
        v.Check(r.Website is null || Uri.TryCreate(r.Website, UriKind.Absolute, out var u) && u.Scheme is "http" or "https", "website", "Adres https:// ile başlamalıdır.");
        r.MinistryDocumentNo = v.Optional("ministryDocumentNo", input.MinistryDocumentNo, 100);
        r.ContactName = v.Required("contactName", input.ContactName, 150, 3);
        r.ContactEmail = v.Email("contactEmail", input.ContactEmail);
        r.ContactPhone = v.Required("contactPhone", input.ContactPhone, 30, 7);

        var smtp = input.Smtp ?? new(null, null, null, null, true, null);
        v.Check(smtp.Port is null or > 0 and < 65536, "smtp.port", "Geçerli bir port girin.");
        var host = v.Optional("smtp.host", smtp.Host, 200);
        r.Smtp = new SmtpSettings
        {
            Host = host, Port = smtp.Port, UserName = v.Optional("smtp.userName", smtp.UserName, 200), UseSsl = smtp.UseSsl,
            FromAddress = string.IsNullOrWhiteSpace(smtp.FromAddress) ? null : v.Email("smtp.fromAddress", smtp.FromAddress),
            // Sunucu değişince kayıtlı şifre taşınmaz; aksi halde şifre başka bir sunucuya gönderilebilirdi.
            PasswordCipher = host is null ? null : !string.IsNullOrEmpty(smtp.Password) ? secrets.Encrypt(smtp.Password) : host == r.Smtp.Host ? r.Smtp.PasswordCipher : null
        };
        var sms = input.Sms ?? new(null, null, null);
        var code = v.Optional("sms.userCode", sms.UserCode, 100);
        r.Sms = new SmsSettings
        {
            Header = v.Optional("sms.header", sms.Header, 50), UserCode = code,
            PasswordCipher = code is null ? null : string.IsNullOrEmpty(sms.Password) ? r.Sms.PasswordCipher : secrets.Encrypt(sms.Password)
        };
    }

    private static ResellerDto ToDto(Reseller r) => new(r.Id, r.Name, r.Type, r.AccountType, r.ParentId, r.IsActive, r.CityId, r.DistrictId, r.Address, r.Website,
        r.MinistryDocumentNo, r.ContactName, r.ContactEmail, r.ContactPhone,
        new(r.Smtp.Host, r.Smtp.Port, r.Smtp.UserName, r.Smtp.PasswordCipher is not null, r.Smtp.UseSsl, r.Smtp.FromAddress),
        new(r.Sms.Header, r.Sms.UserCode, r.Sms.PasswordCipher is not null), r.Logo is not null);
}
