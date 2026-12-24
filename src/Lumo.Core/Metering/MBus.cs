using System.Buffers.Binary;
using System.Globalization;
using Lumo.Billing;

namespace Lumo.Core.Metering;

public enum MBusUnit { Other, EnergyWh, VolumeM3, PowerW, VolumeFlowM3PerHour, FlowTempC, ReturnTempC, FlowTempF, HeatShareUnits }
public enum MBusFunction { Instantaneous = 0, Maximum = 1, Minimum = 2, DuringError = 3 }
/// <summary>Enerji kWh, diğerleri kendi biriminde.</summary>
public sealed record MBusRecord(MBusUnit Unit, MBusFunction Function, double Value);
public sealed record MBusValues(double? Index, double? FlowTemp, double? ReturnTemp, double? VolumeFlow);

/// <summary>Sayacın yanıtı (M-Bus uzun çerçeve, değişken yapı).</summary>
public sealed record MBusTelegram(string Number, string Manufacturer, int Version, IReadOnlyList<MBusRecord> Records)
{
    public bool IsFrom(string meterNumber) => Number.TrimStart('0') == meterNumber.TrimStart('0');

    public MBusValues ValuesFor(MeterType type)
    {
        var index = Pick(type switch
        {
            MeterType.HotWater or MeterType.ColdWater => MBusUnit.VolumeM3,
            MeterType.HeatShare => MBusUnit.HeatShareUnits,
            _ => MBusUnit.EnergyWh
        }, true);
        if (type != MeterType.Calorimeter) return new(index, null, null, null);
        var fahrenheit = Pick(MBusUnit.FlowTempF, false);
        return new(index, Pick(MBusUnit.FlowTempC, false) ?? (fahrenheit - 32) * 5 / 9, Pick(MBusUnit.ReturnTempC, false), Pick(MBusUnit.VolumeFlowM3PerHour, false));
    }

    /// <summary>Aynı büyüklük birden çok kez gelebilir. Seçim kuralı ve iki markaya özel durum eski sistemden aynen alınmıştır.</summary>
    private double? Pick(MBusUnit unit, bool isIndex)
    {
        var all = Records.Where(x => x.Unit == unit).ToList();
        // Teksan sürüm 6: toplam enerji üçüncü kayıttadır ve MWh'tir.
        if (Manufacturer == "TKS" && Version == 6 && unit == MBusUnit.EnergyWh && all.Count >= 3) return all[2].Value * 1000d;
        // Lifos sürüm 1: enerji bazen güç birimiyle gelir.
        if (Manufacturer == "LFS" && Version == 1 && unit == MBusUnit.EnergyWh)
        {
            var power = Records.Where(x => x.Unit == MBusUnit.PowerW).Max(x => (double?)x.Value) / 1000d;
            var energy = all.Max(x => (double?)x.Value);
            if ((energy is null || power > energy ? power : energy) is { } best) return best;
        }
        double? Max(MBusFunction f) => all.Where(x => x.Function == f).Max(x => (double?)x.Value);
        return Max(MBusFunction.Instantaneous) ?? Max(MBusFunction.DuringError) ?? (isIndex ? null : Max(MBusFunction.Maximum) ?? Max(MBusFunction.Minimum));
    }
}

public static class MBus
{
    /// <summary>
    /// Modeme gönderilen satır: hattı sıfırla - sayacı numarasıyla seç - veriyi iste.
    /// Bazı sayaçlar seçme komutunda FCB biti ister, bazıları istemez.
    /// </summary>
    public static string ReadCommand(string meterNumber, bool resetViaNetworkLayer, bool useFcb)
    {
        var id = meterNumber.TrimStart('0').PadLeft(8, '0');
        if (id.Length != 8 || !id.All(char.IsAsciiDigit)) throw new ArgumentException("Sayaç numarası modemle okunamaz.", nameof(meterNumber));
        return Command([Bcd(id, 6), Bcd(id, 4), Bcd(id, 2), Bcd(id, 0)], resetViaNetworkLayer, useFcb);
    }

    /// <summary>Numara vermeden hattaki sayacı çağırır. Hatta tek sayaç varsa o yanıt verir; birden çok sayaçta yanıtlar çakışır.</summary>
    public static string ProbeCommand() => Command([0xFF, 0xFF, 0xFF, 0xFF], false, false);

    private static string Command(byte[] id, bool resetViaNetworkLayer, bool useFcb)
    {
        byte[] select = [(byte)(useFcb ? 0x73 : 0x53), 0xFD, 0x52, .. id, 0xFF, 0xFF, 0xFF, 0xFF];
        return string.Join('-', Hex(Short(0x40, (byte)(resetViaNetworkLayer ? 0xFD : 0xFE))), Hex(Long(select)), Hex(Short(0x7B, 0xFD)));
    }

    private static byte Bcd(string digits, int at) => (byte)((digits[at] - '0') * 16 + digits[at + 1] - '0');
    private static byte[] Short(byte control, byte address) => [0x10, control, address, (byte)(control + address), 0x16];
    public static byte[] Long(byte[] body) => [0x68, (byte)body.Length, (byte)body.Length, 0x68, .. body, Sum(body), 0x16];
    public static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace('-', ';');
    private static byte Sum(ReadOnlySpan<byte> bytes) { byte s = 0; foreach (var b in bytes) s += b; return s; }

    /// <summary>Hatta gürültü olabilir. Satırda çerçeve başlangıcı yoksa null döner, satır yok sayılır.</summary>
    public static byte[]? ExtractFrame(string line)
    {
        var start = line.IndexOf("68;", StringComparison.Ordinal);
        if (start < 0) return null;
        var tokens = line[start..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 3 && tokens.Distinct().Count() <= 2) return null;
        var bytes = new List<byte>(tokens.Length);
        foreach (var t in tokens)
        {
            if (!byte.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b)) break;
            bytes.Add(b);
        }
        return [.. bytes];
    }

    /// <summary>Çerçeve eksik veya bozuksa null döner; bozuk yanıttan asla endeks üretilmez.</summary>
    public static MBusTelegram? Parse(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6 || frame[0] != 0x68 || frame[3] != 0x68 || frame[1] != frame[2]) return null;
        int length = frame[1];
        if (length < 15 || frame.Length < length + 6 || frame[length + 5] != 0x16) return null;
        var body = frame.Slice(4, length);
        if (Sum(body) != frame[length + 4] || body[2] != 0x72) return null;
        var number = $"{body[6]:X2}{body[5]:X2}{body[4]:X2}{body[3]:X2}";
        var maker = BinaryPrimitives.ReadUInt16LittleEndian(body[7..]);
        var letters = new string([(char)((maker >> 10 & 31) + 64), (char)((maker >> 5 & 31) + 64), (char)((maker & 31) + 64)]);
        return new(number, letters, body[9], Records(body[15..]));
    }

    private static List<MBusRecord> Records(ReadOnlySpan<byte> data)
    {
        var records = new List<MBusRecord>();
        var at = 0;
        while (at < data.Length)
        {
            var dif = data[at++];
            if (dif == 0x2F) continue;
            // 0F ve 1F'den sonrası üreticiye özeldir, anlamı bilinmez.
            if ((dif & 0x0F) == 0x0F) break;
            if (!SkipExtensions(data, dif, ref at) || at >= data.Length) break;
            var vif = data[at++];
            var (unit, power) = Unit(vif);
            if ((vif & 0x7F) == 0x7C)
            {
                // Düz yazı birim: uzunluk ve metin gelir.
                if (at >= data.Length || at + data[at] >= data.Length) break;
                at += data[at] + 1;
            }
            else if (vif is 0xFB && at < data.Length && (data[at] & 0x7C) == 0x58) (unit, power) = (MBusUnit.FlowTempF, (data[at] & 3) - 3);
            if (!SkipExtensions(data, vif, ref at)) break;
            var type = dif & 0x0F;
            var size = type switch { 0 or 8 => 0, 1 or 9 => 1, 2 or 0xA => 2, 3 or 0xB => 3, 4 or 5 or 0xC => 4, 6 or 0xE => 6, 7 => 8, _ => -1 };
            if (size < 0)
            {
                if (at >= data.Length) break;
                var lvar = data[at++];
                size = lvar < 0xC0 ? lvar : lvar & 0x0F;
                (unit, type) = (MBusUnit.Other, 0);
            }
            if (at + size > data.Length) break;
            var raw = Number(type, data.Slice(at, size));
            at += size;
            if (unit == MBusUnit.Other || raw is not { } n || !double.IsFinite(n)) continue;
            var value = n * Math.Pow(10, power);
            records.Add(new(unit, (MBusFunction)(dif >> 4 & 3), unit == MBusUnit.EnergyWh ? value / 1000d : value));
        }
        return records;
    }

    private static bool SkipExtensions(ReadOnlySpan<byte> data, byte first, ref int at)
    {
        for (var b = first; (b & 0x80) != 0; b = data[at++])
            if (at >= data.Length) return false;
        return true;
    }

    private static (MBusUnit, int) Unit(byte vif)
    {
        if (vif is 0xFB or 0xFD) return (MBusUnit.Other, 0);
        var v = vif & 0x7F;
        return v switch
        {
            < 0x08 => (MBusUnit.EnergyWh, v - 3),
            >= 0x10 and < 0x18 => (MBusUnit.VolumeM3, (v & 7) - 6),
            >= 0x28 and < 0x30 => (MBusUnit.PowerW, (v & 7) - 3),
            >= 0x38 and < 0x40 => (MBusUnit.VolumeFlowM3PerHour, (v & 7) - 6),
            >= 0x58 and < 0x5C => (MBusUnit.FlowTempC, (v & 3) - 3),
            >= 0x5C and < 0x60 => (MBusUnit.ReturnTempC, (v & 3) - 3),
            0x6E => (MBusUnit.HeatShareUnits, 0),
            _ => (MBusUnit.Other, 0)
        };
    }

    private static double? Number(int type, ReadOnlySpan<byte> d)
    {
        switch (type)
        {
            case 1 or 3 or 6: long u = 0; for (var i = d.Length - 1; i >= 0; i--) u = u << 8 | d[i]; return u;
            case 2: return BinaryPrimitives.ReadInt16LittleEndian(d);
            case 4: return BinaryPrimitives.ReadInt32LittleEndian(d);
            case 5: return BinaryPrimitives.ReadSingleLittleEndian(d);
            case 7: return BinaryPrimitives.ReadInt64LittleEndian(d);
            case >= 9 and not 0xD:
                long n = 0;
                for (var i = d.Length - 1; i >= 0; i--)
                {
                    if (d[i] >> 4 > 9 || (d[i] & 15) > 9) return null;
                    n = n * 100 + (d[i] >> 4) * 10 + (d[i] & 15);
                }
                return n;
            default: return null;
        }
    }
}
