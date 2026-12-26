using Lumo.Core.Common;
using Lumo.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Identity;

public sealed record UserDto(Guid Id, string FullName, string Email, string? Phone, Guid RoleId, string RoleName, bool IsActive, bool MustChangePassword, DateTime? LastLoginAt, DateTime CreatedAt);
public sealed record SaveUser(string? FullName, string? Email, string? Phone, Guid RoleId, bool IsActive = true);
public sealed record CreatedUser(Guid Id, string TemporaryPassword);

/// <summary>Bayi kullanıcısı kendi bayisinin, sistem yöneticisi diğer sistem yöneticilerinin kullanıcılarını yönetir.</summary>
public sealed class UserService(AppDb db, CurrentUser current, AuthService auth)
{
    private IQueryable<User> Mine => db.Users.Where(x => x.ResellerId == current.ResellerId);

    public async Task<Page<UserDto>> ListAsync(PageQuery q, CancellationToken ct)
    {
        var query = Mine;
        if (q.Term.Length > 0) query = query.Where(x => x.SearchText.Contains(q.Term));
        return new(await query.OrderBy(x => x.FullName).ThenBy(x => x.Id).Skip(q.Skip).Take(q.Take)
            .Select(x => new UserDto(x.Id, x.FullName, x.Email, x.Phone, x.RoleId, x.Role.Name, x.IsActive, x.MustChangePassword, x.LastLoginAt, x.CreatedAt)).ToListAsync(ct),
            await query.CountAsync(ct));
    }

    public async Task<CreatedUser> CreateAsync(SaveUser input, CancellationToken ct)
    {
        var (name, mail, phone) = await ValidateAsync(input, null, ct);
        var role = await FindRoleAsync(input.RoleId, ct);
        var password = Passwords.Generate();
        var user = new User
        {
            Kind = current.ResellerId is null ? UserKind.Admin : UserKind.Reseller, ResellerId = current.ResellerId, RoleId = role.Id,
            FullName = name, Email = mail, Phone = phone, IsActive = input.IsActive, PasswordHash = Passwords.Hash(password), MustChangePassword = true
        };
        db.Users.Add(user);
        db.Audit("user.create", user.Id, mail);
        auth.SendWelcome(user);
        await db.SaveChangesAsync(ct);
        return new(user.Id, password);
    }

    public async Task UpdateAsync(Guid id, SaveUser input, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        var (name, mail, phone) = await ValidateAsync(input, id, ct);
        if (id == current.UserId && (input.RoleId != user.RoleId || !input.IsActive))
            throw AppException.Rule("self_change", "Kendi rolünüzü değiştiremez veya hesabınızı kapatamazsınız.");
        if (input.RoleId != user.RoleId) user.RoleId = (await FindRoleAsync(input.RoleId, ct)).Id;
        // Bayinin yetkili kişisi bu kullanıcıysa oradaki bilgiler de değişir (ResellerService.SyncManagerAsync). Bayide telefon zorunludur; boş veya eksikse eskisi kalır.
        if (user.Role.IsSystem && await db.Resellers.FirstOrDefaultAsync(x => x.Id == user.ResellerId && x.ContactEmail == user.Email, ct) is { } reseller)
            (reseller.ContactName, reseller.ContactEmail, reseller.ContactPhone) = (name, mail, phone is { Length: >= 7 } ? phone : reseller.ContactPhone);
        if (mail != user.Email) db.PasswordResetTokens.RemoveRange(await db.PasswordResetTokens.Where(x => x.UserId == id).ToListAsync(ct));
        (user.FullName, user.Email, user.Phone, user.IsActive) = (name, mail, phone, input.IsActive);
        db.Audit("user.update", id, mail);
        await db.SaveChangesAsync(ct);
        if (!user.IsActive) await db.Sessions.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
    }

    public async Task SetPasswordAsync(Guid id, string? password, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        if (id == current.UserId) throw AppException.Rule("self_change", "Kendi şifrenizi \"Şifre değiştir\" ekranından değiştirin.");
        var v = new Validator();
        Passwords.Check(v, "password", password);
        v.ThrowIfInvalid();
        db.Audit("user.set-password", id, user.Email);
        await db.SaveChangesAsync(ct);
        await auth.SetPasswordAsync(id, password!, mustChange: true, keepSession: null, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        if (id == current.UserId) throw AppException.Rule("self_change", "Kendi hesabınızı silemezsiniz.");
        user.DeletedAt = DateTime.UtcNow;
        user.IsActive = false;
        db.Audit("user.delete", id, user.Email);
        await db.SaveChangesAsync(ct);
        await db.Sessions.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
    }

    private async Task<User> FindManageableAsync(Guid id, CancellationToken ct)
    {
        var user = await Mine.Include(x => x.Role).ThenInclude(x => x.Permissions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Kullanıcı");
        current.RequireCanManage(user.Role);
        return user;
    }

    private async Task<Role> FindRoleAsync(Guid id, CancellationToken ct)
    {
        var role = await db.Roles.Include(x => x.Permissions).FirstOrDefaultAsync(x => x.Id == id && x.ResellerId == current.ResellerId, ct)
                   ?? throw new AppException(400, "validation", "Lütfen işaretli alanları kontrol edin.") { Fields = new() { ["roleId"] = "Geçerli bir rol seçin." } };
        current.RequireCanManage(role);
        return role;
    }

    private async Task<(string, string, string?)> ValidateAsync(SaveUser input, Guid? id, CancellationToken ct)
    {
        var v = new Validator();
        var name = v.Required("fullName", input.FullName, 150, 3);
        var mail = v.Email("email", input.Email);
        var phone = v.Optional("phone", input.Phone, 30);
        v.ThrowIfInvalid();
        // E-posta tüm sistemde tekil olduğundan bu kontrol bilerek kapsam dışına bakar; sahibini açıklamaz.
        v.Check(!await db.Users.IgnoreQueryFilters().AnyAsync(x => x.Email == mail && x.DeletedAt == null && x.Id != id, ct), "email", "Bu e-posta adresi kullanılamaz.");
        v.ThrowIfInvalid();
        return (name, mail, phone);
    }
}
