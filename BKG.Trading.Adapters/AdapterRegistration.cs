using BKG.Trading.Adapters.Authentication;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Applications.Facades;
using Microsoft.Extensions.DependencyInjection;

namespace BKG.Trading.Adapters;

public static class AdapterRegistration
{
    public static IServiceCollection AddBrokerAuthentication(this IServiceCollection services, Func<string, string?> promptForInput)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(promptForInput);

        services.AddSingleton(promptForInput);
        services.AddSingleton<IBrokerAuthentication, KiteBrokerAuthentication>();

        return services;
    }
}