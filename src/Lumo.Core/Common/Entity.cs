namespace Lumo.Core.Common;

public abstract class Entity
{
    /// <summary>Değişmeyen iç kimlik. İlişkiler yalnızca bununla kurulur; IMEI, sayaç no gibi değerlerle asla kurulmaz.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public DateTime CreatedAt { get; set; }
}

/// <summary>Bir bayiye ait kayıt. DbContext bu kayıtlara bayi filtresini ve yazma korumasını otomatik uygular.</summary>
public interface IResellerOwned
{
    Guid ResellerId { get; }
}

public interface ISoftDelete
{
    DateTime? DeletedAt { get; set; }
}
