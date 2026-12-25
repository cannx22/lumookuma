using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Locations;
using Lumo.Core.Metering;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Properties;

/// <param name="ReadCount">Bu dönem okunmuş ve son denemesi başarısız olmayan sayaç (ana sayfadaki okuma oranıyla aynı tanım).</param>
public sealed record BuildingListItem(Guid Id, string Name, int CityId, int? DistrictId, int FlatCount, int MeterCount, int ReadCount, int ProblemCount, int InvoiceDay, int? ReadingEveryDays, int ModemCount, int ModemsOnline, string? ModemImei, bool ModemWaiting);
/// <summary>"Binalar" listesinin satırı: ya tek bina ya da blokları içinde bir site.</summary>
public sealed record PropertyListItem(Guid Id, bool IsSite, string Name, int CityId, int? DistrictId, int FlatCount, int MeterCount, int ReadCount, int ProblemCount, int ModemCount, int ModemsOnline, BuildingListItem? Building, IReadOnlyList<BuildingListItem> Blocks);
/// <summary>Seçim listeleri için: "Işık Sitesi, A Blok" veya "Çınar Apartmanı".</summary>
public sealed record BuildingOption(Guid Id, string Name, Guid? SiteId, string? SiteName, bool HasModem);
public sealed record SiteDto(Guid Id, string Name, int CityId, int? DistrictId, string? Address, IReadOnlyList<BuildingListItem> Blocks);
public sealed record SaveSite(string? Name, int CityId, int? DistrictId, string? Address);
public sealed record BuildingDto(Guid Id, Guid? SiteId, string? SiteName, string Name, int CityId, int? DistrictId, string? Address, int LowerCalorificValue, int WaterTemperature,
    decimal GasUnitPrice, decimal WaterUnitPrice, decimal ServiceFee, int ManipulationRate, int SharedRate, int InvoiceDay, int? ReadingEveryDays, bool ResetViaNetworkLayer, int FlatCount, int MeterCount);
/// <param name="Floors">Doluysa bina açılırken her kata <paramref name="FlatsPerFloor"/> daire eklenir (yalnızca yeni binada).</param>
public sealed record SaveBuilding(Guid? SiteId, string? Name, int CityId, int? DistrictId, string? Address, int LowerCalorificValue, int WaterTemperature,
    decimal GasUnitPrice, decimal WaterUnitPrice, decimal ServiceFee, int ManipulationRate, int SharedRate, int InvoiceDay, int? ReadingEveryDays, bool ResetViaNetworkLayer,
    int? Floors, int? FlatsPerFloor, float? FlatArea);

public sealed class PropertyService(AppDb db, CurrentUser current, PackageService packages, RecordCloser closer, TimeProvider clock)
{
    public async Task<Page<PropertyListItem>> ListAsync(PageQuery q, CancellationToken ct)
    {
        var sites = db.Sites.AsQueryable();
        var singles = db.Buildings.Where(x => x.SiteId == null);
        if (q.Term.Length > 0)
        {
            // Blok adı arandığında bağlı olduğu site bulunur.
            sites = sites.Where(x => x.SearchText.Contains(q.Term) || db.Buildings.Any(b => b.SiteId == x.Id && b.SearchText.Contains(q.Term)));
            singles = singles.Where(x => x.SearchText.Contains(q.Term));
        }
        var all = sites.Select(x => new { x.Id, IsSite = true, x.Name, x.CityId, x.DistrictId }).Concat(singles.Select(x => new { x.Id, IsSite = false, x.Name, x.CityId, x.DistrictId }));
        var total = await all.CountAsync(ct);
        var page = await all.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip(q.Skip).Take(q.Take).ToListAsync(ct);
        var ids = page.Select(x => x.Id).ToList();
        var buildings = await ItemsAsync(db.Buildings.Where(x => ids.Contains(x.Id) || ids.Contains(x.SiteId!.Value)), ct);
        return new(page.Select(x =>
        {
            var own = buildings.Where(b => x.IsSite ? b.SiteId == x.Id : b.Item.Id == x.Id).Select(b => b.Item).ToList();
            return new PropertyListItem(x.Id, x.IsSite, x.Name, x.CityId, x.DistrictId, own.Sum(b => b.FlatCount), own.Sum(b => b.MeterCount), own.Sum(b => b.ReadCount), own.Sum(b => b.ProblemCount), own.Sum(b => b.ModemCount), own.Sum(b => b.ModemsOnline),
                x.IsSite ? null : own.FirstOrDefault(), x.IsSite ? own : []);
        }).ToList(), total);
    }

    public async Task<IReadOnlyList<BuildingOption>> OptionsAsync(CancellationToken ct) =>
        await db.Buildings.OrderBy(x => x.Site!.Name ?? x.Name).ThenBy(x => x.Name).Select(x => new BuildingOption(x.Id, x.Name, x.SiteId, x.Site!.Name, db.Modems.Any(m => m.BuildingId == x.Id))).ToListAsync(ct);

    private async Task<List<(Guid? SiteId, BuildingListItem Item)>> ItemsAsync(IQueryable<Building> query, CancellationToken ct)
    {
        var online = clock.GetUtcNow().UtcDateTime - Modem.OnlineFor;
        return (await query.OrderBy(x => x.Name).Select(x => new
        {
            x.SiteId, x.Id, x.Name, x.CityId, x.DistrictId, x.InvoiceDay, x.ReadingEveryDays, Flats = x.Flats.Count(f => f.DeletedAt == null),
            Meters = db.Meters.Count(m => m.BuildingId == x.Id), Read = db.Meters.Count(m => m.BuildingId == x.Id && !m.IsDefective && m.TermLastReadingAt != null), Problems = db.Meters.Count(m => m.BuildingId == x.Id && m.IsDefective),
            Modems = db.Modems.Count(m => m.BuildingId == x.Id), Online = db.Modems.Count(m => m.BuildingId == x.Id && m.HeartbeatAt > online),
            Modem = db.Modems.Where(m => m.BuildingId == x.Id).OrderByDescending(m => m.HeartbeatAt > online).ThenBy(m => m.CreatedAt).Select(m => new { m.Imei, Waiting = m.ActivatedAt == null }).FirstOrDefault()
        }).ToListAsync(ct)).Select(x => (x.SiteId, new BuildingListItem(x.Id, x.Name, x.CityId, x.DistrictId, x.Flats, x.Meters, x.Read, x.Problems, x.InvoiceDay, x.ReadingEveryDays, x.Modems, x.Online, x.Modem?.Imei, x.Modem?.Waiting ?? false))).ToList();
    }

    public async Task<SiteDto> GetSiteAsync(Guid id, CancellationToken ct)
    {
        var s = await FindSiteAsync(id, ct);
        return new(s.Id, s.Name, s.CityId, s.DistrictId, s.Address, (await ItemsAsync(db.Buildings.Where(x => x.SiteId == id), ct)).Select(x => x.Item).ToList());
    }

    public async Task<Guid> CreateSiteAsync(SaveSite input, CancellationToken ct)
    {
        var site = new Site { ResellerId = current.RequireReseller(), Name = "" };
        await ApplyAsync(site, input, ct);
        db.Add(site);
        db.Audit("site.create", site.Id, site.Name);
        await db.SaveChangesAsync(ct);
        return site.Id;
    }

    public async Task UpdateSiteAsync(Guid id, SaveSite input, CancellationToken ct)
    {
        var site = await FindSiteAsync(id, ct);
        await ApplyAsync(site, input, ct);
        db.Audit("site.update", id, site.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteSiteAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var site = await FindSiteAsync(id, ct);
        await closer.CloseBuildingsAsync(await db.Buildings.Where(x => x.SiteId == id).ToListAsync(ct), ct);
        site.DeletedAt = DateTime.UtcNow;
        db.Audit("site.delete", id, site.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<BuildingDto> GetAsync(Guid id, CancellationToken ct) =>
        await db.Buildings.Where(x => x.Id == id).Select(x => new BuildingDto(x.Id, x.SiteId, x.Site!.Name, x.Name, x.CityId, x.DistrictId, x.Address, x.LowerCalorificValue, x.WaterTemperature,
            x.GasUnitPrice, x.WaterUnitPrice, x.ServiceFee, x.ManipulationRate, x.SharedRate, x.InvoiceDay, x.ReadingEveryDays, x.ResetViaNetworkLayer,
            db.Flats.Count(f => f.BuildingId == x.Id), db.Meters.Count(m => m.BuildingId == x.Id))).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Bina");

    public async Task<Guid> CreateAsync(SaveBuilding input, CancellationToken ct)
    {
        var reseller = current.RequireReseller();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = new Building { ResellerId = reseller, Name = "" };
        var v = new Validator();
        if (input.Floors is not null || input.FlatsPerFloor is not null)
        {
            v.Check(input.Floors is > 0 and <= 100, "floors", "1 ile 100 arasında olmalıdır.");
            v.Check(input.FlatsPerFloor is > 0 and <= 50, "flatsPerFloor", "1 ile 50 arasında olmalıdır.");
            v.Check(input.FlatArea is > 0 and <= 100_000, "flatArea", "Daire alanını girin.");
        }
        b.SiteId = input.SiteId;
        await ApplyAsync(b, input, v, ct);
        await packages.RequireRoomAsync(reseller, 1, 0, ct);
        db.Add(b);
        for (var n = 0; n < (input.Floors ?? 0) * (input.FlatsPerFloor ?? 0); n++)
            b.Flats.Add(new Flat { ResellerId = reseller, BuildingId = b.Id, Number = (n + 1).ToString(), Floor = n / input.FlatsPerFloor!.Value + 1, FloorArea = input.FlatArea!.Value });
        db.Audit("building.create", b.Id, b.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return b.Id;
    }

    public async Task UpdateAsync(Guid id, SaveBuilding input, CancellationToken ct)
    {
        var b = await db.Buildings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Bina");
        b.SiteId = input.SiteId;
        await ApplyAsync(b, input, new Validator(), ct);
        db.Audit("building.update", id, b.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await db.Buildings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Bina");
        await closer.CloseBuildingsAsync([b], ct);
        db.Audit("building.delete", id, b.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Site> FindSiteAsync(Guid id, CancellationToken ct) => await db.Sites.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Site");

    private async Task ApplyAsync(Site s, SaveSite input, CancellationToken ct)
    {
        var v = new Validator();
        s.Name = v.Required("name", input.Name, 100, 2);
        (s.CityId, s.DistrictId) = Place(v, input.CityId, input.DistrictId);
        s.Address = v.Optional("address", input.Address, 500);
        v.Check(!await db.Sites.AnyAsync(x => x.Name == s.Name && x.Id != s.Id, ct), "name", "Bu isimde bir siteniz zaten var.");
        v.ThrowIfInvalid();
    }

    private async Task ApplyAsync(Building b, SaveBuilding input, Validator v, CancellationToken ct)
    {
        if (b.SiteId is { } siteId && !await db.Sites.AnyAsync(x => x.Id == siteId, ct)) throw AppException.NotFound("Site");
        b.Name = v.Required("name", input.Name, 100);
        (b.CityId, b.DistrictId) = Place(v, input.CityId, input.DistrictId);
        b.Address = v.Optional("address", input.Address, 500);
        v.Check(input.LowerCalorificValue is > 0 and <= 100_000, "lowerCalorificValue", "Sıfırdan büyük bir değer girin.");
        v.Check(input.WaterTemperature is > 10 and <= 100, "waterTemperature", "11 ile 100 arasında olmalıdır.");
        v.Check(input.GasUnitPrice is >= 0 and < 1_000_000, "gasUnitPrice", "Geçerli bir tutar girin.");
        v.Check(input.WaterUnitPrice is >= 0 and < 1_000_000, "waterUnitPrice", "Geçerli bir tutar girin.");
        v.Check(input.ServiceFee is >= 0 and < 1_000_000, "serviceFee", "Geçerli bir tutar girin.");
        v.Check(input.ManipulationRate is >= 0 and <= 100, "manipulationRate", "0 ile 100 arasında olmalıdır.");
        v.Check(input.SharedRate is >= 0 and <= 100, "sharedRate", "0 ile 100 arasında olmalıdır.");
        v.Check(input.InvoiceDay is >= 1 and <= 31, "invoiceDay", "1 ile 31 arasında olmalıdır.");
        v.Check(input.ReadingEveryDays is null or (>= 1 and <= 31), "readingEveryDays", "1 ile 31 arasında olmalıdır.");
        v.Check(!await db.Buildings.AnyAsync(x => x.SiteId == b.SiteId && x.Name == b.Name && x.Id != b.Id, ct), "name", b.SiteId is null ? "Bu isimde bir binanız zaten var." : "Bu sitede aynı isimde bir blok var.");
        v.ThrowIfInvalid();
        (b.LowerCalorificValue, b.WaterTemperature, b.GasUnitPrice, b.WaterUnitPrice, b.ServiceFee) = (input.LowerCalorificValue, input.WaterTemperature, input.GasUnitPrice, input.WaterUnitPrice, input.ServiceFee);
        (b.ManipulationRate, b.SharedRate, b.InvoiceDay, b.ReadingEveryDays, b.ResetViaNetworkLayer) = (input.ManipulationRate, input.SharedRate, input.InvoiceDay, input.ReadingEveryDays, input.ResetViaNetworkLayer);
    }

    private static (int, int?) Place(Validator v, int cityId, int? districtId)
    {
        v.Check(Turkiye.Find(cityId) is not null, "cityId", "İl seçin.");
        v.Check(Turkiye.Find(cityId) is null || Turkiye.IsValid(cityId, districtId), "districtId", "Seçilen ilçe bu ile ait değil.");
        return (cityId, districtId);
    }
}
