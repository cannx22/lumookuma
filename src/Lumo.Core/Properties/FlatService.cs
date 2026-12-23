using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Properties;

public sealed record MeterDto(Guid Id, string Number, MeterType Type, ReadingMethod Method, Room? Room, DateOnly? InstalledOn, double? FirstIndex, double? LastIndex, double CarriedUsage, double? Usage,
    DateTime? TermFirstReadingAt, DateTime? TermLastReadingAt, DateTime? LastAttemptAt, bool IsDefective, string? Problem, double? FlowTemp, double? ReturnTemp, double? VolumeFlow,
    string? Manufacturer, SharingType Sharing, int? ManipulationRate, bool SharingIsPersistent, bool IsExempt, decimal? ExemptAmount);
public sealed record FlatDto(Guid Id, int SubscriberNo, string Number, FlatType Type, float FloorArea, int? Floor, string? Facade, string? OccupantName, string? Phone, string? Email,
    bool PhoneConsent, bool EmailConsent, bool IsManager, bool IsIncludedInShared, bool IsServiceFeeExempt, IReadOnlyList<MeterDto> Meters);
public sealed record SaveFlat(string? Number, FlatType Type, float FloorArea, int? Floor, string? Facade, string? OccupantName, string? Phone, string? Email,
    bool PhoneConsent, bool EmailConsent, bool IsManager, bool IsIncludedInShared, bool IsServiceFeeExempt);
/// <param name="FirstIndex">Endeksler yalnızca yeni sayaçta kullanılır; sonradan <see cref="SaveIndex"/> ile değişir. Böylece açık kalmış bir düzenleme ekranı yeni okumayı ezemez.</param>
public sealed record SaveMeter(string? Number, MeterType Type, ReadingMethod Method, Room? Room, DateOnly? InstalledOn, double? FirstIndex, double? LastIndex, bool IsExempt, decimal? ExemptAmount);
public sealed record ReplaceMeter(string? NewNumber, double? OldLastIndex, double? NewFirstIndex);
/// <param name="FirstIndex">Boşsa dönemin ilk endeksi değişmez.</param>
public sealed record SaveIndex(double? FirstIndex, double? Index);
public sealed record SaveSharing(SharingType Sharing, int? ManipulationRate, bool IsPersistent);
public sealed record ReadingDto(DateTime At, string MeterNumber, double Index, ReadingSource Source, double? FlowTemp, double? ReturnTemp, double? VolumeFlow);

public sealed class FlatService(AppDb db, CurrentUser current, PackageService packages, RecordCloser closer, ReadingQueue queue, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<FlatDto>> ListAsync(Guid buildingId, CancellationToken ct)
    {
        if (!await db.Buildings.AnyAsync(x => x.Id == buildingId, ct)) throw AppException.NotFound("Bina");
        var flats = await db.Flats.AsNoTracking().Where(x => x.BuildingId == buildingId).Include(x => x.Meters).OrderBy(x => x.SortKey).ToListAsync(ct);
        return flats.Select(f => new FlatDto(f.Id, f.SubscriberNo, f.Number, f.Type, f.FloorArea, f.Floor, f.Facade, f.OccupantName, f.Phone, f.Email, f.PhoneConsent, f.EmailConsent, f.IsManager,
            f.IsIncludedInShared, f.IsServiceFeeExempt, f.Meters.OrderBy(m => m.Type).ThenBy(m => m.CreatedAt).Select(ToDto).ToList())).ToList();
    }

    private static MeterDto ToDto(Meter m) => new(m.Id, m.Number, m.Type, m.Method, m.Room, m.InstalledOn, m.FirstIndex, m.LastIndex, m.CarriedUsage, m.Usage, m.TermFirstReadingAt, m.TermLastReadingAt,
        m.LastAttemptAt, m.IsDefective, m.Problem, m.FlowTemp, m.ReturnTemp, m.VolumeFlow, m.Manufacturer, m.Sharing, m.ManipulationRate, m.SharingIsPersistent, m.IsExempt, m.ExemptAmount);

    public async Task<Guid> CreateAsync(Guid buildingId, SaveFlat input, CancellationToken ct)
    {
        if (!await db.Buildings.AnyAsync(x => x.Id == buildingId, ct)) throw AppException.NotFound("Bina");
        var f = new Flat { ResellerId = current.RequireReseller(), BuildingId = buildingId, Number = "" };
        await ApplyAsync(f, input, ct);
        db.Add(f);
        await db.SaveChangesAsync(ct);
        return f.Id;
    }

    public async Task UpdateAsync(Guid id, SaveFlat input, CancellationToken ct)
    {
        await ApplyAsync(await FindAsync(id, ct), input, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var f = await FindAsync(id, ct);
        await closer.CloseFlatsAsync([f], ct);
        db.Audit("flat.delete", id, f.Number);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<Guid> AddMeterAsync(Guid flatId, SaveMeter input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var f = await FindAsync(flatId, ct);
        var m = new Meter { ResellerId = f.ResellerId, BuildingId = f.BuildingId, FlatId = f.Id, Number = "" };
        await ApplyAsync(m, input, ct);
        // Biri boşsa diğeri onun yerine geçer (eski sistemdeki gibi).
        if ((input.LastIndex ?? input.FirstIndex) is { } last)
        {
            m.FirstIndex = input.FirstIndex ?? last;
            m.Record(last, Now);
            AddReading(m, last, ReadingSource.Manual);
        }
        await packages.RequireRoomAsync(f.ResellerId, 0, 1, ct);
        db.Add(m);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return m.Id;
    }

    /// <summary>Numara değişirse aynı kayıt yeni numarayla okunmaya devam eder; eski numara yalnızca okuma geçmişinde kalır.</summary>
    public async Task UpdateMeterAsync(Guid id, SaveMeter input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await FindMeterAsync(id, ct);
        var old = m.Number;
        await ApplyAsync(m, input, ct);
        if (m.Number != old)
        {
            m.ForgetDevice();
            db.Audit("meter.number", id, $"{old} -> {m.Number}");
        }
        if (m.Method == ReadingMethod.Manual) await queue.CancelMetersAsync([id], ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteMeterAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await FindMeterAsync(id, ct);
        await closer.CloseMetersAsync([m], ct);
        db.Audit("meter.delete", id, m.Number);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Sökülen sayacın dönem içi tüketimi saklanır, yeni sayaç kendi endeksiyle devam eder.</summary>
    public async Task ReplaceMeterAsync(Guid id, ReplaceMeter input, CancellationToken ct)
    {
        var m = await FindMeterAsync(id, ct);
        var v = new Validator();
        var number = await NumberAsync(v, "newNumber", input.NewNumber, m, ct);
        v.Check(number != m.Number, "newNumber", "Yeni sayacın numarası eskisiyle aynı.");
        CheckIndex(v, "oldLastIndex", input.OldLastIndex, true);
        CheckIndex(v, "newFirstIndex", input.NewFirstIndex, true);
        v.Check(input.OldLastIndex is null || m.FirstIndex is null || input.OldLastIndex >= m.FirstIndex, "oldLastIndex", $"Dönemin ilk endeksinden ({m.FirstIndex}) küçük olamaz.");
        v.ThrowIfInvalid();
        var (last, first) = (input.OldLastIndex!.Value, input.NewFirstIndex!.Value);
        db.Add(new MeterReplacement { ResellerId = m.ResellerId, MeterId = id, OldNumber = m.Number, NewNumber = number, OldFirstIndex = m.FirstIndex, OldLastIndex = last, NewFirstIndex = first, UserId = current.UserId });
        AddReading(m, last, ReadingSource.Replacement);
        db.Audit("meter.replace", id, $"{m.Number} -> {number}");
        m.CarriedUsage += last - (m.FirstIndex ?? last);
        m.Number = number;
        m.FirstIndex = first;
        m.ForgetDevice();
        m.Record(first, Now);
        AddReading(m, first, ReadingSource.Replacement);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetIndexAsync(Guid id, SaveIndex input, CancellationToken ct)
    {
        var m = await FindMeterAsync(id, ct);
        var v = new Validator();
        CheckIndex(v, "firstIndex", input.FirstIndex);
        CheckIndex(v, "index", input.Index, true);
        var first = input.FirstIndex ?? m.FirstIndex;
        v.Check(input.Index is null || first is null || input.Index >= first, "index", $"İlk endeksten ({first}) küçük olamaz.");
        v.ThrowIfInvalid();
        if (input.FirstIndex is not null && input.FirstIndex != m.FirstIndex) db.Audit("meter.first-index", id, $"{m.Number}: {m.FirstIndex} -> {input.FirstIndex}");
        m.FirstIndex = first;
        m.Record(input.Index!.Value, Now);
        AddReading(m, input.Index.Value, ReadingSource.Manual);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetSharingAsync(Guid id, SaveSharing input, CancellationToken ct)
    {
        var m = await FindMeterAsync(id, ct);
        var v = new Validator();
        v.Check(Enum.IsDefined(input.Sharing), "sharing", "Paylaşım tipi seçin.");
        v.Check(m.Type == MeterType.Calorimeter || input is { Sharing: SharingType.None, ManipulationRate: null }, "sharing", "Paylaşım tipi yalnızca kalorimetrede kullanılır.");
        v.Check(input.ManipulationRate is null or (>= 0 and <= 100), "manipulationRate", "0 ile 100 arasında olmalıdır.");
        v.ThrowIfInvalid();
        (m.Sharing, m.ManipulationRate, m.SharingIsPersistent) = (input.Sharing, input.ManipulationRate, input.IsPersistent);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ReadingDto>> ReadingsAsync(Guid meterId, CancellationToken ct)
    {
        await FindMeterAsync(meterId, ct);
        return await db.Readings.Where(x => x.MeterId == meterId).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(200)
            .Select(x => new ReadingDto(x.At, x.MeterNumber, x.Index, x.Source, x.FlowTemp, x.ReturnTemp, x.VolumeFlow)).ToListAsync(ct);
    }

    private void AddReading(Meter m, double index, ReadingSource source) =>
        db.Add(new Reading { ResellerId = m.ResellerId, MeterId = m.Id, MeterNumber = m.Number, At = Now, Source = source, Index = index, UserId = current.UserId });

    private async Task<Flat> FindAsync(Guid id, CancellationToken ct) => await db.Flats.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Daire");
    private async Task<Meter> FindMeterAsync(Guid id, CancellationToken ct) => await db.Meters.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Sayaç");

    private async Task ApplyAsync(Flat f, SaveFlat input, CancellationToken ct)
    {
        var v = new Validator();
        f.Number = v.Required("number", input.Number, 20);
        v.Check(Enum.IsDefined(input.Type), "type", "Tip seçin.");
        v.Check(input.FloorArea is > 0 and <= 100_000, "floorArea", "Sıfırdan büyük bir alan girin.");
        v.Check(input.Floor is null or (>= -20 and <= 200), "floor", "Geçerli bir kat girin.");
        f.Facade = v.Optional("facade", input.Facade, 50);
        f.OccupantName = v.Optional("occupantName", input.OccupantName, 150);
        f.Phone = v.Optional("phone", input.Phone, 30);
        f.Email = string.IsNullOrWhiteSpace(input.Email) ? null : v.Email("email", input.Email);
        var key = Flat.MakeSortKey(f.Number);
        v.Check(!await db.Flats.AnyAsync(x => x.BuildingId == f.BuildingId && x.SortKey == key && x.Id != f.Id, ct), "number", "Bu binada aynı numaralı bir daire var.");
        v.ThrowIfInvalid();
        (f.Type, f.FloorArea, f.Floor) = (input.Type, input.FloorArea, input.Floor);
        (f.PhoneConsent, f.EmailConsent, f.IsManager, f.IsIncludedInShared, f.IsServiceFeeExempt) = (input.PhoneConsent, input.EmailConsent, input.IsManager, input.IsIncludedInShared, input.IsServiceFeeExempt);
    }

    private async Task ApplyAsync(Meter m, SaveMeter input, CancellationToken ct)
    {
        var v = new Validator();
        v.Check(Enum.IsDefined(input.Type), "type", "Sayaç tipi seçin.");
        v.Check(Enum.IsDefined(input.Method), "method", "Okuma şekli seçin.");
        v.Check(input.Room is null || Enum.IsDefined(input.Room.Value), "room", "Oda seçin.");
        var number = await NumberAsync(v, "number", input.Number, m, ct);
        if (input.Method == ReadingMethod.Modem)
            v.Check(MBusNumber.IsValid(number), "number", "Modemle okunan sayaç numarası en fazla 8 haneli ve yalnızca rakam olmalıdır.");
        CheckIndex(v, "firstIndex", input.FirstIndex);
        CheckIndex(v, "lastIndex", input.LastIndex);
        v.Check(input.FirstIndex is null || input.LastIndex is null || input.LastIndex >= input.FirstIndex, "lastIndex", "Son endeks ilk endeksten küçük olamaz.");
        v.Check(input.ExemptAmount is null or (>= 0 and < 100_000_000), "exemptAmount", "Geçerli bir tutar girin.");
        v.ThrowIfInvalid();

        if (m.Type != input.Type && input.Type != MeterType.Calorimeter) (m.Sharing, m.ManipulationRate, m.SharingIsPersistent) = (SharingType.None, null, false);
        (m.Number, m.Type, m.Method, m.Room, m.InstalledOn) = (number, input.Type, input.Method, input.Room, input.InstalledOn);
        (m.IsExempt, m.ExemptAmount) = (input.IsExempt, input is { IsExempt: true, ExemptAmount: > 0 } ? input.ExemptAmount : null);
    }

    private async Task<string> NumberAsync(Validator v, string field, string? value, Meter m, CancellationToken ct)
    {
        var number = Meter.NormalizeNumber(v.Required(field, value, 30));
        v.Check(number.Length is > 0 and <= 20, field, "En fazla 20 harf veya rakam girin.");
        // "00123" ile "123" aynı sayaçtır; modemden ikisi de aynı gelir.
        var bare = number.TrimStart('0');
        v.Check(!await db.Meters.AnyAsync(x => x.BuildingId == m.BuildingId && x.Id != m.Id && x.Number.TrimStart('0') == bare, ct), field, "Bu numara binadaki başka bir sayaçta kayıtlı.");
        return number;
    }

    private static void CheckIndex(Validator v, string field, double? value, bool required = false)
    {
        v.Check(!required || value is not null, field, "Bu alan zorunludur.");
        v.Check(value is null || double.IsFinite(value.Value) && value is >= 0 and < 1e12, field, "Geçerli bir endeks girin.");
    }
}

public static class MBusNumber
{
    public static bool IsValid(string number) => number.TrimStart('0') is { Length: > 0 and <= 8 } n && n.All(char.IsAsciiDigit);
}
