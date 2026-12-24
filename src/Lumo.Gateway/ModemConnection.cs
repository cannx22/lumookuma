using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using Lumo.Core.Metering;

namespace Lumo.Gateway;

/// <summary>
/// Tek modem bağlantısı. Modem satır satır konuşur: önce "CCID;IMEI;arıza;sürüm" ile kendini tanıtır, sonra gönderilen her okuma komutuna
/// sayacın yanıtını onaltılık baytlar olarak döner. CCID okunmaz ve saklanmaz.
/// </summary>
public sealed class ModemConnection : IAsyncDisposable
{
    private const string KeepAlive = "E5";
    private const int MaxLine = 4096;
    private readonly GatewayServer _server;
    private readonly GatewayOptions _o;
    private readonly TcpClient _client;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _closed;
    private readonly Channel<string> _lines = Channel.CreateBounded<string>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Guid _id = Guid.NewGuid();
    private Task _pump = Task.CompletedTask;
    private Guid? _lastFailed;
    /// <summary>Son komuttan sonra bu ana kadar gelen her bayt kayda yazılır; geç kalan veya satır sonu olmayan yanıt da görünür.</summary>
    private long _traceUntil;

    public string Endpoint { get; }
    public Guid? ModemId { get; private set; }

    public ModemConnection(GatewayServer server, TcpClient client, ILogger log, CancellationToken stop)
    {
        (_server, _o, _client, _log) = (server, server.Options, client, log);
        Endpoint = client.Client.RemoteEndPoint?.ToString() ?? "?";
        _closed = CancellationTokenSource.CreateLinkedTokenSource(stop);
        client.NoDelay = true;
        client.SendTimeout = 30_000;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 60);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 15);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 4);
        // Hücresel hat sessizce koparsa gönderilen veri onaylanmaz; Linux bunu normalde 15 dakikada anlar, burada 1 dakikaya iner (TCP_USER_TIMEOUT).
        if (OperatingSystem.IsLinux()) client.Client.SetRawSocketOption(6, 18, BitConverter.GetBytes(60_000));
    }

    public void Close() => _closed.Cancel();

    public async Task RunAsync()
    {
        _pump = PumpAsync();
        if (await HelloAsync() is not { } hello) return;
        if (await IdentifyAsync(hello) is not { } modemId) return;
        ModemId = modemId;
        _server.Identified(this);
        _log.LogInformation("Modem {Imei} bağlandı ({Endpoint})", hello.Imei, Endpoint);
        try
        {
            // Bazı modemler bağlandıktan hemen sonra gelen veriyle hattı düzgün açamıyor; bu süre boyunca hiçbir şey gönderilmez.
            await PauseAsync(_o.SettleDelay);
            await SendAsync(KeepAlive);
            while (true)
            {
                if (!await _server.WorkAsync(w => w.TouchAsync(modemId, _id, false, _closed.Token))) return;
                if (await _server.WorkAsync(w => w.ClaimAsync(modemId, _id, _closed.Token)) is { } task) await ReadMeterAsync(modemId, task);
                else
                {
                    // Sıra önemli: canlılık işaretinden hemen sonra iş aranır, böylece komut modeme işaretin ardından bekletilmeden gider.
                    await PauseAsync(_o.Poll);
                    await SendAsync(KeepAlive);
                }
            }
        }
        finally
        {
            _server.Left(this);
            // Servis kapanıyor olsa da elindeki iş bırakılır; başka bağlantı beklemeden devam eder.
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await _server.WorkAsync(w => w.DisconnectAsync(modemId, _id, limit.Token)); }
            catch (Exception ex) { _log.LogWarning(ex, "Modem {Imei} bağlantısının kapanışı yazılamadı", hello.Imei); }
            _log.LogInformation("Modem {Imei} ayrıldı", hello.Imei);
        }
    }

    private async Task<Hello?> HelloAsync()
    {
        var deadline = DateTime.UtcNow + _o.HelloTimeout;
        while (await NextLineAsync(deadline) is { } line)
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            var at = Array.FindIndex(parts, Imei.IsValid);
            if (at >= 0)
                return new(parts[at], parts.ElementAtOrDefault(at + 2) is { Length: > 0 } v ? v[..Math.Min(v.Length, 50)] : null, parts.ElementAtOrDefault(at + 1) == "1",
                    (_client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString());
            _log.LogWarning("{Endpoint} geçerli IMEI göndermedi: {Line}", Endpoint, Printable(line));
        }
        return null;
    }

    /// <summary>Kayıtsız modem bir süre açık tutulur; bu sırada kaydedilirse hemen aktif olur.</summary>
    private async Task<Guid?> IdentifyAsync(Hello hello)
    {
        var until = DateTime.UtcNow + _o.UnknownFor;
        for (var first = true; ; first = false)
        {
            var log = first;
            if (await _server.WorkAsync(w => w.IdentifyAsync(hello, _id, log, _closed.Token)) is { } id) return id;
            if (first) _log.LogWarning("Kayıtsız modem {Imei} ({Endpoint}); verisi işlenmiyor", hello.Imei, Endpoint);
            if (DateTime.UtcNow >= until) return null;
            await PauseAsync(_o.Poll);
        }
    }

    private async Task ReadMeterAsync(Guid modemId, MeterTask task)
    {
        // Her seferinde tek komut denenir; yanıt gelmezse sıradaki sayaca geçilir ve okunamayanlara tur sonunda dönülür.
        // Tekrarlarda seçme komutunun FCB'li ve FCB'siz hali sırayla denenir. Sayacın istediği komut biliniyorsa ondan başlanır.
        var fcb = (task.UseFcb ?? true) ^ (task.Tries % 2 == 1);
        // İki deneme de boşsa hattı sıfırlamanın diğer biçimi denenir (FE yerine FD veya tersi); işe yararsa bina için hatırlanır.
        var reset = task.ResetViaNetworkLayer ^ (task.Tries % 4 >= 2);
        // Sırada başka sayaç kalmadıysa aynı sayaç arka arkaya gelir; hat toparlansın diye beklenir.
        if (_lastFailed == task.JobId) await PauseAsync(_o.RetryDelay);
        var (telegram, problem) = await ExchangeAsync(modemId, MBus.ReadCommand(task.Number, reset, fcb), task.Number);
        _lastFailed = telegram is null ? task.JobId : null;
        if (telegram is not null) await _server.WorkAsync(w => w.CompleteAsync(task.JobId, _id, telegram, fcb, reset, _closed.Token));
        else
        {
            if (task.ProbeLine) problem = await ProbeAsync(modemId, task.Number);
            await _server.WorkAsync(w => w.FailAsync(task.JobId, _id, problem ?? "Sayaç yanıt vermedi.", _closed.Token));
        }
    }

    /// <summary>Yalnızca teşhis: hattaki sayacın numarasını söyler, değerini hiçbir yere yazmaz.</summary>
    private async Task<string> ProbeAsync(Guid modemId, string number)
    {
        await PauseAsync(_o.RetryDelay);
        var (found, problem) = await ExchangeAsync(modemId, MBus.ProbeCommand(), null);
        if (found is null) return $"Sayaç yanıt vermedi. Hat yoklandı: {problem ?? "modem hiçbir sayaçtan yanıt alamadı."}";
        return found.IsFrom(number) ? "Sayaç numarasıyla çağrılınca yanıt vermedi ama hat yoklanınca bulundu. Yeniden okutun."
            : $"Bu numara yanıt vermedi ama hatta {found.Number} numaralı sayaç bulundu. Sayaç numarasını kontrol edin.";
    }

    private async Task<(MBusTelegram?, string?)> ExchangeAsync(Guid modemId, string command, string? number)
    {
        while (_lines.Reader.TryRead(out _)) { }
        Volatile.Write(ref _traceUntil, Environment.TickCount64 + 120_000);
        await SendAsync(command);
        _log.LogInformation("{Endpoint} sayaç {Number} >> {Command}", Endpoint, number ?? "(hat yoklama)", command);
        string? problem = null;
        var deadline = DateTime.UtcNow + _o.ResponseTimeout;
        while (await NextLineAsync(deadline) is { } line)
        {
            if (MBus.ExtractFrame(line) is not { } frame)
            {
                // Hat gürültüsü olabilir, beklemeye devam edilir. Başka yanıt gelmezse kullanıcı modemin ne gönderdiğini görür.
                if (line.Trim().Length > 0) problem ??= $"Modem yanıt verdi ama sayaç verisi göndermedi: {Printable(line, 60)}";
                continue;
            }
            await _server.WorkAsync(w => w.TouchAsync(modemId, _id, true, _closed.Token));
            if (MBus.Parse(frame) is not { } telegram)
            {
                _log.LogWarning("{Endpoint} sayaç {Number} için bozuk yanıt: {Line}", Endpoint, number, Printable(line));
                return (null, "Sayaçtan bozuk yanıt geldi.");
            }
            if (number is null || telegram.IsFrom(number)) return (telegram, null);
            // Önceki sayacın geç kalan yanıtı olabilir. Başka sayacın değeri asla bu sayaca yazılmaz.
            problem = $"Yanıt başka bir sayaçtan geldi ({telegram.Number}).";
        }
        if (problem is null) _log.LogWarning("{Endpoint} sayaç {Number}: {Seconds} saniyede yanıt gelmedi", Endpoint, number ?? "(hat yoklama)", _o.ResponseTimeout.TotalSeconds);
        return (null, problem);
    }

    private async Task PumpAsync()
    {
        var buffer = new byte[2048];
        var line = new StringBuilder();
        try
        {
            var stream = _client.GetStream();
            int read;
            while ((read = await stream.ReadAsync(buffer, _closed.Token)) > 0)
            {
                if (Environment.TickCount64 < Volatile.Read(ref _traceUntil))
                    _log.LogInformation("{Endpoint} << {Count} bayt: {Data}", Endpoint, read, Printable(Encoding.Latin1.GetString(buffer, 0, read).Replace("\r", "\\r").Replace("\n", "\\n"), 1500));
                for (var i = 0; i < read; i++)
                {
                    var c = (char)buffer[i];
                    if (c == '\n')
                    {
                        if (line.Length is > 0 and <= MaxLine) _lines.Writer.TryWrite(line.ToString().TrimEnd('\r'));
                        line.Clear();
                    }
                    else if (line.Length <= MaxLine) line.Append(c);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException or InvalidOperationException) { }
        finally
        {
            // Karşı taraf kapattı: bekleyen her şey hemen kesilir.
            _lines.Writer.TryComplete();
            try { _closed.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>Süre dolarsa null döner, bağlantı kapanırsa hata fırlatır.</summary>
    private async Task<string?> NextLineAsync(DateTime deadline)
    {
        var left = deadline - DateTime.UtcNow;
        if (left <= TimeSpan.Zero) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        limit.CancelAfter(left);
        try { return await _lines.Reader.ReadAsync(limit.Token); }
        catch (OperationCanceledException) when (!_closed.IsCancellationRequested) { return null; }
        catch (ChannelClosedException) { throw new OperationCanceledException(); }
    }

    private Task PauseAsync(TimeSpan time) => Task.Delay(time, _closed.Token);
    private async Task SendAsync(string line)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        await _client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), limit.Token);
    }

    private static string Printable(string s, int max = 200) => new(s.Take(max).Select(c => char.IsControl(c) || c > 126 ? '.' : c).ToArray());

    public async ValueTask DisposeAsync()
    {
        _closed.Cancel();
        _client.Dispose();
        await _pump;
        _closed.Dispose();
    }
}
