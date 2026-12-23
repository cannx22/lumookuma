using Lumo.Core.Common;
using Lumo.Core.Properties;

namespace Lumo.Core.Metering;

public class Modem : Entity, IResellerOwned, ISoftDelete, ISearchable
{
    public Guid ResellerId { get; init; }
    /// <summary>Modemi tanıtan 15 haneli numara. Sistem genelinde benzersizdir; ilişkiler yine de Id ile kurulur.</summary>
    public required string Imei { get; set; }
    public string? Name { get; set; }
    public Guid? BuildingId { get; set; }
    public Building? Building { get; set; }

    /// <summary>Kayıtlı IMEI'den ilk veri geldiği an.</summary>
    public DateTime? ActivatedAt { get; set; }
    public DateTime? LastDataAt { get; set; }
    /// <summary>Açık bağlantının kimliği. Aynı modem yeniden bağlanınca eski bağlantı geçersiz olur.</summary>
    public Guid? ConnectionId { get; set; }
    public DateTime? ConnectedAt { get; set; }
    /// <summary>Bağlantı açıkken düzenli yenilenir. Servis çökse bile modem bir süre sonra çevrimdışı görünür.</summary>
    public DateTime? HeartbeatAt { get; set; }
    public string? Version { get; set; }
    public string? Address { get; set; }
    public bool ReportsFault { get; set; }

    public DateTime? DeletedAt { get; set; }
    public string SearchText { get; set; } = "";
    public IEnumerable<string?> SearchParts() => [Imei, Name];

    public static readonly TimeSpan OnlineFor = TimeSpan.FromSeconds(90);
}

/// <summary>Kayıtlı olmayan IMEI'lerin bağlanma denemeleri. Verisi işlenmez. Yalnızca sistem yöneticisi görür.</summary>
public class UnknownModem
{
    public required string Imei { get; init; }
    public string? Address { get; set; }
    public DateTime FirstSeenAt { get; init; }
    public DateTime LastSeenAt { get; set; }
    public int Count { get; set; }
}

public static class Imei
{
    public static string Normalize(string? value) => new((value ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '/' or '.')).ToArray());

    public static bool IsValid(string value)
    {
        if (value.Length != 15 || !value.All(char.IsAsciiDigit) || value.Distinct().Count() == 1) return false;
        var sum = 0;
        for (var i = 0; i < 15; i++)
        {
            var d = value[i] - '0';
            if (i % 2 == 1) d = d * 2 > 9 ? d * 2 - 9 : d * 2;
            sum += d;
        }
        return sum % 10 == 0;
    }
}

public enum BatchReason { Manual = 0, Daily = 1, ModemAssigned = 2, SingleMeter = 3 }
public class ReadingBatch : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid BuildingId { get; init; }
    public BatchReason Reason { get; init; }
    public Guid? UserId { get; init; }
}

public enum JobStatus { Pending = 0, Running = 1, Done = 2, Failed = 3, Cancelled = 4 }

/// <summary>
/// Bir sayacın okunma işi. Kilit yoktur: işi alan bağlantı süreli kira yazar. Bağlantı koparsa veya sunucu kapanırsa
/// kira dolunca iş kendiliğinden yeniden alınabilir. Bir sayacın aynı anda en çok bir açık işi olur.
/// </summary>
public class ReadingJob : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid BatchId { get; set; }
    public Guid BuildingId { get; init; }
    public Guid MeterId { get; init; }
    public JobStatus Status { get; set; }
    public int Sort { get; init; }
    public Guid? LeaseOwner { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public Guid? ModemId { get; set; }
    /// <summary>İşe başlandığında okunan sayaç numarası. Okuma sırasında numara değişirse sonuç yazılmaz.</summary>
    public string? MeterNumber { get; set; }
    /// <summary>Başarısız her deneme için deneyen modem.</summary>
    public List<Guid> FailedBy { get; set; } = [];
    public int Claims { get; set; }
    public string? Problem { get; set; }
    public DateTime? FinishedAt { get; set; }
    public uint Version { get; set; }

    public static readonly JobStatus[] Open = [JobStatus.Pending, JobStatus.Running];
}

public enum DeviceEventKind { ModemActivated = 0, ModemConnected = 1, ModemDisconnected = 2, ModemMoved = 3, MeterFailed = 4, MeterWarning = 5, ReadingStarted = 6, ReadingCancelled = 7 }
/// <summary>Modem ve okuma olayları. 90 gün saklanır.</summary>
public class DeviceEvent : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public DeviceEventKind Kind { get; init; }
    public Guid? BuildingId { get; init; }
    public Guid? ModemId { get; init; }
    public Guid? MeterId { get; init; }
    public string? Detail { get; init; }
}
