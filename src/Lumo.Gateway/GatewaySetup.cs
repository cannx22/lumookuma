using Lumo.Core.Common;
using Lumo.Core.Metering;

namespace Lumo.Gateway;

public static class GatewaySetup
{
    public static void AddGateway(this IServiceCollection services, GatewayWorkOptions options)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.AddScoped<AccessScope>();
        services.AddScoped<ReadingQueue>();
        services.AddScoped<GatewayWork>();
        services.AddSingleton<GatewayServer>();
    }
}
