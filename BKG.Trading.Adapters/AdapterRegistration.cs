using BKG.Trading.Adapters.Authentication;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Applications.Facades;
using KiteConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BKG.Trading.Adapters;

public static class AdapterRegistration
{
    public static IServiceCollection AddBrokerAuthentication(this IServiceCollection services, Func<string, string?> promptForInput)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(promptForInput);

        // Request-token callback
        services.AddSingleton(promptForInput);

        // Register concrete authentication implementation
        services.AddSingleton<KiteBrokerAuthentication>();

        // Authentication interface
        services.AddSingleton<IBrokerAuthentication>(sp => sp.GetRequiredService<KiteBrokerAuthentication>());

        // Session provider interface
        services.AddSingleton<IBrokerSessionProvider<Kite>>(sp => sp.GetRequiredService<KiteBrokerAuthentication>());

        return services;
    }

    public static IServiceCollection AddBroker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IBroker, KiteConnectClient>();

        return services;
    }
    public static IServiceCollection AddMarketDataProvider(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new YahooMarketDataOptions();
        configuration.GetSection("YahooMarketData").Bind(options);
        services.AddSingleton(options);
        services.AddHttpClient<IMarketDataProvider, YahooMarketDataProvider>();

        return services;
    }
}