using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Properties;

namespace Lumo.Core.Metering;

public enum ReadingMethod
{
    /// <summary>Endeks elle veya Excel ile girilir.</summary>
    Manual = 0,
    /// <summary>Modem üzerinden M-Bus ile okunur.</summary>
    Modem = 1
}
public enum Room { LivingRoom = 0, Lounge = 1, Kitchen = 2, Hallway = 3, KidsRoom1 = 4, KidsRoom2 = 5, Bathroom1 = 6, Bathroom2 = 7, DressingRoom = 8, Bedroom = 9, StudyRoom = 10 }
public enum ReadingSource { Modem = 0, Manual = 1, Excel = 2, Replacement = 3 }

public class Meter : Entity, IResellerOwned, ISoftDelete
{
    public Guid ResellerId { get; init; }
    public Guid BuildingId { get; init; }
    public Guid FlatId { get; init; }
    public Flat Flat { get; set; } = null!;
    /// <summary>Sayacın üzerindeki numara. Değişebilir; hiçbir ilişki bununla kurulmaz.</summary>
    public required string Number { get; set; }
    public MeterType Type { get; set; }
    public ReadingMethod Method { get; set; } = ReadingMethod.Modem;
    public Room? Room { get; set; }
    public DateOnly? InstalledOn { get; set; }

    // Dönem endeksleri
    public double? FirstIndex { get; set; }
    public double? LastIndex { get; set; }
    public DateTime? FirstReadingAt { get; set; }
    public DateTime? TermFirstReadingAt { get; set; }
    public DateTime? TermLastReadingAt { get; set; }
    /// <summary>Dönem içinde sökülen sayacın tüketimi. Yeni sayacınkine eklenir.</summary>
    public double CarriedUsage { get; set; }

    // Son okuma durumu
    public DateTime? LastAttemptAt { get; set; }
    public bool IsDefective { get; set; }
    /// <summary>Son denemenin sorunu; okuma başarılıysa boştur.</summary>
    public string? Problem { get; set; }
    public double? FlowTemp { get; set; }
    public double? ReturnTemp { get; set; }
    public double? VolumeFlow { get; set; }
    public string? Manufacturer { get; set; }
    public int? ModelVersion { get; set; }
    /// <summary>Sayacın hangi seçme komutuna yanıt verdiği; ilk başarılı okumada öğrenilir.</summary>
    public bool? UseFcb { get; set; }
    /// <summary>Çok modemli binada bu sayaca ulaşabilen modem; ilk başarılı okumada öğrenilir.</summary>
    public Guid? ReachedByModemId { get; set; }

    // Paylaşım ve muafiyet
    public SharingType Sharing { get; set; } = SharingType.None;
    public int? ManipulationRate { get; set; }
    public bool SharingIsPersistent { get; set; }
    public bool IsExempt { get; set; }
    public decimal? ExemptAmount { get; set; }

    public DateTime? DeletedAt { get; set; }
    public uint Version { get; set; }

    public double? Usage => FirstIndex is { } f && LastIndex is { } l && l - f + CarriedUsage >= 0 ? l - f + CarriedUsage : null;

    /// <summary>Yeni endeksi işler. İlk endeks yoksa aynı değer ilk endeks olur (eski sistemdeki gibi).</summary>
    public void Record(double index, DateTime at)
    {
        FirstIndex ??= index;
        FirstReadingAt = FirstReadingAt is null || FirstReadingAt > at ? at : FirstReadingAt;
        TermFirstReadingAt ??= at;
        (LastIndex, TermLastReadingAt, LastAttemptAt) = (index, at, at);
        (IsDefective, Problem) = (false, null);
    }

    /// <summary>Sayaç fiziksel olarak başka bir sayaç olunca eskisine ait öğrenilmiş bilgiler silinir.</summary>
    public void ForgetDevice()
    {
        (UseFcb, ReachedByModemId, Manufacturer, ModelVersion, FlowTemp, ReturnTemp, VolumeFlow) = (null, null, null, null, null, null, null);
        (IsDefective, Problem, LastAttemptAt) = (false, null, null);
    }

    public static string NormalizeNumber(string? value) => new((value ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}

/// <summary>Kabul edilen her okuma. Sayaç silinse veya numarası değişse de saklanır.</summary>
public class Reading : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid MeterId { get; init; }
    /// <summary>Okuma anındaki sayaç numarası.</summary>
    public required string MeterNumber { get; init; }
    public DateTime At { get; init; }
    public ReadingSource Source { get; init; }
    public double Index { get; init; }
    public double? FlowTemp { get; init; }
    public double? ReturnTemp { get; init; }
    public double? VolumeFlow { get; init; }
    public Guid? ModemId { get; init; }
    public Guid? UserId { get; init; }
}

public class MeterReplacement : Entity, IResellerOwned
{
    public Guid ResellerId { get; init; }
    public Guid MeterId { get; init; }
    public required string OldNumber { get; init; }
    public required string NewNumber { get; init; }
    public double? OldFirstIndex { get; init; }
    public double OldLastIndex { get; init; }
    public double NewFirstIndex { get; init; }
    public Guid? UserId { get; init; }
}
