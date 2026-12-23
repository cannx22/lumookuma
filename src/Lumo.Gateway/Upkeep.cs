using Lumo.Core.Resellers;

namespace Lumo.Gateway;

/// <summary>Her akşam 22:00'den sonra günlük okumaları başlatır, saatte bir eski kayıtları temizler.</summary>
public sealed class Upkeep(GatewayServer server, TimeProvider clock, ILogger<Upkeep> log) : BackgroundService
{
    private static readonly TimeSpan DailyAt = TimeSpan.FromHours(22);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        DateTimeOffset swept = default;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (Subscription.Now(clock).TimeOfDay >= DailyAt && await server.WorkAsync(w => w.StartDailyAsync(stop)) is > 0 and var n)
                    log.LogInformation("{Count} binada günlük okuma başladı", n);
                if (clock.GetUtcNow() - swept > TimeSpan.FromHours(1))
                {
                    await server.WorkAsync(w => w.SweepAsync(stop));
                    swept = clock.GetUtcNow();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Zamanlı işler çalışamadı"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
