using Lumo.Billing;
using Lumo.Core.Metering;
using ModemSimulatoru;

namespace Lumo.Tests;

public class MBusTests
{
    /// <summary>Beklenen satırlar eski sistemin kullandığı kitaplıkla üretilmiştir; sahadaki modemler bu biçimi bekler.</summary>
    [Fact]
    public void Okuma_komutu_eski_sistemle_ayni()
    {
        Assert.Equal("10;40;FE;3E;16-68;0B;0B;68;73;FD;52;78;56;34;12;FF;FF;FF;FF;D2;16-10;7B;FD;78;16", MBus.ReadCommand("12345678", false, true));
        Assert.Equal("10;40;FD;3D;16-68;0B;0B;68;53;FD;52;78;56;34;12;FF;FF;FF;FF;B2;16-10;7B;FD;78;16", MBus.ReadCommand("12345678", true, false));
        Assert.Equal(MBus.ReadCommand("00000123", false, true), MBus.ReadCommand("123", false, true));
    }

    [Theory]
    [InlineData(MeterType.Calorimeter, 1520.5), InlineData(MeterType.HotWater, 88.123), InlineData(MeterType.ColdWater, 0), InlineData(MeterType.Electric, 9000.25), InlineData(MeterType.HeatShare, 412)]
    public void Yanit_cozulur(MeterType type, double index)
    {
        var t = MBus.Parse(MBus.ExtractFrame("00;00;" + new SimulatedMeter { Number = "123", Type = type, Index = index }.Respond())!)!;
        Assert.True(t.IsFrom("0123"));
        Assert.Equal("KAM", t.Manufacturer);
        var v = t.ValuesFor(type);
        Assert.Equal(index, v.Index!.Value, 6);
        Assert.Equal(type == MeterType.Calorimeter ? 45.5 : null, v.FlowTemp);
    }

    [Fact]
    public void Bozuk_yanittan_asla_deger_cikmaz()
    {
        var good = MBus.ExtractFrame(new SimulatedMeter { Number = "12345678", Index = 100 }.Respond())!;
        Assert.NotNull(MBus.Parse(good));
        for (var i = 0; i < good.Length; i++)
            for (var bit = 0; bit < 8; bit++)
            {
                var bad = good.ToArray();
                bad[i] ^= (byte)(1 << bit);
                Assert.Null(MBus.Parse(bad));
            }
        for (var n = 0; n < good.Length; n++) Assert.Null(MBus.Parse(good.AsSpan(0, n)));
        Assert.Null(MBus.ExtractFrame("FF;FF;FF;FF"));
        Assert.Null(MBus.ExtractFrame("68;68;68;68;68"));
        var random = new Random(1);
        for (var i = 0; i < 20000; i++)
        {
            // Rastgele ama sağlaması doğru gövdeler çözücüyü çökertmemeli.
            var body = new byte[random.Next(15, 80)];
            random.NextBytes(body);
            body[2] = 0x72;
            foreach (var type in Enum.GetValues<MeterType>()) MBus.Parse(MBus.Long(body))!.ValuesFor(type);
        }
    }

    [Fact]
    public void Ayni_buyukluk_tekrarlaninca_eski_secim_kurali()
    {
        MBusTelegram T(string maker, int version, params MBusRecord[] r) => new("1", maker, version, r);
        MBusRecord E(double v, MBusFunction f = MBusFunction.Instantaneous) => new(MBusUnit.EnergyWh, f, v);
        double? Index(MBusTelegram t) => t.ValuesFor(MeterType.Calorimeter).Index;
        Assert.Equal(20, Index(T("KAM", 1, E(10), E(20), E(99, MBusFunction.Maximum))));
        Assert.Equal(7, Index(T("KAM", 1, E(7, MBusFunction.DuringError))));
        Assert.Null(Index(T("KAM", 1, E(99, MBusFunction.Maximum))));
        Assert.Equal(3000, Index(T("TKS", 6, E(50), E(40), E(3))));
        Assert.Equal(50, Index(T("TKS", 5, E(50), E(40), E(3))));
        Assert.Equal(12, Index(T("LFS", 1, E(10), new MBusRecord(MBusUnit.PowerW, MBusFunction.Instantaneous, 12000))));
        Assert.Equal(5, T("KAM", 1, new MBusRecord(MBusUnit.FlowTempF, MBusFunction.Instantaneous, 41)).ValuesFor(MeterType.Calorimeter).FlowTemp);
    }

    [Theory]
    [InlineData("490154203237518", true), InlineData("490154203237519", false), InlineData("49015420323751", false), InlineData("000000000000000", false), InlineData("49015420323751A", false)]
    public void Imei_bicimi(string imei, bool ok) => Assert.Equal(ok, Imei.IsValid(imei));
}
