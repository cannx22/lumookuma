using Lumo.Billing;
using Lumo.Core.Common;

namespace Lumo.Core.Properties;

/// <summary>Birden çok bloktan oluşan site. Her blok ayrı bir <see cref="Building"/>'dir.</summary>
public class Site : Entity, IResellerOwned, ISoftDelete, ISearchable
{
    public Guid ResellerId { get; init; }
    public required string Name { get; set; }
    public int CityId { get; set; }
    public int? DistrictId { get; set; }
    public string? Address { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [Name, Locations.Turkiye.Find(CityId)?.Name, Address];
}

/// <summary>Tek bina veya sitedeki bir blok.</summary>
public class Building : Entity, IResellerOwned, ISoftDelete, ISearchable
{
    public Guid ResellerId { get; init; }
    public Guid? SiteId { get; set; }
    public Site? Site { get; set; }
    public required string Name { get; set; }
    public int CityId { get; set; }
    public int? DistrictId { get; set; }
    public string? Address { get; set; }

    // Dönem oluştururken öneri olarak gelen değerler. Dönem oluşunca son kullanılanlar buraya yazılır.
    public int LowerCalorificValue { get; set; } = 8250;
    public int WaterTemperature { get; set; } = 50;
    public decimal GasUnitPrice { get; set; }
    public decimal WaterUnitPrice { get; set; }
    public decimal ServiceFee { get; set; }
    public int ManipulationRate { get; set; }
    public int SharedRate { get; set; } = 30;

    /// <summary>Ayın kaçıncı günü fatura dönemi biter; o gün otomatik okuma yapılır.</summary>
    public int InvoiceDay { get; set; } = 1;
    /// <summary>Kaç günde bir otomatik okunur. Boşsa otomatik okuma yoktur.</summary>
    public int? ReadingEveryDays { get; set; }
    public DateOnly? LastAutoReadOn { get; set; }
    /// <summary>Bazı hatlarda sayaç seçimi sıfırlama komutu 0xFE yerine 0xFD adresine gönderilmelidir.</summary>
    public bool ResetViaNetworkLayer { get; set; }

    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [Name, Locations.Turkiye.Find(CityId)?.Name, Address];
    public List<Flat> Flats { get; } = [];
}

public enum FlatType { Shop = 0, Flat = 1, Caretaker = 2 }

public class Flat : Entity, IResellerOwned, ISoftDelete, ISearchable
{
    public Guid ResellerId { get; init; }
    public Guid BuildingId { get; init; }
    public Building Building { get; set; } = null!;
    /// <summary>Faturada görünen değişmez abone numarası. Veritabanı verir.</summary>
    public int SubscriberNo { get; init; }
    public required string Number { get; set; }
    /// <summary>"2" dairesinin "10"dan önce gelmesi için.</summary>
    public string SortKey { get; private set; } = "";
    public FlatType Type { get; set; } = FlatType.Flat;
    public float FloorArea { get; set; }
    public int? Floor { get; set; }
    public string? Facade { get; set; }
    public string? OccupantName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool PhoneConsent { get; set; }
    public bool EmailConsent { get; set; }
    public bool IsManager { get; set; }
    public bool IsIncludedInShared { get; set; } = true;
    public bool IsServiceFeeExempt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public List<Metering.Meter> Meters { get; } = [];

    public IEnumerable<string?> SearchParts()
    {
        SortKey = MakeSortKey(Number);
        return [Number, OccupantName, Phone, Email, SubscriberNo == 0 ? null : SubscriberNo.ToString()];
    }

    public static string MakeSortKey(string number) => System.Text.RegularExpressions.Regex.Replace(SearchFold.Fold(number), "[0-9]+", m => m.Value.TrimStart('0').PadLeft(8, '0'));
}
