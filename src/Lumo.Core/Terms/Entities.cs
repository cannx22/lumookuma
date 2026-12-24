using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Properties;

namespace Lumo.Core.Terms;

/// <summary>Bir binanın fatura dönemi. Onaylanana kadar silinebilir; onay sayaçların endeksini yeni döneme devreder.</summary>
public class BillingTerm : Entity, IResellerOwned, ISoftDelete, ISearchable
{
    public Guid ResellerId { get; init; }
    public Guid BuildingId { get; init; }
    // Bina adı o günkü haliyle saklanır; bina silinse de eski dönem ve faturaları görülür.
    public required string BuildingName { get; init; }
    public Guid? SiteId { get; init; }
    public string? SiteName { get; init; }
    /// <summary>Site ekranından birlikte oluşturulan dönemler aynı değeri taşır.</summary>
    public Guid? GroupId { get; init; }
    public required string Name { get; init; }
    public TermType Type { get; init; }
    public GasPriceType GasPriceType { get; init; }
    public DateTime StartsAt { get; init; }
    public DateTime EndsAt { get; init; }
    public DateOnly? BillDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public required BillingParameters Parameters { get; init; }
    public required BillingSummary Summary { get; init; }
    /// <summary>Şebeke suyu faturası; yalnızca bilgi olarak saklanır, hesaba girmez.</summary>
    public decimal? WaterInvoiceAmount { get; init; }
    /// <summary>Hesapta kullanılan gaz birim fiyatı.</summary>
    public decimal GasUnitPrice { get; init; }
    public decimal InvoiceTotal { get; init; }
    public decimal UninvoicedExtraCosts { get; init; }
    public decimal UndistributedExemptions { get; init; }
    public string? Description { get; init; }
    public string? Reminder { get; init; }
    public IReadOnlyList<TermExtraCost> ExtraCosts { get; init; } = [];
    public Guid? CreatedBy { get; init; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? DeletedAt { get; set; }
    public uint Version { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [SiteName, BuildingName, Name];
    public List<TermInvoice> Invoices { get; } = [];
    public List<TermMeter> Meters { get; } = [];
}

public sealed record TermExtraCost(Guid Id, string Description, decimal Amount, ExtraCostSharing Sharing, bool IsRecurring);

/// <summary>Dairenin faturası. Daire bilgileri o günkü haliyle saklanır; daire sonradan değişse veya silinse de fatura değişmez.</summary>
public class TermInvoice : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid TermId { get; init; }
    public Guid FlatId { get; init; }
    public int SubscriberNo { get; init; }
    public required string FlatNumber { get; init; }
    public required string SortKey { get; init; }
    public FlatType FlatType { get; init; }
    public float FloorArea { get; init; }
    public string? OccupantName { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public decimal Total { get; init; }
    public required Invoice Detail { get; init; }
}

/// <summary>Sayacın dönemdeki kullanımı. Onay geri alınırken sayaç buradaki haline döner.</summary>
public class TermMeter : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid TermId { get; init; }
    public Guid MeterId { get; init; }
    public Guid FlatId { get; init; }
    public required string Number { get; init; }
    public MeterType Type { get; init; }
    public double? FirstIndex { get; init; }
    public double? LastIndex { get; init; }
    public double CarriedUsage { get; init; }
    public DateTime? FirstReadingAt { get; init; }
    public DateTime? LastReadingAt { get; init; }
    public bool IsDefective { get; init; }
    public SharingType Sharing { get; init; }
    public int? ManipulationRate { get; init; }
    public bool IsExempt { get; init; }
    public decimal? ExemptAmount { get; init; }
    public double Usage => LastIndex is { } l && FirstIndex is { } f && l - f + CarriedUsage >= 0 ? l - f + CarriedUsage : 0;
}

/// <summary>Binaya ait, dairelere bölünen gider (asansör bakımı gibi). Tekrarlanmayan gider onaylanan ilk dönemde kapanır.</summary>
public class ExtraCost : Entity, IResellerOwned, ISoftDelete
{
    public Guid ResellerId { get; init; }
    public Guid BuildingId { get; init; }
    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public ExtraCostSharing Sharing { get; set; }
    public bool IsRecurring { get; set; }
    public bool IsEnabled { get; set; } = true;
    /// <summary>Boşsa binadaki tüm daireler; sonradan eklenen daireler de girer.</summary>
    public List<Guid> FlatIds { get; set; } = [];
    public DateTime? DeletedAt { get; set; }
}
