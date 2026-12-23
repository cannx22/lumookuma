using Lumo.Core.Common;
using Lumo.Core.Resellers;

namespace Lumo.Core.Identity;

/// <summary>
/// Kullanıcı türü açıkça saklanır. "Bayisi yoksa yöneticidir" çıkarımı YAPILMAZ:
/// eski sistemde bayisi silinen kullanıcı bu yüzden süper yöneticiye dönüşüyordu.
/// </summary>
public enum UserKind { Admin = 1, Reseller = 2 }

public class User : Entity, ISoftDelete, ISearchable
{
    public UserKind Kind { get; init; }
    public Guid? ResellerId { get; init; }
    public Reseller? Reseller { get; init; }
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public required string Email { get; set; }
    public required string FullName { get; set; }
    public string? Phone { get; set; }
    public required string PasswordHash { get; set; }
    public bool MustChangePassword { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [FullName, Email, Phone];
}

public class Role : Entity
{
    /// <summary>null: sistem yöneticisi rolü.</summary>
    public Guid? ResellerId { get; init; }
    public required string Name { get; set; }
    /// <summary>Kurulumla gelen "Yönetici" rolü: her zaman tüm yetkilere sahiptir, değiştirilemez ve silinemez.</summary>
    public bool IsSystem { get; init; }
    public List<RolePermission> Permissions { get; set; } = [];
}

public class RolePermission
{
    public Guid RoleId { get; init; }
    public required string Permission { get; init; }
}

/// <summary>Sunucu tarafı oturum. Tarayıcıda çerez, ileride mobil uygulamada Bearer olarak aynı anahtar kullanılır.</summary>
public class Session : Entity
{
    public Guid UserId { get; init; }
    public User User { get; init; } = null!;
    public required byte[] TokenHash { get; init; }
    public DateTime ExpiresAt { get; set; }
    public bool Persistent { get; init; }
    /// <summary>Sistem yöneticisinin geçiş yaptığı bayi.</summary>
    public Guid? ActingResellerId { get; set; }
    public string? UserAgent { get; init; }
}

public class PasswordResetToken : Entity
{
    public Guid UserId { get; init; }
    public User User { get; init; } = null!;
    public required byte[] TokenHash { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? UsedAt { get; set; }
}

public class AuditLog : Entity
{
    public Guid? ResellerId { get; init; }
    public Guid? UserId { get; init; }
    public required string Action { get; init; }
    public Guid? TargetId { get; init; }
    public string? Detail { get; init; }
}
