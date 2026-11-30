using BKG.Trading.Adapters;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Repository.JSON;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Console.DependencyInjection;

public sealed class TradingServiceFactory
{
    public async Task<IServiceProvider> BuildAsync(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TradingSettings settings,
        string accountId)
    {
        IConfigurationSection accountSection = FindAccount(configuration, accountId);
        KiteAccountSettings accountSettings = accountSection.Get<KiteAccountSettings>() ?? new();
        accountSettings.Validate(accountSection.Key);

        StockSwingSettings stockSwingSettings = new()
        {
            MinimumFundAllotment = accountSettings.MinimumFundAllotment
        };
        stockSwingSettings.Validate();

        ILogger<KiteConnectClient> kiteLogger = loggerFactory.CreateLogger<KiteConnectClient>();
        string etfMasterFileName = $"ETFMaster.{accountSection.Key}.json";
        ITradingRepository etfMasterStore = new JsonETFMasterStore(
            Path.Combine(AppContext.BaseDirectory, etfMasterFileName));
        IReadOnlyList<ETF> etfMaster = await etfMasterStore.LoadETFMasterAsync();
        loggerFactory.CreateLogger<TradingServiceFactory>().LogInformation(
            "Loaded account-specific ETF list. Account={AccountId}, ETFCount={ETFCount}",
            accountSection.Key,
            etfMaster.Count);

        IBroker kiteBroker = await KiteConnectClient.CreateAsync(
            accountSection.Key,
            accountSettings.ApiKey,
            accountSettings.ApiSecret,
            etfMaster.Select(etf => etf.ETFName),
            settings,
            kiteLogger);

        ServiceCollection services = new();
        services.AddSingleton(loggerFactory);
        services.AddSingleton(settings);
        services.AddSingleton(stockSwingSettings);
        services.AddSingleton<ITradingRepository>(etfMasterStore);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(kiteBroker);
        services.AddTransient<ETFAverageService>();
        services.AddTransient<StockSwingService>();

        services.AddHttpClient<IScreener, TradingViewClient>();
        await AddLtpProviderAsync(configuration, settings, loggerFactory, services);

        return services.BuildServiceProvider();
    }

    private static IConfigurationSection FindAccount(IConfiguration configuration, string accountId)
    {
        IConfigurationSection? accountSection = configuration.GetSection("Accounts").GetChildren()
            .FirstOrDefault(section => string.Equals(section.Key, accountId, StringComparison.OrdinalIgnoreCase));

        if (accountSection is null)
        {
            throw new InvalidOperationException($"Account '{accountId}' is not configured in the Accounts section.");
        }

        return accountSection;
    }

    private static async Task AddLtpProviderAsync(
        IConfiguration configuration,
        TradingSettings settings,
        ILoggerFactory loggerFactory,
        IServiceCollection services)
    {
        if (string.Equals(settings.PriceProvider, "Yahoo", StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<ILTPProvider, YahooClient>();
            return;
        }

        string fyersClientId = configuration["FyersConfig:ClientId"]
            ?? throw new InvalidOperationException("Fyers client ID configuration is missing.");
        string fyersSecretKey = configuration["FyersConfig:SecretKey"]
            ?? throw new InvalidOperationException("Fyers secret-key configuration is missing.");
        string fyersRedirectUri = configuration["FyersConfig:RedirectUri"]
            ?? throw new InvalidOperationException("Fyers redirect-URI configuration is missing.");
        ILogger<FyersClient> fyersLogger = loggerFactory.CreateLogger<FyersClient>();

        ILTPProvider fyersProvider = await FyersClient.CreateAsync(
            fyersClientId,
            fyersSecretKey,
            fyersRedirectUri,
            settings.Fyers,
            fyersLogger);

        services.AddSingleton(fyersProvider);
    }
}
