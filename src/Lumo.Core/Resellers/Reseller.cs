using Lumo.Core.Common;

namespace Lumo.Core.Resellers;

public enum ResellerType { Distributor = 1, Main = 2, Sub = 3 }
public enum AccountType { SoleProprietorship = 1, LimitedCompany = 2 }

public class Reseller : Entity, ISoftDelete, ISearchable
{
    public required string Name { get; set; }
    public ResellerType Type { get; set; }
    public AccountType AccountType { get; set; }
    /// <summary>Bilgi amaçlı bağ. Üst bayiye alt bayinin verisini görme hakkı VERMEZ.</summary>
    public Guid? ParentId { get; set; }
    public Reseller? Parent { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Firma hesabı kendisi açtıysa yönetici onaylayana kadar boştur ve kimse giriş yapamaz.</summary>
    public DateTime? ApprovedAt { get; set; }
    public int CityId { get; set; }
    public int? DistrictId { get; set; }
    public required string Address { get; set; }
    public string? Website { get; set; }
    public string? MinistryDocumentNo { get; set; }
    public required string ContactName { get; set; }
    public required string ContactEmail { get; set; }
    public required string ContactPhone { get; set; }
    public SmtpSettings Smtp { get; set; } = new();
    public SmsSettings Sms { get; set; } = new();
    public ResellerPackage Package { get; set; } = new();
    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }
    public DateTime? LogoUpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [Name, ContactName, ContactEmail, ContactPhone, Locations.Turkiye.Find(CityId)?.Name];
}

public class SmtpSettings
{
    public string? Host { get; set; }
    public int? Port { get; set; }
    public string? UserName { get; set; }
    /// <summary>SecretBox ile şifrelenmiş; API'den asla dönmez.</summary>
    public string? PasswordCipher { get; set; }
    public bool UseSsl { get; set; } = true;
    public string? FromAddress { get; set; }
}

public class SmsSettings
{
    public string? Header { get; set; }
    public string? UserCode { get; set; }
    public string? PasswordCipher { get; set; }
}
