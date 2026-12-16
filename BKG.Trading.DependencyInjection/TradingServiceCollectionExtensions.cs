using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.DependencyInjection;

public static class TradingServiceCollectionExtensions
{
    public static TradingSettings AddTradingApplication(
        this IServiceCollection services,
        IConfiguration configuration,
        Func<string, string?>? promptForInput = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        TradingSettings settings = configuration.GetSection("Trading").Get<TradingSettings>() ?? new();
        settings.Validate();

        services.AddSingleton(settings);
        services.AddSingleton<TradingServiceFactory>();
        services.AddSingleton<ITradingApplicationFacade>(provider => new TradingApplicationFacade(
            provider.GetRequiredService<TradingServiceFactory>(),
            configuration,
            provider.GetRequiredService<ILoggerFactory>(),
            settings,
            promptForInput));

        return settings;
    }
}
