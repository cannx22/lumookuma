using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Lumo.Core.Common;
using Lumo.Core.Metering;

namespace Lumo.Gateway;

public sealed record GatewayOptions
{
    public int Port { get; init; } = 1071;
    public IPAddress Listen { get; init; } = IPAddress.Any;
    /// <summary>Modemin bağlandıktan sonra kendini tanıtması için tanınan süre.</summary>
    public TimeSpan HelloTimeout { get; init; } = TimeSpan.FromSeconds(90);
    /// <summary>Tanışmadan sonra bu süre boyunca modeme hiçbir şey gönderilmez; modem hattını hazırlar.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(40);
    /// <summary>İş yokken canlılık işareti gönderme ve yeni iş arama aralığı.</summary>
    public TimeSpan Poll { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Sırada başka sayaç yokken aynı sayacı yeniden denemeden önceki bekleme.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Kayıtsız modem bu süre bağlı tutulur; bu arada kaydedilirse yeniden bağlanmadan aktif olur.</summary>
    public TimeSpan UnknownFor { get; init; } = TimeSpan.FromMinutes(10);
    public int MaxConnections { get; init; } = 5000;
    public int MaxUnidentified { get; init; } = 500;
}

/// <summary>Modemlerin bağlandığı TCP sunucusu. Tüm kalıcı durum veritabanındadır; bellekte yalnızca açık bağlantılar tutulur.</summary>
public sealed class GatewayServer(IServiceScopeFactory scopes, GatewayOptions options, ILogger<GatewayServer> log) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, ModemConnection> _byModem = new();
    private int _total, _unidentified;
    public TaskCompletionSource<int> Listening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public GatewayOptions Options => options;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var listener = new TcpListener(options.Listen, options.Port);
        listener.Start(512);
        Listening.TrySetResult(((IPEndPoint)listener.LocalEndpoint).Port);
        log.LogInformation("Modem servisi {Endpoint} adresini dinliyor", listener.LocalEndpoint);
        var open = new ConcurrentDictionary<Task, byte>();
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                if (Volatile.Read(ref _total) >= options.MaxConnections || Volatile.Read(ref _unidentified) >= options.MaxUnidentified)
                {
                    log.LogWarning("Bağlantı sınırı dolu, {Endpoint} reddedildi", client.Client.RemoteEndPoint);
                    client.Dispose();
                    continue;
                }
                Interlocked.Increment(ref _total);
                Interlocked.Increment(ref _unidentified);
                var task = ServeAsync(client, stop);
                open[task] = 0;
                _ = task.ContinueWith(t => open.TryRemove(t, out _), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            listener.Stop();
            // Kapanırken her bağlantı işini bırakır; bırakamazsa kira süresi dolunca iş yine açılır.
            await Task.WhenAny(Task.WhenAll(open.Keys), Task.Delay(TimeSpan.FromSeconds(8), CancellationToken.None));
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken stop)
    {
        await using var connection = new ModemConnection(this, client, log, stop);
        try { await connection.RunAsync(); }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
        catch (Exception ex) { log.LogError(ex, "{Endpoint} bağlantısı hatayla kapandı", connection.Endpoint); }
        finally
        {
            Interlocked.Decrement(ref _total);
            if (connection.ModemId is null) Interlocked.Decrement(ref _unidentified);
        }
    }

    /// <summary>Aynı modemin eski (çoğunlukla yarı kopuk) bağlantısını kapatır.</summary>
    internal void Identified(ModemConnection connection)
    {
        Interlocked.Decrement(ref _unidentified);
        ModemConnection? old = null;
        _byModem.AddOrUpdate(connection.ModemId!.Value, connection, (_, x) => { old = x; return connection; });
        old?.Close();
    }

    internal void Left(ModemConnection connection) => _byModem.TryRemove(new(connection.ModemId!.Value, connection));

    internal async Task<T> WorkAsync<T>(Func<GatewayWork, Task<T>> action)
    {
        await using var s = scopes.CreateAsyncScope();
        // Servis tüm bayilerin modemlerine hizmet eder; her işlem modemin kendi binasıyla sınırlıdır.
        s.ServiceProvider.GetRequiredService<AccessScope>().UseAll();
        return await action(s.ServiceProvider.GetRequiredService<GatewayWork>());
    }
    internal Task WorkAsync(Func<GatewayWork, Task> action) => WorkAsync(async w => { await action(w); return 0; });
}
