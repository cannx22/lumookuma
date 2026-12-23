using Lumo.Core.Common;
using Lumo.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Resellers;

/// <summary>Bayinin güncel paketi. Boş sınır sınırsız, boş tarih süresiz demektir.</summary>
public class ResellerPackage
{
    public int? BuildingLimit { get; set; }
    public int? MeterLimit { get; set; }
    public DateOnly? StartsOn { get; set; }
    /// <summary>Aboneliğin geçerli olduğu son gün.</summary>
    public DateOnly? EndsOn { get; set; }
}

/// <summary>Her paket değişikliğinin kaydı. İleride ödeme eklenince ödeme bu kayda bağlanır.</summary>
public class PackageChange : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public int? BuildingLimit { get; init; }
    public int? MeterLimit { get; init; }
    public DateOnly? StartsOn { get; init; }
    public DateOnly? EndsOn { get; init; }
    public Guid? ChangedBy { get; init; }
    public string? Note { get; init; }
}

public enum SubscriptionState { Active, EndingSoon, Grace, Expired, NotStarted }

public sealed record SavePackage(int? BuildingLimit, int? MeterLimit, DateOnly? StartsOn, DateOnly? EndsOn, string? Note);
public sealed record PackageUsage(int Buildings, int? BuildingLimit, int Meters, int? MeterLimit, DateOnly? StartsOn, DateOnly? EndsOn, SubscriptionState State, int? DaysLeft, DateOnly? ReadOnlyFrom);

public static class Subscription
{
    public const int WarningDays = 30, GraceDays = 7;
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    /// <summary>Gün hesabı Türkiye saatine göredir; sunucunun saat dilimine bağlı değildir.</summary>
    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(Now(clock));
    public static DateTime Now(TimeProvider clock) => TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, Istanbul);

    public static SubscriptionState State(DateOnly? startsOn, DateOnly? endsOn, DateOnly today) =>
        startsOn > today ? SubscriptionState.NotStarted
        : endsOn is not { } end || end.AddDays(-WarningDays) > today ? SubscriptionState.Active
        : end >= today ? SubscriptionState.EndingSoon
        : end.AddDays(GraceDays) >= today ? SubscriptionState.Grace
        : SubscriptionState.Expired;

    /// <summary>Bu durumda kayıt değiştirilemez ve okuma yapılmaz; eski veriler görülür.</summary>
    public static bool IsReadOnly(SubscriptionState state) => state is SubscriptionState.Expired or SubscriptionState.NotStarted;
}

public sealed class PackageService(AppDb db, TimeProvider clock, AccessScope scope)
{
    public async Task<PackageUsage> GetAsync(Guid resellerId, CancellationToken ct)
    {
        var p = await db.Resellers.AsNoTracking().Where(x => x.Id == resellerId).Select(x => x.Package).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Bayi");
        var today = Subscription.Today(clock);
        return new(await db.Buildings.CountAsync(x => x.ResellerId == resellerId, ct), p.BuildingLimit, await db.Meters.CountAsync(x => x.ResellerId == resellerId, ct), p.MeterLimit,
            p.StartsOn, p.EndsOn, Subscription.State(p.StartsOn, p.EndsOn, today), p.EndsOn?.DayNumber - today.DayNumber, p.EndsOn?.AddDays(Subscription.GraceDays + 1));
    }

    public async Task SaveAsync(Guid resellerId, SavePackage input, CancellationToken ct)
    {
        var v = new Validator();
        v.Check(input.BuildingLimit is null or (>= 0 and <= 1_000_000), "buildingLimit", "Geçerli bir sayı girin.");
        v.Check(input.MeterLimit is null or (>= 0 and <= 10_000_000), "meterLimit", "Geçerli bir sayı girin.");
        v.Check(input.StartsOn is null || input.EndsOn is null || input.EndsOn >= input.StartsOn, "endsOn", "Bitiş tarihi başlangıçtan önce olamaz.");
        var note = v.Optional("note", input.Note, 300);
        v.ThrowIfInvalid();
        var reseller = await db.Resellers.FirstOrDefaultAsync(x => x.Id == resellerId, ct) ?? throw AppException.NotFound("Bayi");
        (reseller.Package.BuildingLimit, reseller.Package.MeterLimit, reseller.Package.StartsOn, reseller.Package.EndsOn) = (input.BuildingLimit, input.MeterLimit, input.StartsOn, input.EndsOn);
        db.Add(new PackageChange { ResellerId = resellerId, BuildingLimit = input.BuildingLimit, MeterLimit = input.MeterLimit, StartsOn = input.StartsOn, EndsOn = input.EndsOn, ChangedBy = scope.UserId, Note = note });
        db.Audit("reseller.package", resellerId, reseller.Name, resellerId);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> IsReadOnlyAsync(Guid resellerId, CancellationToken ct)
    {
        var p = await db.Resellers.Where(x => x.Id == resellerId).Select(x => new { x.Package.StartsOn, x.Package.EndsOn }).FirstOrDefaultAsync(ct);
        return p is null || Subscription.IsReadOnly(Subscription.State(p.StartsOn, p.EndsOn, Subscription.Today(clock)));
    }

    /// <summary>
    /// Sınırı denetler. Çağıran açık bir işlem içinde olmalıdır: bayi satırı kilitlenir, böylece aynı anda gelen iki istek sınırı birlikte aşamaz.
    /// </summary>
    public async Task RequireRoomAsync(Guid resellerId, int buildings, int meters, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Paket sınırı işlem içinde denetlenmelidir.");
        if (buildings == 0 && meters == 0) return;
        await db.Database.ExecuteSqlAsync($"select 1 from resellers where id = {resellerId} for update", ct);
        var p = await db.Resellers.Where(x => x.Id == resellerId).Select(x => new { x.Package.BuildingLimit, x.Package.MeterLimit }).FirstAsync(ct);
        if (buildings > 0 && p.BuildingLimit is { } bl && await db.Buildings.CountAsync(x => x.ResellerId == resellerId, ct) is var b && b + buildings > bl)
            throw AppException.Rule("building_limit", $"Paketinizin bina sınırına ulaştınız ({b}/{bl}). Artırmak için sağlayıcınızla görüşün.");
        if (meters > 0 && p.MeterLimit is { } ml && await db.Meters.CountAsync(x => x.ResellerId == resellerId, ct) is var m && m + meters > ml)
            throw AppException.Rule("meter_limit", $"Paketinizin sayaç sınırı yetmiyor ({m}/{ml}, eklenecek {meters}). Artırmak için sağlayıcınızla görüşün.");
    }
}
