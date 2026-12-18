using BKG.Trading.Adapters;
using BKG.Trading.Applications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.Tests;

public static class TestServiceProvider
{
    public static ServiceProvider Create(string tempTokenDirectory, Func<string, string?> promptForInput)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tempTokenDirectory);
        ArgumentNullException.ThrowIfNull(promptForInput);
        if (!Path.IsPathRooted(tempTokenDirectory))
        {
            throw new ArgumentException("Token directory must be an absolute path.", nameof(tempTokenDirectory));
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BrokerAuthentication:TokenCacheDirectory"] = tempTokenDirectory
            })
            .Build();

        var services = new ServiceCollection();

        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(logging =>
        {
            logging.AddConsole();
            logging.SetMinimumLevel(LogLevel.Information);
        });
        services.AddAuthenticationFacade();
        services.AddBrokerAuthentication(promptForInput);
        return services.BuildServiceProvider(validateScopes: true);
    }
}