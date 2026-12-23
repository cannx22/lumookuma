using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Metering;

public sealed record ReadingProgress(Guid BatchId, BatchReason Reason, DateTime StartedAt, int Total, int Done, int Failed, int Cancelled, int Open, string? CurrentMeter, bool ModemOnline);

/// <summary>Okuma işlerini açar, taşır ve kapatır. Değiştiren tüm yöntemler çağıranın açık işlemi içinde çalışır.</summary>
public sealed class ReadingQueue(AppDb db, TimeProvider clock, AccessScope scope)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Binanın (veya tek sayacın) okunmasını başlatır. Başlatılacak bir şey yoksa null döner.</summary>
    public async Task<Guid?> StartAsync(Guid buildingId, BatchReason reason, Guid? meterId, CancellationToken ct)
    {
        RequireTransaction();
        // Aynı binada aynı anda iki okuma başlatılamaz.
        await db.Database.ExecuteSqlAsync($"select 1 from buildings where id = {buildingId} for update", ct);
        var reseller = await db.Buildings.Where(x => x.Id == buildingId).Select(x => x.ResellerId).FirstAsync(ct);
        var meters = await db.Meters.Where(x => x.BuildingId == buildingId && x.Method == ReadingMethod.Modem && (meterId == null || x.Id == meterId))
            .OrderBy(x => x.Flat.SortKey).ThenBy(x => x.Type).ThenBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        if (meters.Count == 0) return null;
        var open = (await db.ReadingJobs.Where(x => x.BuildingId == buildingId && JobStatusOpen.Contains(x.Status)).Select(x => x.MeterId).ToListAsync(ct)).ToHashSet();
        if (meters.All(open.Contains)) return null;
        var batch = new ReadingBatch { ResellerId = reseller, BuildingId = buildingId, Reason = reason, UserId = scope.UserId };
        db.Add(batch);
        await db.SaveChangesAsync(ct);
        // Tek sayaç için bekleyen iş varsa bina okumasının sayımına katılır.
        if (meterId is null) await db.ReadingJobs.Where(x => x.BuildingId == buildingId && JobStatusOpen.Contains(x.Status)).ExecuteUpdateAsync(s => s.SetProperty(x => x.BatchId, batch.Id), ct);
        db.AddRange(meters.Select((id, i) => (id, i)).Where(x => !open.Contains(x.id))
            .Select(x => new ReadingJob { ResellerId = reseller, BatchId = batch.Id, BuildingId = buildingId, MeterId = x.id, Sort = meterId is null ? x.i : -1 }));
        db.Add(new DeviceEvent { ResellerId = reseller, Kind = DeviceEventKind.ReadingStarted, BuildingId = buildingId, MeterId = meterId, Detail = $"{meters.Count - open.Count} sayaç" });
        await db.SaveChangesAsync(ct);
        return batch.Id;
    }

    private static readonly JobStatus[] JobStatusOpen = ReadingJob.Open;

    public async Task CancelMetersAsync(IReadOnlyList<Guid> meterIds, CancellationToken ct) =>
        await CancelAsync(db.ReadingJobs.Where(x => meterIds.Contains(x.MeterId)), "Sayaç okuma dışına alındı.", ct);

    public async Task<int> CancelBuildingAsync(Guid buildingId, string reason, CancellationToken ct) =>
        await CancelAsync(db.ReadingJobs.Where(x => x.BuildingId == buildingId), reason, ct);

    private async Task<int> CancelAsync(IQueryable<ReadingJob> jobs, string reason, CancellationToken ct)
    {
        RequireTransaction();
        var now = Now;
        return await jobs.Where(x => JobStatusOpen.Contains(x.Status)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Cancelled).SetProperty(x => x.Problem, reason)
            .SetProperty(x => x.FinishedAt, now).SetProperty(x => x.LeaseOwner, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
    }

    /// <summary>
    /// Modem bir binadan ayrılırken (taşıma, silme, IMEI değişimi) o binadaki tüm izini siler: elindeki işler bırakılır,
    /// sayaçların "bu modemden okunuyor" bilgisi unutulur, binada başka modem kalmadıysa bekleyen işler iptal edilir.
    /// </summary>
    public async Task ReleaseModemAsync(Modem modem, CancellationToken ct)
    {
        RequireTransaction();
        if (modem.BuildingId is not { } building) return;
        await db.ReadingJobs.Where(x => x.ModemId == modem.Id && x.Status == JobStatus.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Pending).SetProperty(x => x.LeaseOwner, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTime?)null).SetProperty(x => x.ModemId, (Guid?)null), ct);
        await db.Meters.Where(x => x.ReachedByModemId == modem.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReachedByModemId, (Guid?)null), ct);
        if (!await db.Modems.AnyAsync(x => x.BuildingId == building && x.Id != modem.Id, ct))
            await CancelBuildingAsync(building, "Modem bu binadan ayrıldı.", ct);
    }

    public async Task<ReadingProgress?> ProgressAsync(Guid buildingId, CancellationToken ct)
    {
        var batch = await db.ReadingBatches.Where(x => x.BuildingId == buildingId).OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (batch is null) return null;
        var counts = await db.ReadingJobs.Where(x => x.BatchId == batch.Id).GroupBy(x => x.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var current = await db.ReadingJobs.Where(x => x.BatchId == batch.Id && x.Status == JobStatus.Running && x.LeaseUntil > Now).Select(x => x.MeterNumber).FirstOrDefaultAsync(ct);
        int Of(JobStatus s) => counts.GetValueOrDefault(s);
        var since = Now - Modem.OnlineFor;
        return new(batch.Id, batch.Reason, batch.CreatedAt, counts.Values.Sum(), Of(JobStatus.Done), Of(JobStatus.Failed), Of(JobStatus.Cancelled), Of(JobStatus.Pending) + Of(JobStatus.Running),
            current, await db.Modems.AnyAsync(x => x.BuildingId == buildingId && x.HeartbeatAt > since, ct));
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Okuma işleri işlem içinde değiştirilmelidir.");
    }
}
