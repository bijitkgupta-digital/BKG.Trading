using BKG.Trading.Adapters;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Logging;
using BKG.Trading.Repository.SQL;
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

        if (!TryParseCommand(args, out string command, out decimal? requestedSellTargetPercentage))
        {
            PrintUsage(settings);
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
            IServiceProvider serviceProvider = await BuildServiceProvider(configuration, loggerFactory, settings);

            if (command == "purchase")
            {
                await RunStockSwingPurchaseAsync(serviceProvider);
            }
            else
            {
                await RunStockSwingSellTargetAsync(serviceProvider, sellTargetPercentage);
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

    private static bool TryParseCommand(string[] args, out string command, out decimal? sellTargetPercentage)
    {
        command = string.Empty;
        sellTargetPercentage = null;

        if (args.Length < 2 || !string.Equals(args[0], "stockswing", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(args[1], "purchase", StringComparison.OrdinalIgnoreCase) && args.Length == 2)
        {
            command = "purchase";
            return true;
        }

        if (!string.Equals(args[1], "set-sell-target", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (args.Length == 2)
        {
            command = "set-sell-target";
            return true;
        }

        if (args.Length != 4 || !string.Equals(args[2], "--percentage", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(args[3], "null", StringComparison.OrdinalIgnoreCase))
        {
            command = "set-sell-target";
            return true;
        }

        if (!decimal.TryParse(args[3], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedPercentage)
            || parsedPercentage < TradingSettings.MinimumSellMarkupPercentage)
        {
            return false;
        }

        command = "set-sell-target";
        sellTargetPercentage = parsedPercentage;
        return true;
    }

    private static void PrintUsage(TradingSettings settings)
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  BKG.Trading.Console stockswing purchase");
        Console.WriteLine($"  BKG.Trading.Console stockswing set-sell-target [--percentage <percent|NULL>] (default {settings.SellTargetPercentage:N2}%)");
    }

    private static async Task<IServiceProvider> BuildServiceProvider(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TradingSettings settings)
    {
        string dbConnectionString = configuration.GetConnectionString("TradingDatabase")
            ?? throw new InvalidOperationException("Connection string 'TradingDatabase' not found.");
        string kiteApiKey = configuration["KiteConfig:ApiKey"]
            ?? throw new InvalidOperationException("Kite ApiKey configuration is missing.");
        string kiteApiSecret = configuration["KiteConfig:AccessToken"]
            ?? throw new InvalidOperationException("Kite access-token configuration is missing.");

        ILogger<KiteConnectClient> kiteLogger = loggerFactory.CreateLogger<KiteConnectClient>();
        IBroker kiteBroker = await KiteConnectClient.CreateAsync(kiteApiKey, kiteApiSecret, settings, kiteLogger);

        var services = new ServiceCollection()
            .AddSingleton(loggerFactory)
            .AddSingleton(settings)
            .AddSingleton(typeof(ILogger<>), typeof(Logger<>))
            .AddSingleton<ITradingRepository>(_ => new DapperTradingRepository(dbConnectionString))
            .AddSingleton<IBroker>(kiteBroker)
            .AddTransient<ETFPurchaseService>()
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

    private static async Task RunEtfAveragingAsync(IServiceProvider serviceProvider)
    {
        ILogger<Program> logger = serviceProvider.GetRequiredService<ILogger<Program>>();
        Console.WriteLine();
        Console.WriteLine("Running ETF Averaging Strategy...");
        logger.LogInformation("Starting ETF averaging strategy execution.");

        var purchaseService =
            serviceProvider.GetRequiredService<ETFPurchaseService>();

        var result =
            await purchaseService.ExecuteAsync();

        if (!result.AnyPurchase)
        {
            logger.LogInformation("ETF averaging finished with no purchases.");
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("No ETF purchases triggered today.");
            Console.ResetColor();
            return;
        }

        Console.ForegroundColor = ConsoleColor.Green;

        Console.WriteLine();
        Console.WriteLine("ETF Purchase Summary");
        Console.WriteLine("--------------------");

        foreach (var purchase in result.Purchases)
        {
            Console.WriteLine(
                $"{purchase.Symbol,-10} " +
                $"Price: {purchase.Ltp:N2} " +
                $"Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("ETF averaging finished with {PurchaseCount} purchases.", result.Purchases.Count);

        Console.ResetColor();

        await Task.CompletedTask;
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
