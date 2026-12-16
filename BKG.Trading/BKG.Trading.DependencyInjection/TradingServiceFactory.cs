using BKG.Trading.Adapters;
using BKG.Trading.Applications;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.Rules.Sell;
using BKG.Trading.Domain.Rules.Swing;
using BKG.Trading.Repository.JSON;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.DependencyInjection;

public sealed class TradingServiceFactory
{
    public async Task<IServiceProvider> BuildAsync(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TradingSettings settings,
        string accountId,
        Func<string, string?>? promptForInput = null,
        Action<IServiceCollection>? configureAdditionalServices = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        Func<string, string?> inputPrompt = promptForInput ?? PromptForInput;

        IConfigurationSection accountSection = FindAccount(configuration, accountId);
        KiteAccountSettings accountSettings = accountSection.Get<KiteAccountSettings>() ?? new();
        accountSettings.Validate(accountSection.Key);

        ILogger<KiteConnectClient> kiteLogger = loggerFactory.CreateLogger<KiteConnectClient>();
        string etfMasterFileName = $"ETFMaster.{accountSection.Key}.json";
        ITradingRepository etfMasterStore = new JsonETFMasterStore(
            Path.Combine(AppContext.BaseDirectory, etfMasterFileName));
        IReadOnlyList<ETF> etfMaster = await etfMasterStore.LoadETFMasterAsync();
        loggerFactory.CreateLogger<TradingServiceFactory>().LogInformation(
            "Loaded account-specific ETF list. Account={AccountId}, ETFCount={ETFCount}",
            accountSection.Key,
            etfMaster.Count);

        string tokenFilePrefix = string.IsNullOrWhiteSpace(accountSettings.TokenFilePrefix)
            ? accountSection.Key
            : accountSettings.TokenFilePrefix;
        IBroker kiteBroker = await KiteConnectClient.CreateAsync(
            accountSection.Key,
            accountSettings.ApiKey,
            accountSettings.ApiSecret,
            etfMaster.Select(etf => etf.ETFName),
            settings,
            inputPrompt,
            kiteLogger,
            tokenFilePrefix);

        ServiceCollection services = new();
        services.AddSingleton(loggerFactory);
        services.AddSingleton(settings);
        services.AddSingleton<ITradingRepository>(etfMasterStore);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(kiteBroker);
        services.AddTransient<ETFAverageService>();
        services.AddTransient<StockSwingService>();
        services.AddTransient<TechnicalAnalysisBuilder>();
        services.AddTransient<ISwingEligibilityRule, SwingEligibilityRule>();
        services.AddTransient<ISwingScoringEngine, SwingScoringEngine>();
        services.AddTransient<ISellEligibilityRule, SellEligibilityRule>();
        services.AddTransient<ISellScoringEngine, SellScoringEngine>();
        services.AddTransient<ISellScreener, StockSellScreener>();
        services.AddTransient<TradingViewEligibilityRule>();
        services.AddHttpClient<YahooMarketDataProvider>();
        services.AddTransient<IPurchaseScreener, StockPurchaseScreener>();
        await AddMarketDataProviderAsync(configuration, settings, loggerFactory, services, inputPrompt);
        configureAdditionalServices?.Invoke(services);

        return services.BuildServiceProvider();
    }

    public void ClearCachedAccessTokens(IConfiguration configuration, TradingSettings settings, string accountId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        IConfigurationSection accountSection = FindAccount(configuration, accountId);
        string tokenFilePrefix = accountSection["TokenFilePrefix"] ?? accountSection.Key;
        string tokenCacheDirectory = settings.GetBrokerTokenCacheDirectory();
        KiteConnectClient.ClearCachedAccessToken(tokenFilePrefix, tokenCacheDirectory);

        if (string.Equals(settings.PriceProvider, "Fyers", StringComparison.OrdinalIgnoreCase))
        {
            FyersClient.ClearCachedAccessToken(tokenCacheDirectory);
        }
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

    private static async Task AddMarketDataProviderAsync(
        IConfiguration configuration,
        TradingSettings settings,
        ILoggerFactory loggerFactory,
        IServiceCollection services,
        Func<string, string?> inputPrompt)
    {
        if (string.Equals(settings.PriceProvider, "Yahoo", StringComparison.OrdinalIgnoreCase))
        {
            services.AddTransient<IMarketDataProvider>(provider => provider.GetRequiredService<YahooMarketDataProvider>());
            return;
        }

        string fyersClientId = configuration["FyersConfig:ClientId"]
            ?? throw new InvalidOperationException("Fyers client ID configuration is missing.");
        string fyersSecretKey = configuration["FyersConfig:SecretKey"]
            ?? throw new InvalidOperationException("Fyers secret-key configuration is missing.");
        string fyersRedirectUri = configuration["FyersConfig:RedirectUri"]
            ?? throw new InvalidOperationException("Fyers redirect-URI configuration is missing.");
        ILogger<FyersClient> fyersLogger = loggerFactory.CreateLogger<FyersClient>();

        FyersClient fyersClient = await FyersClient.CreateAsync(
            fyersClientId,
            fyersSecretKey,
            fyersRedirectUri,
            settings.Fyers,
            inputPrompt,
            fyersLogger,
            settings.GetBrokerTokenCacheDirectory());

        services.AddSingleton(fyersClient);
        services.AddTransient<IMarketDataProvider>(provider => new FyersMarketDataProvider(
            provider.GetRequiredService<FyersClient>(),
            provider.GetRequiredService<YahooMarketDataProvider>()));
    }

    private static string? PromptForInput(string prompt)
    {
        System.Console.Write(prompt);
        return System.Console.ReadLine();
    }
}
