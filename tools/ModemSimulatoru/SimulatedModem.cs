using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Lumo.Billing;
using Lumo.Core.Metering;

namespace ModemSimulatoru;

public sealed class SimulatedMeter
{
    public required string Number { get; init; }
    public MeterType Type { get; init; } = MeterType.Calorimeter;
    public double Index { get; set; }
    public double FlowTemp { get; set; } = 45.5;
    public double ReturnTemp { get; set; } = 38.2;
    /// <summary>Bazı sayaçlar yalnızca FCB bitli, bazıları yalnızca FCB bitsiz seçme komutuna yanıt verir. Boşsa ikisine de.</summary>
    public bool? NeedsFcb { get; init; }
    /// <summary>Yalnızca bu sıfırlama biçiminden sonra yanıt verir (true: FD, false: FE). Boşsa ikisine de.</summary>
    public bool? NeedsNetworkReset { get; init; }
    public bool Silent { get; set; }
    /// <summary>Gönderilecek satırı değiştirir (bozuk yanıt denemek için).</summary>
    public Func<string, string>? Distort { get; set; }

    public string Respond()
    {
        var id = Number.PadLeft(8, '0');
        var body = new List<byte> { 0x08, 0x01, 0x72 };
        for (var i = 6; i >= 0; i -= 2) body.Add(Convert.ToByte(id.Substring(i, 2), 16));
        body.AddRange([0x2D, 0x2C, 0x01, 0x04, 0x01, 0x00, 0x00, 0x00]);
        void Int(byte vif, double value) { body.AddRange([0x04, vif]); body.AddRange(BitConverter.GetBytes(checked((int)Math.Round(value)))); }
        if (Type is MeterType.HotWater or MeterType.ColdWater) Int(0x13, Index * 1000);
        else if (Type == MeterType.HeatShare) Int(0x6E, Index);
        else Int(0x03, Index * 1000);
        if (Type == MeterType.Calorimeter)
        {
            body.AddRange([0x02, 0x5A]); body.AddRange(BitConverter.GetBytes((short)Math.Round(FlowTemp * 10)));
            body.AddRange([0x02, 0x5E]); body.AddRange(BitConverter.GetBytes((short)Math.Round(ReturnTemp * 10)));
            Int(0x3B, 125);
        }
        var line = MBus.Hex(MBus.Long([.. body]));
        return Distort?.Invoke(line) ?? line;
    }
}

/// <summary>Gerçek modem gibi davranan istemci: bağlanır, IMEI'siyle kendini tanıtır, okuma komutlarına hattındaki sayaçlar adına yanıt verir.</summary>
public sealed class SimulatedModem(string imei) : IAsyncDisposable
{
    private TcpClient? _client;
    private Task _loop = Task.CompletedTask;
    public ConcurrentDictionary<string, SimulatedMeter> Meters { get; } = new();
    /// <summary>Okunması istenen sayaç numaraları, sırasıyla.</summary>
    public ConcurrentQueue<string> Asked { get; } = new();
    public int KeepAlives;
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(20);
    /// <summary>Yanıttan hemen önce çağrılır; test okumanın tam ortasında bir şey yapabilir. false dönerse yanıt verilmez.</summary>
    public Func<string, Task<bool>>? BeforeRespond { get; set; }
    public Action<string>? Log { get; set; }
    public Task Closed => _loop;

    public SimulatedModem With(params SimulatedMeter[] meters)
    {
        foreach (var m in meters) Meters[m.Number.TrimStart('0')] = m;
        return this;
    }

    public async Task ConnectAsync(string host, int port, string? hello = null)
    {
        _client = new TcpClient();
        await _client.ConnectAsync(host, port);
        // Gerçek modemin gönderdiği ilk alan SIM kart numarasıdır; yeni sistem onu yok sayar.
        await SendAsync(hello ?? $"8990011234567890123;{imei};0;SIM-1.0");
        _loop = LoopAsync();
    }

    private async Task LoopAsync()
    {
        try
        {
            using var reader = new StreamReader(_client!.GetStream(), Encoding.ASCII);
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line == "E5") { Interlocked.Increment(ref KeepAlives); continue; }
                var select = line.Split('-').ElementAtOrDefault(1)?.Split(';');
                if (select is not { Length: 17 }) continue;
                var number = string.Concat(select[10], select[9], select[8], select[7]);
                var fcb = select[4] == "73";
                Asked.Enqueue(number);
                Log?.Invoke($"İstendi: {number}{(fcb ? " (FCB)" : "")}");
                if (BeforeRespond is { } hook && !await hook(number)) continue;
                if (number == "FFFFFFFF")
                {
                    if (Meters.Count == 1 && !Meters.Values.Single().Silent) await SendAsync(Meters.Values.Single().Respond());
                    continue;
                }
                if (!Meters.TryGetValue(number.TrimStart('0'), out var m) || m.Silent || m.NeedsFcb is { } f && f != fcb || m.NeedsNetworkReset is { } r && r != line.StartsWith("10;40;FD")) continue;
                await Task.Delay(Delay);
                await SendAsync(m.Respond());
                Log?.Invoke($"Yanıt: {number} = {m.Index.ToString(CultureInfo.InvariantCulture)}");
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { }
    }

    public Task SendAsync(string line) => _client!.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n")).AsTask();
    public void Drop() => _client?.Dispose();
    public async ValueTask DisposeAsync() { Drop(); await _loop; }

    /// <summary>Verilen sayıdan geçerli (kontrol haneli) deneme IMEI'si üretir.</summary>
    public static string MakeImei(long seed)
    {
        var body = "35" + (Math.Abs(seed) % 1_000_000_000_000L).ToString("D12");
        return Enumerable.Range(0, 10).Select(d => body + d).First(Imei.IsValid);
    }
}
