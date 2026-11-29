using BKG.Trading.Adapters;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Globalization;

internal class Program
{
    static async Task<int> Main(string[] args)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .AddEnvironmentVariables()
            .Build();

        TradingSettings settings = configuration.GetSection("Trading").Get<TradingSettings>() ?? new();
        settings.Validate();

        if (!TryParseCommand(args, out string command, out string accountId, out decimal? requestedSellTargetPercentage))
        {
            PrintUsage(settings, configuration.GetSection("Accounts").GetChildren().Select(account => account.Key));
            return 2;
        }

        decimal sellTargetPercentage = requestedSellTargetPercentage ?? settings.SellTargetPercentage;
        string logDirectoryPath = Path.Combine(AppContext.BaseDirectory, "Logs");
        string logLevelValue = configuration["Logging:MinimumLevel"] ?? "Information";
        if (!Enum.TryParse(logLevelValue, ignoreCase: true, out LogLevel minimumLogLevel))
        {
            throw new InvalidOperationException($"Logging:MinimumLevel '{logLevelValue}' is not a valid log level.");
        }

        string timestampFormat = configuration["Logging:TimestampFormat"] ?? "HH:mm:ss ";
        string logFileNamePrefix = configuration["Logging:FileNamePrefix"] ?? "Trading";
        using ILoggerFactory loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(minimumLogLevel);
            logging.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = timestampFormat;
            });
            logging.AddProvider(new TextFileLoggerProvider(logDirectoryPath, logFileNamePrefix));
        });

        ILogger<Program> logger = loggerFactory.CreateLogger<Program>();
        Console.WriteLine("BKG.Trading command runner");
        logger.LogInformation("Trading command execution started. Command={Command}", command);

        try
        {
            IServiceProvider serviceProvider = await BuildServiceProvider(configuration, loggerFactory, settings, accountId);
            logger.LogInformation("Selected trading account. Account={AccountId}", accountId);

            switch (command)
            {
                case "etfaverage|purchase":
                    await RunEtfAveragePurchaseAsync(serviceProvider);
                    break;
                case "stockswing|purchase":
                    await RunStockSwingPurchaseAsync(serviceProvider);
                    break;
                case "stockswing|set-sell-target":
                    await RunStockSwingSellTargetAsync(serviceProvider, sellTargetPercentage);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported command '{command}'.");
            }

            logger.LogInformation("Trading command execution completed successfully. Command={Command}", command);
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Trading command failed. Command={Command}", command);
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine();
            Console.WriteLine($"Trading command failed: {ex.Message}");
            Console.ResetColor();
            return 1;
        }
    }

    private static bool TryParseCommand(
        string[] args,
        out string command,
        out string accountId,
        out decimal? sellTargetPercentage)
    {
        command = string.Empty;
        accountId = string.Empty;
        sellTargetPercentage = null;

        if (args.Length < 3)
        {
            return false;
        }

        string userCommand = $"{args[0].ToLowerInvariant()} {args[1].ToLowerInvariant()}";
        command = userCommand switch
        {
            "stockswing purchase" => "stockswing|purchase",
            "stockswing set-sell-target" => "stockswing|set-sell-target",
            "etfaverage purchase" => "etfaverage|purchase",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(command))
        {
            return false;
        }

        bool hasAccount = false;
        bool hasPercentage = false;

        for (int index = 2; index < args.Length; index++)
        {
            switch (args[index].ToLowerInvariant())
            {
                case "--account":
                    if (hasAccount || index + 1 >= args.Length || !IsValidAccountId(args[index + 1]))
                    {
                        return false;
                    }

                    accountId = args[++index];
                    hasAccount = true;
                    break;

                case "--percentage":
                    if (command != "set-sell-target" || hasPercentage || index + 1 >= args.Length)
                    {
                        return false;
                    }

                    string value = args[++index];
                    hasPercentage = true;
                    if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedPercentage)
                        || parsedPercentage < TradingSettings.MinimumSellMarkupPercentage)
                    {
                        return false;
                    }

                    sellTargetPercentage = parsedPercentage;
                    break;

                default:
                    return false;
            }
        }

        return hasAccount;
    }

    private static bool IsValidAccountId(string accountId)
    {
        return !string.IsNullOrWhiteSpace(accountId)
            && accountId.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');
    }

    private static void PrintUsage(TradingSettings settings, IEnumerable<string> accountIds)
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  BKG.Trading.Console etfaverage purchase --account <account-id>");
        Console.WriteLine("  BKG.Trading.Console stockswing purchase --account <account-id>");
        Console.WriteLine($"  BKG.Trading.Console stockswing set-sell-target --account <account-id> [--percentage <percent|NULL>] (default {settings.SellTargetPercentage:N2}%)");

        string configuredAccounts = string.Join(", ", accountIds);
        Console.WriteLine($"Configured accounts: {(string.IsNullOrWhiteSpace(configuredAccounts) ? "none" : configuredAccounts)}");
    }

    private static async Task<IServiceProvider> BuildServiceProvider(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TradingSettings settings,
        string accountId)
    {
        string dbConnectionString = configuration.GetConnectionString("TradingDatabase")
            ?? throw new InvalidOperationException("Connection string 'TradingDatabase' not found.");
        IConfigurationSection accountsSection = configuration.GetSection("Accounts");
        IConfigurationSection? accountSection = accountsSection.GetChildren()
            .FirstOrDefault(section => string.Equals(section.Key, accountId, StringComparison.OrdinalIgnoreCase));
        if (accountSection is null)
        {
            throw new InvalidOperationException($"Account '{accountId}' is not configured in the Accounts section.");
        }

        KiteAccountSettings accountSettings = accountSection.Get<KiteAccountSettings>() ?? new();
        accountSettings.Validate(accountSection.Key);
        var stockSwingSettings = new StockSwingSettings
        {
            MinimumFundAllotment = accountSettings.MinimumFundAllotment
        };
        stockSwingSettings.Validate();

        ILogger<KiteConnectClient> kiteLogger = loggerFactory.CreateLogger<KiteConnectClient>();
        ITradingRepository etfMasterStore = new JsonETFMasterStore(Path.Combine(AppContext.BaseDirectory, "ETFMaster.json"));
        IReadOnlyList<ETF> etfMaster = await etfMasterStore.LoadETFMasterAsync();
        string[] etfSymbols = etfMaster.Select(etf => etf.ETFName).ToArray();
        IBroker kiteBroker = await KiteConnectClient.CreateAsync(
            accountSection.Key,
            accountSettings.ApiKey,
            accountSettings.ApiSecret,
            etfSymbols,
            settings,
            kiteLogger);

        var services = new ServiceCollection()
            .AddSingleton(loggerFactory)
            .AddSingleton(settings)
            .AddSingleton(stockSwingSettings)
            .AddSingleton<ITradingRepository>(etfMasterStore)
            .AddSingleton(typeof(ILogger<>), typeof(Logger<>))
            .AddSingleton<IBroker>(kiteBroker)
            .AddTransient<ETFAverageService>()
            .AddTransient<StockSwingService>();

        services.AddHttpClient<IScreener, TradingViewClient>();

        if (string.Equals(settings.PriceProvider, "Yahoo", StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<ILTPProvider, YahooClient>();
        }
        else
        {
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

        return services.BuildServiceProvider();
    }

    private static async Task RunEtfAveragePurchaseAsync(IServiceProvider serviceProvider)
    {
        ILogger<Program> logger = serviceProvider.GetRequiredService<ILogger<Program>>();
        ETFAverageService purchaseService = serviceProvider.GetRequiredService<ETFAverageService>();

        Console.WriteLine();
        Console.WriteLine("Running ETF average purchase...");
        logger.LogInformation("Starting ETF average purchase.");

        ETFPurchaseResult result = await purchaseService.PurchaseAsync();
        if (!result.AnyPurchase)
        {
            Console.WriteLine("No ETF purchase levels were triggered.");
            logger.LogInformation("ETF average purchase completed with no orders.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine("ETF Purchase Summary");
        Console.WriteLine("---------------------");
        foreach (ETFPurchaseRecord purchase in result.Purchases)
        {
            Console.WriteLine($"{purchase.Symbol,-12} LTP: {purchase.Ltp,10:N2} Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("ETF average purchase completed. PurchaseCount={PurchaseCount}", result.Purchases.Count);
    }

    private static async Task RunStockSwingPurchaseAsync(IServiceProvider serviceProvider)
    {
        ILogger<Program> logger = serviceProvider.GetRequiredService<ILogger<Program>>();
        Console.WriteLine();
        Console.WriteLine("Running Stock Swing Strategy...");
        logger.LogInformation("Starting stock swing strategy execution.");

        var stockSwingService = serviceProvider.GetRequiredService<StockSwingService>();

        var result = await stockSwingService.PurchaseAsync();

        if (!result.AnyPurchase)
        {
            logger.LogInformation("Stock swing finished with no purchases.");
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("No Stock purchases triggered today.");
            Console.ResetColor();
            return;
        }

        Console.ForegroundColor = ConsoleColor.Green;

        Console.WriteLine();
        Console.WriteLine("Stock Purchase Summary");
        Console.WriteLine("--------------------");

        foreach (var purchase in result.Purchases)
        {
            Console.WriteLine(
                $"{purchase.Symbol,-10} " +
                $"Price: {purchase.Ltp:N2} " +
                $"Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("Stock swing finished with {PurchaseCount} purchases.", result.Purchases.Count);

        Console.ResetColor();

        await Task.CompletedTask;
    }

    private static async Task RunStockSwingSellTargetAsync(IServiceProvider serviceProvider, decimal percentage)
    {
        ILogger<Program> logger = serviceProvider.GetRequiredService<ILogger<Program>>();
        StockSwingService stockSwingService = serviceProvider.GetRequiredService<StockSwingService>();

        Console.WriteLine($"Setting sell targets at {percentage.ToString(CultureInfo.InvariantCulture)}% above average buy price...");
        logger.LogInformation("Starting positioned-stock sell target setup. Percentage={Percentage}", percentage);

        IReadOnlyCollection<SellTargetPlacement> placements =
            await stockSwingService.SetSellTargetAsync(percentage);

        if (placements.Count == 0)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine("Sell Target Order Summary");
        Console.WriteLine("-------------------------");
        foreach (var placement in placements)
        {
            Console.WriteLine(
                $"{placement.Symbol,-10} " +
                $"Units: {placement.Quantity:N0} " +
                $"Average: {placement.AveragePrice:N2} " +
                $"Target: {placement.SellTargetPrice:N2} " +
                $"Type: {placement.OrderType} " +
                $"Order: {placement.OrderId}");
        }

        logger.LogInformation("Sell target setup completed. OrdersPlaced={OrderCount}", placements.Count);
    }
}
