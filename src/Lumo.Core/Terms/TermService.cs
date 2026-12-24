using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Properties;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Terms;

/// <param name="WaterInvoiceAmount">Yalnızca bilgi olarak saklanır, hesaba girmez (eski sistemdeki gibi).</param>
public sealed record BuildingAmount(Guid BuildingId, decimal GasInvoiceAmount, decimal? WaterInvoiceAmount = null);
public sealed record CreateTerms(IReadOnlyList<BuildingAmount>? Buildings, string? Name, TermType Type, GasPriceType GasPriceType, DateOnly? BillDate, DateOnly? DueDate, decimal GasUnitPrice, decimal WaterUnitPrice,
    decimal ServiceFee, int ManipulationRate, int SharedRate, int WaterTemperature, int LowerCalorificValue, string? Description, string? Reminder);
public sealed record ResetTerms(IReadOnlyList<Guid>? BuildingIds, string? Name);
public sealed record TermIds(IReadOnlyList<Guid>? Ids);

/// <summary>Bu dönemde okunamamış sayaç. Paylaşım tipi seçilmişse <paramref name="IsResolved"/> olur; seçim değiştirilebilsin diye listede kalır.
/// <paramref name="NeedsSharing"/>: eski ekrandaki kural; bu dönemde hiç okunamamış kalorimetre için seçim yapılmadan dönem formu ilerlemez.</summary>
public sealed record MissingMeter(Guid Id, string Flat, FlatType FlatType, string? OccupantName, string Number, MeterType Type, double? FirstIndex, double? LastIndex, string Reason, SharingType Sharing, int? ManipulationRate, bool IsResolved, bool NeedsSharing);
/// <summary>Dönem ekranının açılış bilgisi: önerilen değerler ve okuması eksik sayaçlar.</summary>
public sealed record TermDraft(Guid BuildingId, string BuildingName, DateTime? StartsAt, string? Blocked, decimal GasUnitPrice, decimal WaterUnitPrice, decimal ServiceFee, int ManipulationRate, int SharedRate,
    int WaterTemperature, int LowerCalorificValue, int MeterCount, IReadOnlyList<MissingMeter> Missing);

public sealed record TermListItem(Guid Id, Guid BuildingId, string BuildingName, Guid? SiteId, string? SiteName, Guid? GroupId, string Name, TermType Type, DateTime StartsAt, DateTime EndsAt, DateOnly? DueDate,
    decimal InvoiceTotal, int InvoiceCount, bool IsApproved, DateTime CreatedAt);
public sealed record InvoiceDto(Guid Id, Guid FlatId, int SubscriberNo, string FlatNumber, FlatType FlatType, float FloorArea, string? OccupantName, string? Phone, decimal Total, Invoice Detail,
    IReadOnlyList<InvoiceMeterDto> Meters, IReadOnlyList<InvoiceLine> Lines, IReadOnlyList<string> Notes);
public sealed record InvoiceMeterDto(string Number, MeterType Type, double? FirstIndex, double? LastIndex, double CarriedUsage, double Usage, DateTime? FirstReadingAt, DateTime? LastReadingAt, bool IsDefective, SharingType Sharing, bool IsExempt, decimal? ExemptAmount);
public sealed record TermDto(Guid Id, Guid BuildingId, string BuildingName, Guid? SiteId, string? SiteName, string Name, TermType Type, GasPriceType GasPriceType, DateTime StartsAt, DateTime EndsAt, DateOnly? BillDate, DateOnly? DueDate,
    BillingParameters Parameters, BillingSummary Summary, decimal? WaterInvoiceAmount, decimal GasUnitPrice, decimal InvoiceTotal, decimal UninvoicedExtraCosts, decimal UndistributedExemptions, string? Description, string? Reminder,
    IReadOnlyList<TermExtraCost> ExtraCosts, DateTime? ApprovedAt, string? ApprovedBy, bool CanRevert, DateTime CreatedAt, IReadOnlyList<InvoiceDto> Invoices);

public sealed class TermService(AppDb db, CurrentUser current, TimeProvider clock)
{
    private static readonly StringComparer ByName = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Page<TermListItem>> ListAsync(PageQuery q, Guid? buildingId, Guid? siteId, bool? approved, CancellationToken ct)
    {
        var query = db.Terms.Where(x => (buildingId == null || x.BuildingId == buildingId) && (siteId == null || x.SiteId == siteId) && (approved == null || (x.ApprovedAt != null) == approved));
        if (q.Term.Length > 0) query = query.Where(x => x.SearchText.Contains(q.Term));
        var total = await query.CountAsync(ct);
        return new(await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.BuildingName).Skip(q.Skip).Take(q.Take).Select(x => new TermListItem(x.Id, x.BuildingId, x.BuildingName, x.SiteId, x.SiteName, x.GroupId, x.Name, x.Type,
            x.StartsAt, x.EndsAt, x.DueDate, x.InvoiceTotal, x.Invoices.Count, x.ApprovedAt != null, x.CreatedAt)).ToListAsync(ct), total);
    }

    public async Task<TermDto> GetAsync(Guid id, CancellationToken ct) => (await GetManyAsync([id], ct))[0];

    public async Task<IReadOnlyList<TermDto>> GetManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var terms = await db.Terms.AsNoTracking().AsSplitQuery().Where(x => ids.Contains(x.Id)).Include(x => x.Invoices).Include(x => x.Meters).ToListAsync(ct);
        if (terms.Count != ids.Distinct().Count()) throw AppException.NotFound("Dönem");
        var buildingIds = terms.Select(x => x.BuildingId).ToList();
        var approvers = terms.Select(x => x.ApprovedBy).ToList();
        var names = await db.Users.Where(x => approvers.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var last = (await db.Terms.Where(x => buildingIds.Contains(x.BuildingId)).GroupBy(x => x.BuildingId).Select(g => g.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First().Id).ToListAsync(ct)).ToHashSet();
        return terms.OrderBy(x => x.BuildingName, ByName).Select(t =>
        {
            var meters = t.Meters.ToLookup(x => x.FlatId);
            return new TermDto(t.Id, t.BuildingId, t.BuildingName, t.SiteId, t.SiteName, t.Name, t.Type, t.GasPriceType, t.StartsAt, t.EndsAt, t.BillDate, t.DueDate, t.Parameters, t.Summary, t.WaterInvoiceAmount, t.GasUnitPrice, t.InvoiceTotal,
                t.UninvoicedExtraCosts, t.UndistributedExemptions, t.Description, t.Reminder, t.ExtraCosts, t.ApprovedAt, t.ApprovedBy is { } u ? names.GetValueOrDefault(u) : null, t.ApprovedAt is not null && last.Contains(t.Id), t.CreatedAt,
                t.Invoices.OrderBy(x => x.SortKey, StringComparer.Ordinal).Select(i => new InvoiceDto(i.Id, i.FlatId, i.SubscriberNo, i.FlatNumber, i.FlatType, i.FloorArea, i.OccupantName, i.Phone, i.Total, i.Detail,
                    meters[i.FlatId].OrderBy(m => m.Type).ThenBy(m => m.Number).Select(m => new InvoiceMeterDto(m.Number, m.Type, m.FirstIndex, m.LastIndex, m.CarriedUsage, m.Usage, m.FirstReadingAt, m.LastReadingAt, m.IsDefective, m.Sharing, m.IsExempt, m.ExemptAmount)).ToList(),
                    InvoiceLines.Of(i.Detail, t.Type, t.ExtraCosts), i.Detail.Notes.Select(NoteText).ToList())).ToList());
        }).ToList();
    }

    public async Task<IReadOnlyList<TermDraft>> DraftAsync(Guid? buildingId, Guid? siteId, TermType type, CancellationToken ct)
    {
        var buildings = await db.Buildings.Where(x => buildingId != null ? x.Id == buildingId : x.SiteId == siteId && siteId != null).OrderBy(x => x.Name).ToListAsync(ct);
        if (buildings.Count == 0) throw AppException.NotFound("Bina");
        var drafts = new List<TermDraft>();
        foreach (var b in buildings)
        {
            var flats = await FlatsAsync(b.Id, ct);
            var input = Input(flats, [], type, GasPriceType.Invoiced, new());
            var types = BillingEngine.MeterTypes(type);
            var byId = flats.SelectMany(f => f.Meters.Select(m => (f, m))).ToDictionary(x => x.m.Id);
            var open = BillingEngine.MissingReadings(input).Select(m => m.Id).ToHashSet();
            var unread = input with { Flats = input.Flats.Select(f => f with { Meters = f.Meters.Select(m => m with { Sharing = SharingType.None }).ToList() }).ToList() };
            var missing = BillingEngine.MissingReadings(unread).Select(m => byId[m.Id]).Select(x => new MissingMeter(x.m.Id, x.f.Number, x.f.Type, x.f.OccupantName, x.m.Number, x.m.Type, x.m.FirstIndex, x.m.LastIndex,
                MissingReason(x.m), x.m.Sharing, x.m.ManipulationRate, !open.Contains(x.m.Id),
                x.m is { Type: MeterType.Calorimeter, Sharing: SharingType.None } && (x.m.IsDefective || x.m.TermLastReadingAt is null))).ToList();
            string? blocked = null;
            DateTime? start = null;
            if (await db.Terms.AnyAsync(x => x.BuildingId == b.Id && x.ApprovedAt == null, ct)) blocked = "Onay bekleyen bir dönem var. Önce onu onaylayın veya silin.";
            else start = await StartAsync(b.Id, flats, ct);
            drafts.Add(new(b.Id, b.Name, start, blocked, b.GasUnitPrice, b.WaterUnitPrice, b.ServiceFee, b.ManipulationRate, b.SharedRate, b.WaterTemperature, b.LowerCalorificValue, byId.Values.Count(x => types.Contains(x.m.Type)), missing));
        }
        return drafts;
    }

    /// <summary>Tek bina veya sitedeki birden çok blok için dönem açar. Ya hepsinin dönemi oluşur ya hiçbirinin.</summary>
    public async Task<IReadOnlyList<Guid>> CreateAsync(CreateTerms input, CancellationToken ct)
    {
        var v = new Validator();
        var name = v.Required("name", input.Name, 100);
        v.Check(input.Type is TermType.Winter or TermType.Summer, "type", "Dönem türü seçin.");
        v.Check(Enum.IsDefined(input.GasPriceType), "gasPriceType", "Gaz fiyatının nasıl belirleneceğini seçin.");
        v.Check(input.BillDate is not null, "billDate", "Fatura tarihini girin.");
        v.Check(input.DueDate is not null, "dueDate", "Son ödeme tarihini girin.");
        v.Check(input.DueDate is null || input.BillDate is null || input.DueDate > input.BillDate, "dueDate", "Fatura tarihinden sonra olmalıdır.");
        v.Check(input.GasPriceType != GasPriceType.Invoiced || input.GasUnitPrice is > 0 and < 1_000_000, "gasUnitPrice", "Sıfırdan büyük bir fiyat girin.");
        v.Check(input.WaterUnitPrice is >= 0 and < 1_000_000, "waterUnitPrice", "Geçerli bir tutar girin.");
        v.Check(input.ServiceFee is >= 0 and < 1_000_000, "serviceFee", "Geçerli bir tutar girin.");
        v.Check(input.ManipulationRate is >= 0 and <= 100, "manipulationRate", "0 ile 100 arasında olmalıdır.");
        v.Check(input.SharedRate is >= 0 and <= 100, "sharedRate", "0 ile 100 arasında olmalıdır.");
        v.Check(input.WaterTemperature is > 10 and <= 100, "waterTemperature", "11 ile 100 arasında olmalıdır.");
        v.Check(input.LowerCalorificValue is > 0 and <= 100_000, "lowerCalorificValue", "Sıfırdan büyük bir değer girin.");
        var (description, reminder) = (v.Optional("description", input.Description, 500), v.Optional("reminder", input.Reminder, 300));
        foreach (var b in input.Buildings ?? []) v.Check(b.GasInvoiceAmount is > 0 and < 1_000_000_000, $"gas:{b.BuildingId}", "Gaz faturası tutarını girin.");
        foreach (var b in input.Buildings ?? []) v.Check(b.WaterInvoiceAmount is null or (>= 0 and < 1_000_000_000), $"water:{b.BuildingId}", "Geçerli bir tutar girin.");
        v.ThrowIfInvalid();
        return await ForBuildingsAsync(input.Buildings!.Select(x => x.BuildingId).ToList(), async (b, group) =>
        {
            var bills = input.Buildings!.First(x => x.BuildingId == b.Id);
            var p = new BillingParameters
            {
                LowerCalorificValue = input.LowerCalorificValue, WaterTemperature = input.WaterTemperature, GasUnitPrice = input.GasPriceType == GasPriceType.Invoiced ? input.GasUnitPrice : 0,
                GasInvoiceAmount = bills.GasInvoiceAmount, WaterUnitPrice = input.WaterUnitPrice, ServiceFee = input.ServiceFee, ManipulationRate = input.ManipulationRate, SharedRate = input.SharedRate
            };
            var id = await AddTermAsync(b, group, name, input.Type, input.GasPriceType, p, input.BillDate, input.DueDate, description, reminder, ct, bills.WaterInvoiceAmount);
            // Son kullanılan değerler sonraki dönemin önerisi olur (eski sistemdeki gibi).
            if (input.GasPriceType == GasPriceType.Invoiced) b.GasUnitPrice = input.GasUnitPrice;
            (b.WaterUnitPrice, b.ServiceFee, b.ManipulationRate, b.SharedRate, b.WaterTemperature, b.LowerCalorificValue) =
                (input.WaterUnitPrice, input.ServiceFee, input.ManipulationRate, input.SharedRate, input.WaterTemperature, input.LowerCalorificValue);
            return id;
        }, ct);
    }

    /// <summary>Devir dönemi: fatura çıkarmadan endeksleri yeni döneme taşır.</summary>
    public async Task<IReadOnlyList<Guid>> CreateResetAsync(ResetTerms input, CancellationToken ct)
    {
        var v = new Validator();
        var name = v.Required("name", input.Name, 100);
        v.ThrowIfInvalid();
        return await ForBuildingsAsync(input.BuildingIds, (b, group) => AddTermAsync(b, group, name, TermType.Reset, GasPriceType.Invoiced, new(), null, null, null, null, ct), ct);
    }

    private async Task<IReadOnlyList<Guid>> ForBuildingsAsync(IReadOnlyList<Guid>? ids, Func<Building, Guid?, Task<Guid>> create, CancellationToken ct)
    {
        current.RequireReseller();
        var wanted = (ids ?? []).Distinct().ToList();
        if (wanted.Count == 0) throw AppException.Rule("no_building", "En az bir bina seçin.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Kilit sırası sabittir; aynı binaya aynı anda iki dönem açılamaz ve iki istek birbirini kilitlemez.
        foreach (var id in wanted.Order()) await db.Database.ExecuteSqlAsync($"select 1 from buildings where id = {id} for update", ct);
        var buildings = await db.Buildings.Include(x => x.Site).Where(x => wanted.Contains(x.Id)).OrderBy(x => x.Name).ToListAsync(ct);
        if (buildings.Count != wanted.Count) throw AppException.NotFound("Bina");
        if (buildings.Count > 1 && (buildings[0].SiteId is null || buildings.Any(x => x.SiteId != buildings[0].SiteId))) throw AppException.Rule("different_sites", "Birlikte yalnızca aynı sitenin blokları seçilebilir.");
        var group = buildings.Count > 1 ? Guid.CreateVersion7() : (Guid?)null;
        var created = new List<Guid>();
        var errors = new Dictionary<string, string>();
        foreach (var b in buildings)
        {
            try { created.Add(await create(b, group)); }
            catch (BillingException ex) { errors[b.Id.ToString()] = ex.Message + await MeterNamesAsync(ex.MeterIds, ct); }
            catch (AppException ex) when (ex.Status == 422) { errors[b.Id.ToString()] = ex.Message; }
        }
        if (errors.Count == 1 && buildings.Count == 1) throw AppException.Rule("term_failed", errors.Values.First());
        if (errors.Count > 0) throw new AppException(422, "term_failed", $"{errors.Count} blokta sorun var, hiçbir dönem oluşturulmadı.") { Fields = errors };
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return created;
    }

    private async Task<string> MeterNamesAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return "";
        var names = await db.Meters.Where(x => ids.Contains(x.Id)).OrderBy(x => x.Flat.SortKey).Take(8).Select(x => $"Daire {x.Flat.Number} ({x.Number})").ToListAsync(ct);
        return $" {string.Join(", ", names)}{(ids.Count > names.Count ? $" ve {ids.Count - names.Count} sayaç daha" : "")}.";
    }

    private async Task<Guid> AddTermAsync(Building b, Guid? group, string name, TermType type, GasPriceType priceType, BillingParameters p, DateOnly? billDate, DateOnly? dueDate, string? description, string? reminder, CancellationToken ct, decimal? waterInvoiceAmount = null)
    {
        if (await db.Terms.AnyAsync(x => x.BuildingId == b.Id && x.ApprovedAt == null, ct)) throw AppException.Rule("pending_term", "Onay bekleyen bir dönem var. Önce onu onaylayın veya silin.");
        var flats = await FlatsAsync(b.Id, ct);
        var costs = type == TermType.Reset ? [] : await db.ExtraCosts.AsNoTracking().Where(x => x.BuildingId == b.Id && x.IsEnabled).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var input = Input(flats, costs, type, priceType, p);
        var result = BillingEngine.Calculate(input);
        var start = await StartAsync(b.Id, flats, ct) ?? throw AppException.Rule("no_readings", "Binada henüz okuma yok. Önce sayaçları okuyun.");
        var used = input.ExtraCosts.Select(x => x.Id).ToHashSet();
        var term = new BillingTerm
        {
            ResellerId = b.ResellerId, BuildingId = b.Id, BuildingName = b.Name, SiteId = b.SiteId, SiteName = b.Site?.Name, GroupId = group, Name = name, Type = type, GasPriceType = priceType, StartsAt = start, EndsAt = Now, BillDate = billDate, DueDate = dueDate, Parameters = p, Summary = result.Summary, WaterInvoiceAmount = waterInvoiceAmount,
            GasUnitPrice = result.GasUnitPrice, InvoiceTotal = result.Invoices.Sum(x => x.Total), UninvoicedExtraCosts = result.UninvoicedExtraCosts, UndistributedExemptions = result.UndistributedExemptions,
            Description = description, Reminder = reminder, CreatedBy = current.UserId,
            ExtraCosts = costs.Where(x => used.Contains(x.Id)).Select(x => new TermExtraCost(x.Id, x.Description, x.Amount, x.Sharing, x.IsRecurring)).ToList()
        };
        var byId = flats.ToDictionary(x => x.Id);
        term.Invoices.AddRange(result.Invoices.Select(i => (i, f: byId[i.FlatId])).Select(x => new TermInvoice
        {
            ResellerId = b.ResellerId, FlatId = x.f.Id, SubscriberNo = x.f.SubscriberNo, FlatNumber = x.f.Number, SortKey = x.f.SortKey, FlatType = x.f.Type, FloorArea = x.f.FloorArea, OccupantName = x.f.OccupantName,
            Phone = x.f.Phone, Email = x.f.Email, Total = x.i.Total, Detail = x.i
        }));
        // Yalnızca bu dönem türüne giren sayaçlar saklanır ve onayda devreder.
        var types = BillingEngine.MeterTypes(type);
        term.Meters.AddRange(flats.SelectMany(f => f.Meters).Where(m => types.Contains(m.Type)).Select(m => new TermMeter
        {
            ResellerId = b.ResellerId, MeterId = m.Id, FlatId = m.FlatId, Number = m.Number, Type = m.Type, FirstIndex = m.FirstIndex, LastIndex = m.LastIndex, CarriedUsage = m.CarriedUsage,
            FirstReadingAt = m.TermFirstReadingAt ?? m.FirstReadingAt, LastReadingAt = m.TermLastReadingAt, IsDefective = m.IsDefective, Sharing = m.Sharing, ManipulationRate = m.ManipulationRate, IsExempt = m.IsExempt, ExemptAmount = m.ExemptAmount
        }));
        db.Add(term);
        db.Audit("term.create", term.Id, $"{b.Name}: {name}");
        return term.Id;
    }

    public Task ApproveAsync(TermIds input, CancellationToken ct) => ChangeAsync(input, ct, async term =>
    {
        if (term.ApprovedAt is not null) throw AppException.Conflict("already_approved", $"\"{term.Name}\" dönemi zaten onaylı.");
        var ids = term.Meters.Select(x => x.MeterId).ToList();
        var meters = await db.Meters.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        // Dönem oluşturulduktan sonra fiziksel olarak değişen sayaçlar: yeni cihazın endeksi eski cihazınkiyle ezilmez.
        var replaced = (await db.MeterReplacements.Where(x => ids.Contains(x.MeterId) && x.CreatedAt > term.CreatedAt).Select(x => x.MeterId).ToListAsync(ct)).ToHashSet();
        foreach (var usage in term.Meters)
        {
            if (!meters.TryGetValue(usage.MeterId, out var m)) continue;
            if (usage.LastIndex is { } last)
            {
                if (replaced.Contains(m.Id)) m.CarriedUsage = Math.Max(0, m.CarriedUsage - usage.Usage);
                else (m.FirstIndex, m.CarriedUsage) = (last, 0);
            }
            if (!m.SharingIsPersistent) (m.Sharing, m.ManipulationRate) = (SharingType.None, null);
            m.TermFirstReadingAt = usage.LastReadingAt ?? m.TermFirstReadingAt;
            // Dönem oluştuktan sonra gelen okuma yeni döneme aittir, korunur (dönemde hiç okunmamış sayaçta da).
            if (m.TermLastReadingAt <= usage.LastReadingAt) m.TermLastReadingAt = null;
        }
        await SetCostsAsync(term, false, ct);
        (term.ApprovedAt, term.ApprovedBy) = (Now, current.UserId);
        db.Audit("term.approve", term.Id, term.Name);
    });

    public Task RevertAsync(TermIds input, CancellationToken ct) => ChangeAsync(input, ct, async term =>
    {
        if (term.ApprovedAt is not { } approvedAt) throw AppException.Conflict("not_approved", $"\"{term.Name}\" dönemi onaylı değil.");
        if (await db.Terms.AnyAsync(x => x.BuildingId == term.BuildingId && x.CreatedAt > term.CreatedAt, ct))
            throw AppException.Rule("not_last_term", $"Yalnızca binanın son döneminin onayı geri alınabilir. \"{term.Name}\" döneminden sonra oluşturulmuş bir dönem var.");
        var ids = term.Meters.Select(x => x.MeterId).ToList();
        var meters = await db.Meters.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var replaced = (await db.MeterReplacements.Where(x => ids.Contains(x.MeterId) && x.CreatedAt > term.CreatedAt).Select(x => x.MeterId).ToListAsync(ct)).ToHashSet();
        foreach (var usage in term.Meters)
        {
            if (!meters.TryGetValue(usage.MeterId, out var m)) continue;
            if (usage.LastIndex is not null)
            {
                if (replaced.Contains(m.Id)) m.CarriedUsage += usage.Usage;
                else (m.FirstIndex, m.CarriedUsage) = (usage.FirstIndex, usage.CarriedUsage);
            }
            (m.Sharing, m.ManipulationRate) = (usage.Sharing, usage.ManipulationRate);
            m.TermFirstReadingAt = usage.FirstReadingAt;
            m.TermLastReadingAt ??= usage.LastReadingAt;
        }
        await SetCostsAsync(term, true, ct);
        (term.ApprovedAt, term.ApprovedBy) = (null, null);
        db.Audit("term.revert", term.Id, term.Name);
    });

    public Task DeleteAsync(TermIds input, CancellationToken ct) => ChangeAsync(input, ct, term =>
    {
        if (term.ApprovedAt is not null) throw AppException.Rule("approved_term", "Onaylı dönem silinemez. Önce onayını geri alın.");
        term.DeletedAt = Now;
        db.Audit("term.delete", term.Id, term.Name);
        return Task.CompletedTask;
    });

    private async Task ChangeAsync(TermIds input, CancellationToken ct, Func<BillingTerm, Task> change)
    {
        var ids = (input.Ids ?? []).Distinct().ToList();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var terms = await db.Terms.AsSplitQuery().Where(x => ids.Contains(x.Id)).Include(x => x.Meters).OrderBy(x => x.Id).ToListAsync(ct);
        if (terms.Count == 0 || terms.Count != ids.Count) throw AppException.NotFound("Dönem");
        foreach (var t in terms) await db.Database.ExecuteSqlAsync($"select 1 from buildings where id = {t.BuildingId} for update", ct);
        foreach (var t in terms) await change(t);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task SetCostsAsync(BillingTerm term, bool enabled, CancellationToken ct)
    {
        var ids = term.ExtraCosts.Where(x => !x.IsRecurring).Select(x => x.Id).ToList();
        foreach (var c in await db.ExtraCosts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)) c.IsEnabled = enabled;
    }

    private Task<List<Flat>> FlatsAsync(Guid buildingId, CancellationToken ct) => db.Flats.AsNoTracking().Where(x => x.BuildingId == buildingId).Include(x => x.Meters).OrderBy(x => x.SortKey).ToListAsync(ct);

    private BillingInput Input(List<Flat> flats, List<ExtraCost> costs, TermType type, GasPriceType priceType, BillingParameters p)
    {
        var all = flats.Select(x => x.Id).ToList();
        return new BillingInput
        {
            Term = type, GasPriceType = priceType, Parameters = p, NowUtc = Now,
            Flats = flats.Select(f => new FlatInput
            {
                Id = f.Id, FloorArea = f.FloorArea, IsIncludedInShared = f.IsIncludedInShared, IsServiceFeeExempt = f.IsServiceFeeExempt,
                Meters = f.Meters.OrderBy(m => m.Type).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id).Select(m => new MeterInput
                {
                    // Dönem içinde sökülen sayacın tüketimi, ilk endeks o kadar geri çekilerek hesaba girer.
                    Id = m.Id, Type = m.Type, FirstIndex = m.CarriedUsage == 0 ? m.FirstIndex : m.FirstIndex - m.CarriedUsage, LastIndex = m.LastIndex, FirstReadingAt = m.TermFirstReadingAt ?? m.FirstReadingAt,
                    LastReadingAt = m.TermLastReadingAt, IsDefective = m.IsDefective, Sharing = m.Sharing, ManipulationRate = m.ManipulationRate, IsExempt = m.IsExempt, ExemptAmount = m.ExemptAmount
                }).ToList()
            }).ToList(),
            // Seçili dairelerinin hepsi silinmiş gider kimseye yazılamaz, döneme girmez.
            ExtraCosts = costs.Select(c => new ExtraCostInput { Id = c.Id, Amount = c.Amount, Sharing = c.Sharing, FlatIds = c.FlatIds.Count == 0 ? all : c.FlatIds.Intersect(all).ToList() }).Where(c => c.FlatIds.Count > 0).ToList()
        };
    }

    /// <summary>Dönem önceki onaylı dönemin bittiği anda, ilk dönemse sayaçların en geç başladığı anda başlar.</summary>
    private async Task<DateTime?> StartAsync(Guid buildingId, List<Flat> flats, CancellationToken ct) =>
        await db.Terms.Where(x => x.BuildingId == buildingId && x.ApprovedAt != null).OrderByDescending(x => x.EndsAt).Select(x => (DateTime?)x.EndsAt).FirstOrDefaultAsync(ct)
        ?? flats.SelectMany(f => f.Meters).Max(m => m.FirstReadingAt);

    private string MissingReason(Meter m) => m.IsDefective ? m.Problem ?? "Okunamadı" : m.LastIndex is null ? "Hiç okunmadı" : m.TermLastReadingAt is null ? "Bu dönemde okunmadı" : "Okuması 2 günden eski";

    public static string NoteText(InvoiceNote n) => n.Code switch
    {
        NoteCode.HotWaterDefective => "Sıcak su sayacınız okunamadı veya arızalı.",
        NoteCode.ColdWaterDefective => "Soğuk su sayacınız okunamadı veya arızalı.",
        NoteCode.BilledByBuildingAverage => "Isınma gideriniz bina ortalamasına göre hesaplandı.",
        NoteCode.BilledByBuildingLowest => "Isınma gideriniz binadaki en düşük tüketime göre hesaplandı.",
        NoteCode.BilledByBuildingHighest => "Isınma gideriniz binadaki en yüksek tüketime göre hesaplandı.",
        NoteCode.BilledByMinimumHeating => "Tüketiminiz en az ısınma payının altında kaldığı için en az pay üzerinden hesaplandı.",
        NoteCode.CanIncreaseThermostat => "Tüketiminiz en az ısınma payının altında. Termostat vananızı, en az payı aşmadan, faturanız artmadan biraz açabilirsiniz.",
        NoteCode.EfficientHeating => $"Bina ortalamasından %{n.Rate:0} daha az ısınma gideriniz var.",
        NoteCode.HighHeatingUsage => $"Isınma tüketiminiz bina ortalamasının %{n.Rate - 100:0} üzerinde. Yalıtımı ve vana ayarlarını kontrol etmenizi öneririz.",
        _ => n.Code.ToString()
    };
}
