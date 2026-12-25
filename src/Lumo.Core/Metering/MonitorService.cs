using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Resellers;
using Lumo.Core.Terms;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Metering;

public sealed record ActiveReading(Guid BuildingId, string BuildingName, string? SiteName, int Total, int Done, int Failed, string? CurrentMeter, bool ModemOnline, DateTime StartedAt);
public sealed record WaitingTerm(Guid Id, string BuildingName, string? SiteName, string Name, decimal InvoiceTotal, DateTime CreatedAt);
/// <param name="MetersRead">Bu dönem okunmuş ve son denemesi başarısız olmayan sayaç; okuma oranı bunun <paramref name="Meters"/> içindeki payıdır.</param>
public sealed record Totals(int Sites, int Buildings, int Flats, int Meters, int MetersRead, int Defective, int Warnings, int Unread, int Modems, int ModemsOnline, int ModemsWaiting, int ReadingsLastDay);
public sealed record Overview(int Resellers, int PendingResellers, Totals Totals);
/// <summary>Ana sayfa grafikleri. <paramref name="Lowest"/>: bayide binalar, yöneticide bayiler; okuma oranı en düşük olan başta.</summary>
public sealed record Charts(IReadOnlyList<DayReadings> Days, IReadOnlyList<TypeRate> Types, IReadOnlyList<RateRow> Lowest);
public sealed record DayReadings(DateOnly Day, int Done, int Failed);
public sealed record TypeRate(MeterType Type, int Total, int Read);
public sealed record RateRow(Guid Id, string Name, string? SiteName, int Total, int Read);
public sealed record Dashboard(Totals Totals, IReadOnlyList<ActiveReading> Active, int WaitingTermCount, IReadOnlyList<WaitingTerm> WaitingTerms);

public enum MeterProblem { All, Defective, Warning, Unread }
public sealed record ProblemMeter(Guid Id, string Number, MeterType Type, Guid BuildingId, string BuildingName, string? SiteName, string FlatNumber, string? OccupantName, MeterProblem Kind, string? Problem, DateTime? LastAttemptAt, DateTime? LastReadingAt);
public sealed record EventDto(Guid Id, DateTime At, DeviceEventKind Kind, string? ResellerName, Guid? BuildingId, string? BuildingName, string? Imei, string? Detail);
public sealed record AuditDto(Guid Id, DateTime At, string Action, string? UserName, string? ResellerName, string? Detail);
public sealed record BuildingReportRow(Guid BuildingId, string BuildingName, string? SiteName, int Terms, decimal GasInvoices, decimal InvoiceTotal, double Heating, double HotWater, double ColdWater);
public sealed record ResellerReportRow(Guid Id, string Name, int CityId, int Buildings, int? BuildingLimit, int Meters, int? MeterLimit, int Modems, int ModemsOnline, DateOnly? EndsOn, SubscriptionState State);

/// <summary>Salt okunur izleme ve rapor sorguları. Bayi filtresi AppDb'den gelir.</summary>
public sealed class MonitorService(AppDb db, CurrentUser current, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Dashboard> DashboardAsync(CancellationToken ct)
    {
        current.RequireReseller();
        return new(await TotalsAsync(ct), await ActiveAsync(ct),
            current.Has(Permissions.TermsView) ? await db.Terms.CountAsync(x => x.ApprovedAt == null, ct) : 0,
            current.Has(Permissions.TermsView) ? await db.Terms.Where(x => x.ApprovedAt == null).OrderBy(x => x.CreatedAt).Take(5).Select(x => new WaitingTerm(x.Id, x.BuildingName, x.SiteName, x.Name, x.InvoiceTotal, x.CreatedAt)).ToListAsync(ct) : []);
    }

    /// <summary>Sistem yöneticisi için bütün bayilerin toplamı.</summary>
    public async Task<Overview> OverviewAsync(CancellationToken ct) =>
        new(await db.Resellers.CountAsync(x => x.ApprovedAt != null, ct), await db.Resellers.CountAsync(x => x.ApprovedAt == null, ct), await TotalsAsync(ct));

    public const int ChartDays = 14;
    public async Task<Charts> ChartsAsync(bool allResellers, CancellationToken ct)
    {
        if (!allResellers) current.RequireReseller();
        // Günler Türkiye saatine göre ayrılır.
        var offset = Subscription.Now(clock) - Now;
        var first = Subscription.Today(clock).AddDays(1 - ChartDays);
        var (since, hours) = (DateTime.SpecifyKind(first.ToDateTime(default) - offset, DateTimeKind.Utc), offset.TotalHours);
        var done = await db.Readings.Where(x => x.CreatedAt >= since && x.Source == ReadingSource.Modem).GroupBy(x => x.CreatedAt.AddHours(hours).Date).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Key), x => x.Count, ct);
        var failed = await db.DeviceEvents.Where(x => x.CreatedAt >= since && x.Kind == DeviceEventKind.MeterFailed).GroupBy(x => x.CreatedAt.AddHours(hours).Date).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => DateOnly.FromDateTime(x.Key), x => x.Count, ct);
        var types = await db.Meters.GroupBy(x => x.Type).Select(g => new TypeRate(g.Key, g.Count(), g.Count(x => !x.IsDefective && x.TermLastReadingAt != null))).ToListAsync(ct);
        var rates = current.ResellerId is null
            ? db.Resellers.Where(x => x.ApprovedAt != null).Select(x => new { x.Id, x.Name, Site = (string?)null, Total = db.Meters.Count(m => m.ResellerId == x.Id), Read = db.Meters.Count(m => m.ResellerId == x.Id && !m.IsDefective && m.TermLastReadingAt != null) })
            : db.Buildings.Select(x => new { x.Id, x.Name, Site = (string?)x.Site!.Name, Total = db.Meters.Count(m => m.BuildingId == x.Id), Read = db.Meters.Count(m => m.BuildingId == x.Id && !m.IsDefective && m.TermLastReadingAt != null) });
        var lowest = await rates.Where(x => x.Total > 0).OrderBy(x => (double)x.Read / x.Total).ThenByDescending(x => x.Total).ThenBy(x => x.Name).Take(5).ToListAsync(ct);
        return new(Enumerable.Range(0, ChartDays).Select(first.AddDays).Select(d => new DayReadings(d, done.GetValueOrDefault(d), failed.GetValueOrDefault(d))).ToList(),
            types.OrderBy(x => x.Type).ToList(), lowest.Select(x => new RateRow(x.Id, x.Name, x.Site, x.Total, x.Read)).ToList());
    }

    private async Task<Totals> TotalsAsync(CancellationToken ct)
    {
        var (online, day) = (Now - Modem.OnlineFor, Now.AddDays(-1));
        var m = await db.Meters.GroupBy(x => 1).Select(g => new { All = g.Count(), Read = g.Count(x => !x.IsDefective && x.TermLastReadingAt != null), Bad = g.Count(x => x.IsDefective), Warn = g.Count(x => !x.IsDefective && x.Problem != null), Unread = g.Count(x => !x.IsDefective && x.Problem == null && x.TermLastReadingAt == null) }).FirstOrDefaultAsync(ct);
        var modems = await db.Modems.GroupBy(x => 1).Select(g => new { All = g.Count(), Online = g.Count(x => x.HeartbeatAt > online), Waiting = g.Count(x => x.ActivatedAt == null) }).FirstOrDefaultAsync(ct);
        return new(await db.Sites.CountAsync(ct), await db.Buildings.CountAsync(ct), await db.Flats.CountAsync(ct), m?.All ?? 0, m?.Read ?? 0, m?.Bad ?? 0, m?.Warn ?? 0, m?.Unread ?? 0,
            modems?.All ?? 0, modems?.Online ?? 0, modems?.Waiting ?? 0, await db.Readings.CountAsync(x => x.CreatedAt > day && x.Source == ReadingSource.Modem, ct));
    }

    private async Task<IReadOnlyList<ActiveReading>> ActiveAsync(CancellationToken ct)
    {
        var batches = await db.ReadingJobs.Where(x => ReadingJob.Open.Contains(x.Status)).Select(x => x.BatchId).Distinct().ToListAsync(ct);
        var online = Now - Modem.OnlineFor;
        var rows = await db.ReadingJobs.Where(x => batches.Contains(x.BatchId)).GroupBy(x => new { x.BatchId, x.BuildingId }).Select(g => new
        {
            g.Key.BatchId, g.Key.BuildingId, Total = g.Count(), Done = g.Count(x => x.Status == JobStatus.Done), Failed = g.Count(x => x.Status == JobStatus.Failed),
            Current = g.Where(x => x.Status == JobStatus.Running && x.LeaseUntil > Now).Max(x => x.MeterNumber)
        }).ToListAsync(ct);
        var ids = rows.Select(x => x.BuildingId).ToList();
        var buildings = await db.Buildings.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name, Site = x.Site!.Name, Online = db.Modems.Any(m => m.BuildingId == x.Id && m.HeartbeatAt > online) }).ToDictionaryAsync(x => x.Id, ct);
        var started = await db.ReadingBatches.Where(x => batches.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.CreatedAt, ct);
        return rows.Where(x => buildings.ContainsKey(x.BuildingId)).Select(x => (x, b: buildings[x.BuildingId]))
            .Select(x => new ActiveReading(x.b.Id, x.b.Name, x.b.Site, x.x.Total, x.x.Done, x.x.Failed, x.x.Current, x.b.Online, started[x.x.BatchId])).OrderByDescending(x => x.ModemOnline).ThenBy(x => x.StartedAt).ToList();
    }

    public async Task<Page<ProblemMeter>> ProblemsAsync(PageQuery q, MeterProblem kind, Guid? buildingId, CancellationToken ct)
    {
        var query = db.Meters.Where(x => buildingId == null || x.BuildingId == buildingId);
        query = kind switch
        {
            MeterProblem.Defective => query.Where(x => x.IsDefective),
            MeterProblem.Warning => query.Where(x => !x.IsDefective && x.Problem != null),
            MeterProblem.Unread => query.Where(x => !x.IsDefective && x.Problem == null && x.TermLastReadingAt == null),
            _ => query.Where(x => x.IsDefective || x.Problem != null || x.TermLastReadingAt == null)
        };
        if (q.Term.Length > 0)
        {
            var number = Meter.NormalizeNumber(q.Search);
            query = query.Where(x => (number != "" && x.Number.Contains(number)) || x.Flat.SearchText.Contains(q.Term) || x.Flat.Building.SearchText.Contains(q.Term));
        }
        var total = await query.CountAsync(ct);
        return new(await query.OrderByDescending(x => x.IsDefective).ThenBy(x => x.Problem == null).ThenBy(x => x.Flat.Building.Name).ThenBy(x => x.Flat.SortKey).ThenBy(x => x.Id).Skip(q.Skip).Take(q.Take)
            .Select(x => new ProblemMeter(x.Id, x.Number, x.Type, x.BuildingId, x.Flat.Building.Name, x.Flat.Building.Site!.Name, x.Flat.Number, x.Flat.OccupantName,
                x.IsDefective ? MeterProblem.Defective : x.Problem != null ? MeterProblem.Warning : MeterProblem.Unread, x.Problem, x.LastAttemptAt, x.TermLastReadingAt)).ToListAsync(ct), total);
    }

    /// <summary>Silinmiş bina ve modemlerin olayları da adıyla görünür; sorgular bu yüzden silinmişleri de kapsar ama bayi sınırı olay satırından gelir.</summary>
    public async Task<Page<EventDto>> EventsAsync(PageQuery q, DeviceEventKind? kind, Guid? buildingId, Guid? resellerId, CancellationToken ct)
    {
        var query = db.DeviceEvents.Where(x => (kind == null || x.Kind == kind) && (buildingId == null || x.BuildingId == buildingId) && (resellerId == null || x.ResellerId == resellerId));
        if (q.Term.Length > 0) query = query.Where(x => x.Detail != null && EF.Functions.ILike(x.Detail, "%" + Like(q.Search!) + "%", "\\"));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip(q.Skip).Take(q.Take).ToListAsync(ct);
        var (buildingIds, modemIds) = (rows.Select(x => x.BuildingId).ToList(), rows.Select(x => x.ModemId).ToList());
        var buildings = await db.Buildings.Where(x => buildingIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var modems = await db.Modems.Where(x => modemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Imei, ct);
        var resellers = await ResellerNamesAsync(rows.Select(x => (Guid?)x.ResellerId), ct);
        return new(rows.Select(x => new EventDto(x.Id, x.CreatedAt, x.Kind, resellers.GetValueOrDefault(x.ResellerId), x.BuildingId is { } b && buildings.ContainsKey(b) ? b : null, x.BuildingId is { } y ? buildings.GetValueOrDefault(y, "Silinmiş bina") : null,
            x.ModemId is { } m ? modems.GetValueOrDefault(m) : null, x.Detail)).ToList(), total);
    }

    public async Task<Page<AuditDto>> AuditAsync(PageQuery q, Guid? resellerId, CancellationToken ct)
    {
        var query = db.AuditLogs.Where(x => resellerId == null || x.ResellerId == resellerId);
        if (q.Term.Length > 0) query = query.Where(x => x.Detail != null && EF.Functions.ILike(x.Detail, "%" + Like(q.Search!) + "%", "\\"));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip(q.Skip).Take(q.Take).ToListAsync(ct);
        var userIds = rows.Select(x => x.UserId).ToList();
        var users = await db.Users.Where(x => userIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var resellers = await ResellerNamesAsync(rows.Select(x => x.ResellerId), ct);
        // Bayinin göremediği kullanıcı sistem yöneticisi veya silinmiş kullanıcıdır; kimliği açıklanmaz.
        return new(rows.Select(x => new AuditDto(x.Id, x.CreatedAt, x.Action, x.UserId is { } u ? users.GetValueOrDefault(u, "Sistem yöneticisi veya silinmiş kullanıcı") : "Sistem", x.ResellerId is { } r ? resellers.GetValueOrDefault(r) : null, x.Detail)).ToList(), total);
    }

    /// <summary>Bayi adı yalnızca bütün bayileri gören yöneticiye yazılır.</summary>
    private async Task<Dictionary<Guid, string>> ResellerNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        if (current.ResellerId is not null) return [];
        var list = ids.Distinct().ToList();
        return await db.Resellers.Where(x => list.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }

    private static string Like(string s) => s.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>Fatura tarihi aralığındaki onaylı dönemlerin bina toplamları.</summary>
    public async Task<IReadOnlyList<BuildingReportRow>> BuildingReportAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        current.RequireReseller();
        var v = new Validator();
        v.Check(from is null || to is null || from <= to, "to", "Bitiş tarihi başlangıçtan önce olamaz.");
        v.ThrowIfInvalid();
        var terms = db.Terms.Where(x => x.ApprovedAt != null && x.Type != TermType.Reset && (from == null || x.BillDate >= from) && (to == null || x.BillDate <= to));
        var rows = await terms.Select(x => new { x.Id, x.BuildingId, x.BuildingName, x.SiteName, x.Parameters.GasInvoiceAmount, x.InvoiceTotal, x.CreatedAt }).ToListAsync(ct);
        var usage = (await db.Set<TermMeter>().Where(m => terms.Any(t => t.Id == m.TermId) && m.LastIndex != null && m.FirstIndex != null && m.LastIndex - m.FirstIndex + m.CarriedUsage > 0)
            .GroupBy(m => new { m.TermId, m.Type }).Select(g => new { g.Key.TermId, g.Key.Type, Usage = g.Sum(m => m.LastIndex!.Value - m.FirstIndex!.Value + m.CarriedUsage) }).ToListAsync(ct)).ToDictionary(x => (x.TermId, x.Type), x => x.Usage);
        return rows.GroupBy(x => x.BuildingId).Select(g =>
        {
            double Of(MeterType t) => g.Sum(x => usage.GetValueOrDefault((x.Id, t)));
            var last = g.MaxBy(x => x.CreatedAt)!;
            return new BuildingReportRow(g.Key, last.BuildingName, last.SiteName, g.Count(), g.Sum(x => x.GasInvoiceAmount), g.Sum(x => x.InvoiceTotal), Of(MeterType.Calorimeter), Of(MeterType.HotWater), Of(MeterType.ColdWater));
        }).OrderBy(x => x.SiteName ?? x.BuildingName, StringComparer.Create(Turkish, true)).ThenBy(x => x.BuildingName, StringComparer.Create(Turkish, true)).ToList();
    }
    private static readonly System.Globalization.CultureInfo Turkish = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Sistem yöneticisi için: bayilerin kullanımı. Bayi hesabındayken yalnızca o bayi gelir.</summary>
    public async Task<IReadOnlyList<ResellerReportRow>> ResellerReportAsync(CancellationToken ct)
    {
        var (online, today) = (Now - Modem.OnlineFor, Subscription.Today(clock));
        return (await db.Resellers.AsNoTracking().Where(x => x.ApprovedAt != null).OrderBy(x => x.Name).Select(x => new
        {
            x.Id, x.Name, x.CityId, x.Package, Buildings = db.Buildings.Count(b => b.ResellerId == x.Id), Meters = db.Meters.Count(m => m.ResellerId == x.Id),
            Modems = db.Modems.Count(m => m.ResellerId == x.Id), Online = db.Modems.Count(m => m.ResellerId == x.Id && m.HeartbeatAt > online)
        }).ToListAsync(ct)).Select(x => new ResellerReportRow(x.Id, x.Name, x.CityId, x.Buildings, x.Package.BuildingLimit, x.Meters, x.Package.MeterLimit, x.Modems, x.Online, x.Package.EndsOn, Subscription.State(x.Package.StartsOn, x.Package.EndsOn, today))).ToList();
    }
}
