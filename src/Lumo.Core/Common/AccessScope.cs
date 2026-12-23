namespace Lumo.Core.Common;

/// <summary>
/// İsteğin hangi bayinin verisini görebildiğini belirler. Varsayılan durum KAPALIDIR: kapsam açıkça
/// belirlenmediyse hiçbir bayi verisi görünmez ve yazılamaz.
/// </summary>
public sealed class AccessScope
{
    public bool IsAll { get; private set; }
    public Guid? ResellerId { get; private set; }
    public Guid? UserId { get; private set; }

    public void UseReseller(Guid resellerId, Guid? userId = null) => (IsAll, ResellerId, UserId) = (false, resellerId, userId);

    /// <summary>Sistem yöneticisi veya arka plan servisi.</summary>
    public void UseAll(Guid? userId = null) => (IsAll, ResellerId, UserId) = (true, null, userId);
}
