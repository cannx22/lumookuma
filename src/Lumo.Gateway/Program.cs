using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Metering;
using Lumo.Gateway;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
var config = builder.Configuration;
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff "; o.UseUtcTimestamp = true; });
var connection = config["DATABASE_URL"] is { Length: > 0 } v ? v : throw new InvalidOperationException("DATABASE_URL ortam değişkeni tanımlı olmalıdır. Bkz. .env.example");
builder.Services.AddDbContext<AppDb>(o => o.UseNpgsql(connection).UseSnakeCaseNamingConvention());
// Süreler gerçek modemle denenirken yeniden derlemeden ayarlanabilsin diye ortamdan okunur.
TimeSpan Seconds(string key, int value) => TimeSpan.FromSeconds(config.GetValue(key, value));
var options = new GatewayOptions
{
    Port = config.GetValue("MODEM_PORT", 1071), SettleDelay = Seconds("MODEM_SETTLE_SECONDS", 40), Poll = Seconds("MODEM_POLL_SECONDS", 5),
    ResponseTimeout = Seconds("MODEM_RESPONSE_SECONDS", 30), RetryDelay = Seconds("MODEM_RETRY_SECONDS", 10)
};
builder.Services.AddSingleton(options);
// Kira, bir okumanın en uzun süresinden (iki deneme ve arası) uzun olmalıdır.
builder.Services.AddGateway(new GatewayWorkOptions(options.ResponseTimeout * 2 + options.RetryDelay + TimeSpan.FromSeconds(config.GetValue("MODEM_LEASE_MARGIN_SECONDS", 60))));
builder.Services.AddHostedService(p => p.GetRequiredService<GatewayServer>());
builder.Services.AddHostedService<Upkeep>();
var host = builder.Build();

// Tabloları web uygulaması oluşturur ve günceller; servis hazır olmalarını bekler.
var log = host.Services.GetRequiredService<ILogger<Program>>();
while (true)
{
    try
    {
        await using var s = host.Services.CreateAsyncScope();
        if (!(await s.ServiceProvider.GetRequiredService<AppDb>().Database.GetPendingMigrationsAsync()).Any()) break;
        log.LogInformation("Veritabanı güncellemesi bekleniyor");
    }
    catch (Exception ex) { log.LogWarning("Veritabanına ulaşılamadı, yeniden denenecek: {Message}", ex.Message); }
    await Task.Delay(TimeSpan.FromSeconds(3));
}
await host.RunAsync();
