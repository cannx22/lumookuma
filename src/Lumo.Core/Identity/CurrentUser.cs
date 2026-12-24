using Lumo.Core.Common;

namespace Lumo.Core.Identity;

public sealed record ResellerIdentity(Guid Id, string Name, bool IsActive, bool Approved, DateTime? LogoUpdatedAt);

/// <summary>İsteği yapan kullanıcı. Yetkiler her istekte veritabanından okunur; değişiklik anında geçerli olur.</summary>
public sealed class CurrentUser
{
    public bool IsAuthenticated { get; private set; }
    public Guid UserId { get; private set; }
    public Guid SessionId { get; private set; }
    public UserKind Kind { get; private set; }
    public string FullName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public bool MustChangePassword { get; private set; }
    /// <summary>Tüm yetkilere sahip "Yönetici" rolü.</summary>
    public bool IsFullAccess { get; private set; }
    public Guid? ResellerId { get; private set; }
    public string? ResellerName { get; private set; }
    /// <summary>Logo yoksa boştur; logo değişince değişir (tarayıcı önbelleği için).</summary>
    public string? LogoVersion { get; private set; }
    /// <summary>Sistem yöneticisi bir bayi hesabına geçmiş durumda.</summary>
    public bool IsActing { get; private set; }
    /// <summary>Bayi hesapları arasında geçebilir. Bir bayi hesabındayken yetkiler bayininkidir; bu bilgi yöneticinin kendi rolünden gelir.</summary>
    public bool CanSwitch { get; private set; }
    public IReadOnlySet<string> Permissions { get; private set; } = new HashSet<string>();

    public Guid RequireReseller() => ResellerId ?? throw AppException.Rule("no_reseller", "Bu işlem için önce bir bayi hesabına geçin.");

    public bool Has(string permission) => Permissions.Contains(permission);

    public void Set(Session s, IReadOnlySet<string> permissions, bool fullAccess, ResellerIdentity? reseller, bool acting, bool canSwitch)
    {
        (IsAuthenticated, UserId, SessionId, Kind) = (true, s.UserId, s.Id, s.User.Kind);
        (FullName, Email, MustChangePassword) = (s.User.FullName, s.User.Email, s.User.MustChangePassword);
        (Permissions, IsFullAccess, ResellerId, ResellerName, IsActing) = (permissions, fullAccess, reseller?.Id, reseller?.Name, acting);
        LogoVersion = reseller?.LogoUpdatedAt?.Ticks.ToString();
        CanSwitch = canSwitch;
    }

    /// <summary>Kimse kendisinde olmayan bir yetkiyi başkasına veremez veya kendinden yetkili birini yönetemez.</summary>
    public void RequireCanManage(Role role)
    {
        if (IsFullAccess) return;
        if (role.IsSystem || role.Permissions.Any(p => !Has(p.Permission)))
            throw new AppException(403, "higher_role", "Kendi yetkilerinizden fazlasına sahip bir rolü veya kullanıcıyı yönetemezsiniz.");
    }
}
