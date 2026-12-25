using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Metering;

public enum ModemState { Waiting, Online, Offline }
public sealed record ModemDto(Guid Id, string Imei, string? Name, ModemState State, Guid? BuildingId, string? BuildingName, string? SiteName, int MeterCount, string? ResellerName, DateTime? ActivatedAt, DateTime? LastDataAt,
    DateTime? ConnectedAt, string? Version, bool ReportsFault, DateTime CreatedAt);
public sealed record SaveModem(string? Imei, string? Name, Guid? BuildingId);
public sealed record UnknownModemDto(string Imei, string? Address, DateTime FirstSeenAt, DateTime LastSeenAt, int Count);
public sealed record ModemSummary(int Total, int Online, int Offline, int Waiting);
/// <summary>Hiçbiri dolu değilse binanın tamamı okunur. Tür ve seçili sayaçlar birlikte verilirse ikisine de uyanlar okunur.</summary>
public sealed record StartReading(Guid? MeterId, MeterType? Type, List<Guid>? MeterIds);

public sealed class ModemService(AppDb db, CurrentUser current, ReadingQueue queue, TimeProvider clock)
{
    public async Task<Page<ModemDto>> ListAsync(PageQuery q, Guid? buildingId, bool onlyFree, ModemState? state, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime - Modem.OnlineFor;
        var query = db.Modems.Where(x => (buildingId == null || x.BuildingId == buildingId) && (!onlyFree || x.BuildingId == null));
        if (q.Term.Length > 0) query = query.Where(x => x.SearchText.Contains(q.Term) || x.Building!.SearchText.Contains(q.Term) || x.Building.Site!.SearchText.Contains(q.Term));
        query = state switch
        {
            ModemState.Waiting => query.Where(x => x.ActivatedAt == null),
            ModemState.Online => query.Where(x => x.HeartbeatAt > since),
            ModemState.Offline => query.Where(x => x.ActivatedAt != null && (x.HeartbeatAt == null || x.HeartbeatAt <= since)),
            _ => query
        };
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip(q.Skip).Take(q.Take).Select(x => new
        {
            x.Id, x.Imei, x.Name, x.HeartbeatAt, x.BuildingId, Building = x.Building!.Name, Site = x.Building.Site!.Name, Meters = db.Meters.Count(m => m.BuildingId == x.BuildingId && m.Method == ReadingMethod.Modem), x.ActivatedAt, x.LastDataAt, x.ConnectedAt, x.Version, x.ReportsFault, x.CreatedAt,
            Reseller = current.ResellerId == null ? db.Resellers.Where(r => r.Id == x.ResellerId).Select(r => r.Name).FirstOrDefault() : null
        }).ToListAsync(ct);
        return new(rows.Select(x => new ModemDto(x.Id, x.Imei, x.Name, x.HeartbeatAt > since ? ModemState.Online : x.ActivatedAt is null ? ModemState.Waiting : ModemState.Offline, x.BuildingId, x.Building, x.Site, x.Meters,
            x.Reseller, x.ActivatedAt, x.LastDataAt, x.ConnectedAt, x.Version, x.ReportsFault, x.CreatedAt)).ToList(), total);
    }

    public async Task<ModemSummary> SummaryAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime - Modem.OnlineFor;
        var x = await db.Modems.GroupBy(_ => 1).Select(g => new { All = g.Count(), Online = g.Count(m => m.HeartbeatAt > since), Waiting = g.Count(m => m.ActivatedAt == null) }).FirstOrDefaultAsync(ct);
        return x is null ? new(0, 0, 0, 0) : new(x.All, x.Online, x.All - x.Online - x.Waiting, x.Waiting);
    }

    public async Task<Guid> CreateAsync(SaveModem input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = new Modem { ResellerId = current.RequireReseller(), Imei = "" };
        await ApplyAsync(m, input, ct);
        db.Add(m);
        await db.SaveChangesAsync(ct);
        await db.UnknownModems.Where(x => x.Imei == m.Imei).ExecuteDeleteAsync(ct);
        if (m.BuildingId is { } b) await queue.StartAsync(b, BatchReason.ModemAssigned, null, ct);
        await tx.CommitAsync(ct);
        return m.Id;
    }

    public async Task UpdateAsync(Guid id, SaveModem input, CancellationToken ct)
    {
        // Bütün bayileri gören yönetici modemi yanlışlıkla başka bayinin binasına bağlayamasın.
        current.RequireReseller();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await FindAsync(id, ct);
        var (oldImei, oldBuilding) = (m.Imei, m.BuildingId);
        // Eski binadaki işler bina değişmeden önce bırakılır.
        if (Metering.Imei.Normalize(input.Imei) != oldImei || input.BuildingId != oldBuilding) await queue.ReleaseModemAsync(m, ct);
        await ApplyAsync(m, input, ct);
        if (m.Imei != oldImei)
        {
            // Cihaz değişti: eski cihazın bağlantısı ve durumu yenisine geçmez.
            (m.ActivatedAt, m.LastDataAt, m.ConnectionId, m.ConnectedAt, m.HeartbeatAt, m.Version, m.Address, m.ReportsFault) = (null, null, null, null, null, null, null, false);
            db.Audit("modem.imei", id, $"{oldImei} -> {m.Imei}");
        }
        if (m.BuildingId != oldBuilding) db.Add(new DeviceEvent { ResellerId = m.ResellerId, Kind = DeviceEventKind.ModemMoved, ModemId = id, BuildingId = m.BuildingId ?? oldBuilding, Detail = m.Imei });
        await db.SaveChangesAsync(ct);
        await db.UnknownModems.Where(x => x.Imei == m.Imei).ExecuteDeleteAsync(ct);
        if (m.BuildingId is { } b && (m.BuildingId != oldBuilding || m.Imei != oldImei)) await queue.StartAsync(b, BatchReason.ModemAssigned, null, ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await FindAsync(id, ct);
        await queue.ReleaseModemAsync(m, ct);
        (m.BuildingId, m.ConnectionId, m.HeartbeatAt, m.DeletedAt) = (null, null, null, clock.GetUtcNow().UtcDateTime);
        db.Audit("modem.delete", id, m.Imei, m.ResellerId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<UnknownModemDto>> UnknownAsync(CancellationToken ct) =>
        await db.UnknownModems.OrderByDescending(x => x.LastSeenAt).Take(200).Select(x => new UnknownModemDto(x.Imei, x.Address, x.FirstSeenAt, x.LastSeenAt, x.Count)).ToListAsync(ct);

    public async Task<ReadingProgress?> StartBuildingAsync(Guid buildingId, StartReading input, CancellationToken ct)
    {
        var ids = (input.MeterId is { } single ? [single] : input.MeterIds)?.Distinct().ToList();
        if (ids is { Count: 0 or > 5000 }) throw AppException.Rule("nothing_to_read", "Okunacak sayaçları seçin.");
        var only = ids is null && input.Type is null ? null : new MeterSelection(input.Type, ids);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Buildings.AnyAsync(x => x.Id == buildingId, ct)) throw AppException.NotFound("Bina");
        if (ids is not null && await db.Meters.CountAsync(x => ids.Contains(x.Id) && x.BuildingId == buildingId, ct) != ids.Count) throw AppException.NotFound("Sayaç");
        if (!await db.Modems.AnyAsync(x => x.BuildingId == buildingId, ct)) throw AppException.Rule("no_modem", "Bu binaya bağlı modem yok. Önce bir modem ekleyin.");
        if (await queue.StartAsync(buildingId, ids?.Count == 1 ? BatchReason.SingleMeter : BatchReason.Manual, only, ct) is null)
            throw await queue.Readable(buildingId, only).AnyAsync(ct)
                ? AppException.Conflict("already_reading", ids?.Count == 1 ? "Bu sayaç zaten okuma sırasında." : only is null ? "Bu binada okuma zaten sürüyor." : "Seçilen sayaçlar zaten okuma sırasında.")
                : AppException.Rule("nothing_to_read", only is null ? "Modemle okunan sayaç yok." : "Seçtiklerinizin içinde modemle okunan sayaç yok.");
        await tx.CommitAsync(ct);
        return await queue.ProgressAsync(buildingId, ct);
    }

    /// <summary>Sitede modemi olan tüm blokların okumasını başlatır; zaten okunanlar atlanır.</summary>
    public async Task<int> StartSiteAsync(Guid siteId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Sites.AnyAsync(x => x.Id == siteId, ct)) throw AppException.NotFound("Site");
        var buildings = await db.Buildings.Where(x => x.SiteId == siteId && db.Modems.Any(m => m.BuildingId == x.Id)).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        if (buildings.Count == 0) throw AppException.Rule("no_modem", "Bu sitede modemi olan blok yok. Önce modem ekleyin.");
        var started = 0;
        foreach (var b in buildings)
            if (await queue.StartAsync(b, BatchReason.Manual, null, ct) is not null) started++;
        if (started == 0) throw AppException.Conflict("already_reading", "Okunacak yeni sayaç yok; okuma zaten sürüyor olabilir.");
        await tx.CommitAsync(ct);
        return started;
    }

    public async Task CancelAsync(Guid buildingId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await db.Buildings.FirstOrDefaultAsync(x => x.Id == buildingId, ct) ?? throw AppException.NotFound("Bina");
        if (await queue.CancelBuildingAsync(buildingId, "Kullanıcı durdurdu.", ct) is > 0 and var n)
            db.Add(new DeviceEvent { ResellerId = b.ResellerId, Kind = DeviceEventKind.ReadingCancelled, BuildingId = buildingId, Detail = $"{n} sayaç" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Modem> FindAsync(Guid id, CancellationToken ct) => await db.Modems.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Modem");

    private async Task ApplyAsync(Modem m, SaveModem input, CancellationToken ct)
    {
        var v = new Validator();
        m.Imei = Metering.Imei.Normalize(v.Required("imei", input.Imei, 40));
        v.Check(Metering.Imei.IsValid(m.Imei), "imei", "Geçerli bir IMEI girin. IMEI 15 rakamdır ve modemin etiketinde yazar.");
        v.Check(!await db.Modems.AnyAsync(x => x.Imei == m.Imei && x.Id != m.Id, ct), "imei", "Bu IMEI zaten kayıtlı.");
        m.Name = v.Optional("name", input.Name, 100);
        v.ThrowIfInvalid();
        if (input.BuildingId is { } b && !await db.Buildings.AnyAsync(x => x.Id == b, ct)) throw AppException.NotFound("Bina");
        if (input.BuildingId is { } target && target != m.BuildingId)
        {
            // Binaya bağlı modem doğrudan başka binaya geçemez; önce binadan ayrılıp boşa çıkar.
            if (m.BuildingId is { } attached) throw await InUseAsync(attached, ct);
            // Bir binanın tek modemi olur. Bina satırı kilitlenir: aynı anda iki modem bağlanamaz.
            await db.Database.ExecuteSqlAsync($"select 1 from buildings where id = {target} for update", ct);
            if (await db.Modems.Where(x => x.BuildingId == target && x.Id != m.Id).Select(x => x.Imei).FirstOrDefaultAsync(ct) is { } other)
                throw AppException.Conflict("building_has_modem", $"Bu binada zaten bir modem var ({other}). Önce onu binadan ayırın.");
            // Modem satırı da kilitlenir: aynı modem aynı anda iki binaya bağlanamaz.
            await db.Database.ExecuteSqlAsync($"select 1 from modems where id = {m.Id} for update", ct);
            if (await db.Modems.Where(x => x.Id == m.Id).Select(x => x.BuildingId).FirstOrDefaultAsync(ct) is { } taken) throw await InUseAsync(taken, ct);
        }
        m.BuildingId = input.BuildingId;
    }

    private async Task<AppException> InUseAsync(Guid buildingId, CancellationToken ct) =>
        AppException.Conflict("modem_in_use", $"Bu modem {await db.Buildings.Where(x => x.Id == buildingId).Select(x => x.Name).FirstOrDefaultAsync(ct)} binasına bağlı. Önce o binadan ayırın.");
}
