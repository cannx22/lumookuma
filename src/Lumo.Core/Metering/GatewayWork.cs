using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Metering;

public sealed record GatewayWorkOptions(TimeSpan Lease, int TriesPerModem = 4)
{
    public static readonly TimeSpan PendingFor = TimeSpan.FromHours(20), KeepFor = TimeSpan.FromDays(90);
}
public sealed record MeterTask(Guid JobId, string Number, bool? UseFcb, bool ResetViaNetworkLayer, int Tries, bool ProbeLine);
public sealed record Hello(string Imei, string? Version, bool ReportsFault, string? Address);

/// <summary>
/// Modem servisinin veritabanı işlemleri. Her çağrı kısa ve bağımsızdır; bağlantılar arasında bellekte paylaşılan durum yoktur.
/// Bu yüzden servis istenen anda kapanıp açılabilir.
/// </summary>
public sealed class GatewayWork(AppDb db, TimeProvider clock, GatewayWorkOptions options, ReadingQueue queue)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Kayıtlı IMEI'yi bulup bağlantıyı modeme yazar. Kayıtsızsa yalnızca deneme kaydı tutar ve null döner.</summary>
    public async Task<Guid?> IdentifyAsync(Hello hello, Guid connectionId, bool logUnknown, CancellationToken ct)
    {
        var now = Now;
        var m = await db.Modems.FirstOrDefaultAsync(x => x.Imei == hello.Imei, ct);
        if (m is null)
        {
            if (logUnknown && Imei.IsValid(hello.Imei))
                await db.Database.ExecuteSqlAsync($"""
                    insert into unknown_modems (imei, address, first_seen_at, last_seen_at, count) values ({hello.Imei}, {hello.Address}, {now}, {now}, 1)
                    on conflict (imei) do update set address = excluded.address, last_seen_at = excluded.last_seen_at, count = unknown_modems.count + 1
                    """, ct);
            return null;
        }
        var first = m.ActivatedAt is null;
        m.ActivatedAt ??= now;
        (m.ConnectionId, m.ConnectedAt, m.HeartbeatAt, m.LastDataAt) = (connectionId, now, now, now);
        (m.Version, m.Address, m.ReportsFault) = (hello.Version, hello.Address, hello.ReportsFault);
        db.Add(new DeviceEvent { ResellerId = m.ResellerId, Kind = first ? DeviceEventKind.ModemActivated : DeviceEventKind.ModemConnected, ModemId = m.Id, BuildingId = m.BuildingId, Detail = m.Imei });
        await db.SaveChangesAsync(ct);
        return m.Id;
    }

    /// <summary>Bağlantının hâlâ geçerli olduğunu yazar. Modem silindiyse, IMEI'si değiştiyse veya yeniden bağlandıysa false döner.</summary>
    public async Task<bool> TouchAsync(Guid modemId, Guid connectionId, bool data, CancellationToken ct)
    {
        var now = Now;
        return await db.Modems.Where(x => x.Id == modemId && x.ConnectionId == connectionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeartbeatAt, now).SetProperty(x => x.LastDataAt, x => data ? now : x.LastDataAt), ct) == 1;
    }

    public async Task DisconnectAsync(Guid modemId, Guid connectionId, CancellationToken ct)
    {
        await db.ReadingJobs.Where(x => x.Status == JobStatus.Running && x.LeaseOwner == connectionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Pending).SetProperty(x => x.LeaseOwner, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
        if (await db.Modems.Where(x => x.Id == modemId && x.ConnectionId == connectionId).ExecuteUpdateAsync(s => s.SetProperty(x => x.ConnectionId, (Guid?)null).SetProperty(x => x.HeartbeatAt, (DateTime?)null), ct) == 0) return;
        var m = await db.Modems.FirstAsync(x => x.Id == modemId, ct);
        db.Add(new DeviceEvent { ResellerId = m.ResellerId, Kind = DeviceEventKind.ModemDisconnected, ModemId = m.Id, BuildingId = m.BuildingId, Detail = m.Imei });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Modemin o anki binasından sıradaki işi süreli kirayla alır.</summary>
    public async Task<MeterTask?> ClaimAsync(Guid modemId, Guid connectionId, CancellationToken ct)
    {
        var now = Now;
        var modem = await db.Modems.Where(x => x.Id == modemId && x.ConnectionId == connectionId).Select(x => new { x.BuildingId, x.ResellerId }).FirstOrDefaultAsync(ct);
        if (modem?.BuildingId is not { } building) return null;
        var package = await db.Resellers.Where(x => x.Id == modem.ResellerId).Select(x => new { x.Package.StartsOn, x.Package.EndsOn }).FirstOrDefaultAsync(ct);
        if (package is null || Subscription.IsReadOnly(Subscription.State(package.StartsOn, package.EndsOn, Subscription.Today(clock)))) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var onlineSince = now - Modem.OnlineFor;
        // Sayaca daha önce ulaşan modem binada ve çevrimiçiyse iş onundur; değilse her modem dener.
        var ids = await db.Database.SqlQuery<Guid>($"""
            select j.id as "Value" from reading_jobs j join meters m on m.id = j.meter_id
            where j.building_id = {building} and (j.status = 0 or j.status = 1 and j.lease_until < {now})
              and cardinality(array_positions(j.failed_by, {modemId})) < {options.TriesPerModem}
              and (m.reached_by_modem_id is null or m.reached_by_modem_id = {modemId} or not exists (
                select 1 from modems r where r.id = m.reached_by_modem_id and r.building_id = j.building_id and r.deleted_at is null and r.heartbeat_at > {onlineSince}))
            order by cardinality(j.failed_by), j.sort, j.id limit 1 for update of j skip locked
            """).ToListAsync(ct);
        if (ids.Count == 0) return null;
        var jobId = ids[0];
        var job = await db.ReadingJobs.FirstAsync(x => x.Id == jobId, ct);
        var meter = await db.Meters.Where(x => x.Id == job.MeterId && x.Method == ReadingMethod.Modem).Select(x => new { x.Number, x.UseFcb }).FirstOrDefaultAsync(ct);
        if (meter is null) Finish(job, JobStatus.Cancelled, "Sayaç okuma dışına alındı.");
        else if (job.Claims >= 30) Finish(job, JobStatus.Failed, "Okuma art arda yarıda kaldı.");
        else (job.Status, job.LeaseOwner, job.LeaseUntil, job.ModemId, job.MeterNumber, job.Claims) = (JobStatus.Running, connectionId, now + options.Lease, modemId, meter.Number, job.Claims + 1);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (job.Status != JobStatus.Running) return await ClaimAsync(modemId, connectionId, ct);
        var reset = await db.Buildings.Where(x => x.Id == building).Select(x => x.ResetViaNetworkLayer).FirstAsync(ct);
        var tries = job.FailedBy.Count(x => x == modemId);
        // Kullanıcı tek sayaç okuttuysa son denemede hat da yoklanır.
        var probe = tries == options.TriesPerModem - 1 && await db.ReadingBatches.AnyAsync(x => x.Id == job.BatchId && x.Reason == BatchReason.SingleMeter, ct);
        return new(job.Id, meter!.Number, meter.UseFcb, reset, tries, probe);
    }

    /// <summary>
    /// Okunan değeri yazar. Okuma sürerken sayaç silindi, numarası değişti, modem taşındı veya iş iptal edildiyse sonuç atılır:
    /// eski kimliğe veya eski binaya hiçbir şey yazılmaz.
    /// </summary>
    public Task CompleteAsync(Guid jobId, Guid connectionId, MBusTelegram telegram, bool usedFcb, bool usedReset, CancellationToken ct) => WriteAsync(jobId, connectionId, async (job, meter, modem) =>
    {
        var at = Now;
        var v = telegram.ValuesFor(meter.Type);
        (meter.LastAttemptAt, meter.Manufacturer, meter.ModelVersion, meter.UseFcb, meter.ReachedByModemId) = (at, telegram.Manufacturer, telegram.Version, usedFcb, modem.Id);
        // Binanın istediği sıfırlama biçimi yeni öğrenildiyse bekleyen sayaçlar bu biçimle baştan denenir.
        if (await db.Buildings.Where(x => x.Id == job.BuildingId && x.ResetViaNetworkLayer != usedReset).ExecuteUpdateAsync(s => s.SetProperty(x => x.ResetViaNetworkLayer, usedReset), ct) == 1)
            await db.ReadingJobs.Where(x => x.BuildingId == job.BuildingId && x.Status == JobStatus.Pending).ExecuteUpdateAsync(s => s.SetProperty(x => x.FailedBy, new List<Guid>()), ct);
        if (v.Index is not { } index || index < 0) return await FailOnceAsync(job, meter, modem, "Yanıtta endeks bulunamadı. Sayaç tipi yanlış seçilmiş olabilir.", ct);
        if (meter.FirstIndex > index)
            return FailForGood(job, meter, $"Okunan endeks ({Text(index)}) dönemin ilk endeksinden ({Text(meter.FirstIndex.Value)}) küçük. Sayaç değiştiyse \"Sayaç değişti\" işlemini yapın.");
        (meter.FlowTemp, meter.ReturnTemp, meter.VolumeFlow) = (v.FlowTemp, v.ReturnTemp, v.VolumeFlow);
        meter.Record(index, at);
        if (v.ReturnTemp - v.FlowTemp > 2)
        {
            meter.Problem = "Dönüş suyu gidişten sıcak. Hortumlar veya sıcaklık uçları ters bağlanmış olabilir.";
            Event(job, DeviceEventKind.MeterWarning, meter.Problem);
        }
        db.Add(new Reading { ResellerId = meter.ResellerId, MeterId = meter.Id, MeterNumber = meter.Number, At = at, Source = ReadingSource.Modem, Index = index, FlowTemp = v.FlowTemp, ReturnTemp = v.ReturnTemp, VolumeFlow = v.VolumeFlow, ModemId = modem.Id });
        Finish(job, JobStatus.Done, null);
        return true;
    }, ct);

    public Task FailAsync(Guid jobId, Guid connectionId, string problem, CancellationToken ct) =>
        WriteAsync(jobId, connectionId, (job, meter, modem) => FailOnceAsync(job, meter, modem, problem, ct), ct);

    private async Task WriteAsync(Guid jobId, Guid connectionId, Func<ReadingJob, Meter, Modem, Task<bool>> write, CancellationToken ct)
    {
        try
        {
            var job = await db.ReadingJobs.FirstOrDefaultAsync(x => x.Id == jobId && x.Status == JobStatus.Running && x.LeaseOwner == connectionId, ct);
            if (job is null) return;
            var meter = await db.Meters.FirstOrDefaultAsync(x => x.Id == job.MeterId, ct);
            var modem = await db.Modems.FirstOrDefaultAsync(x => x.Id == job.ModemId && x.BuildingId == job.BuildingId && x.ConnectionId == connectionId, ct);
            if (meter is null) Finish(job, JobStatus.Cancelled, "Sayaç silindi.");
            else if (modem is null || meter.Number != job.MeterNumber) Release(job);
            else await write(job, meter, modem);
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Sayaç veya iş tam bu anda değişti. Okuma hiçbir şey yazmadan bırakılır, iş hâlâ açıksa yeniden denenir.
            db.ChangeTracker.Clear();
            await db.ReadingJobs.Where(x => x.Id == jobId && x.Status == JobStatus.Running && x.LeaseOwner == connectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Pending).SetProperty(x => x.LeaseOwner, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
        }
    }

    private async Task<bool> FailOnceAsync(ReadingJob job, Meter meter, Modem modem, string problem, CancellationToken ct)
    {
        job.FailedBy = [.. job.FailedBy, modem.Id];
        job.Problem = problem;
        var since = Now - Modem.OnlineFor;
        var online = await db.Modems.Where(x => x.BuildingId == job.BuildingId && (x.Id == modem.Id || x.HeartbeatAt > since)).Select(x => x.Id).ToListAsync(ct);
        bool Exhausted(Guid id) => job.FailedBy.Count(x => x == id) >= options.TriesPerModem;
        if (online.All(Exhausted)) return FailForGood(job, meter, problem);
        // Hep ulaşan modem artık ulaşamıyorsa diğer modemler de denesin.
        if (meter.ReachedByModemId == modem.Id && Exhausted(modem.Id)) meter.ReachedByModemId = null;
        Release(job);
        return false;
    }

    private bool FailForGood(ReadingJob job, Meter meter, string problem)
    {
        (meter.IsDefective, meter.Problem, meter.LastAttemptAt) = (true, problem, Now);
        Event(job, DeviceEventKind.MeterFailed, problem);
        Finish(job, JobStatus.Failed, problem);
        return false;
    }

    private void Event(ReadingJob job, DeviceEventKind kind, string detail) =>
        db.Add(new DeviceEvent { ResellerId = job.ResellerId, Kind = kind, BuildingId = job.BuildingId, MeterId = job.MeterId, ModemId = job.ModemId, Detail = $"{job.MeterNumber}: {detail}" });
    private static string Text(double v) => v.ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
    private static void Release(ReadingJob job) => (job.Status, job.LeaseOwner, job.LeaseUntil) = (JobStatus.Pending, null, null);
    private void Finish(ReadingJob job, JobStatus status, string? problem) => (job.Status, job.Problem, job.FinishedAt, job.LeaseOwner, job.LeaseUntil) = (status, problem, Now, null, null);

    /// <summary>Günlük okuma: fatura gününde ve "kaç günde bir" gününde. Aynı bina için günde bir kez başlar, servis yeniden açılsa da tekrarlanmaz.</summary>
    public async Task<int> StartDailyAsync(CancellationToken ct)
    {
        var today = Subscription.Today(clock);
        var lastDay = DateTime.DaysInMonth(today.Year, today.Month);
        var due = await db.Buildings.Where(x => x.ReadingEveryDays != null && (x.LastAutoReadOn == null || x.LastAutoReadOn < today)
                && ((x.InvoiceDay > lastDay ? lastDay : x.InvoiceDay) == today.Day || today.Day % x.ReadingEveryDays == 0) && db.Modems.Any(m => m.BuildingId == x.Id))
            .Select(x => new { x.Id, x.ResellerId }).ToListAsync(ct);
        var packages = await db.Resellers.Select(x => new { x.Id, x.Package.StartsOn, x.Package.EndsOn }).ToDictionaryAsync(x => x.Id, ct);
        var started = 0;
        foreach (var b in due)
        {
            if (!packages.TryGetValue(b.ResellerId, out var p) || Subscription.IsReadOnly(Subscription.State(p.StartsOn, p.EndsOn, today))) continue;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.Buildings.Where(x => x.Id == b.Id && (x.LastAutoReadOn == null || x.LastAutoReadOn < today)).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastAutoReadOn, today), ct) == 1
                && await queue.StartAsync(b.Id, BatchReason.Daily, null, ct) is not null) started++;
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }
        return started;
    }

    /// <summary>Hiç sahip bulamayan işleri ve eski kayıtları temizler.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var (now, stale, old) = (Now, Now - GatewayWorkOptions.PendingFor, Now - GatewayWorkOptions.KeepFor);
        await db.ReadingJobs.Where(x => x.CreatedAt < stale && (x.Status == JobStatus.Pending || x.Status == JobStatus.Running && x.LeaseUntil < now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Failed).SetProperty(x => x.Problem, "Modem bağlı olmadığı için okunamadı.").SetProperty(x => x.FinishedAt, now)
                .SetProperty(x => x.LeaseOwner, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
        await db.ReadingJobs.Where(x => x.FinishedAt < old).ExecuteDeleteAsync(ct);
        await db.ReadingBatches.Where(x => x.CreatedAt < old && !db.ReadingJobs.Any(j => j.BatchId == x.Id)).ExecuteDeleteAsync(ct);
        await db.DeviceEvents.Where(x => x.CreatedAt < old).ExecuteDeleteAsync(ct);
        await db.UnknownModems.Where(x => x.LastSeenAt < old).ExecuteDeleteAsync(ct);
    }
}
