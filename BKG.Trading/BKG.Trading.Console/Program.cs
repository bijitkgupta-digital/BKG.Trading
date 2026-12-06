using BKG.Trading.Console.Commands;
using BKG.Trading.DependencyInjection;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

internal class Program
{
    private static async Task<int> Main(string[] args)
    {
        IConfiguration configuration = BuildConfiguration();
        TradingSettings settings = configuration.GetSection("Trading").Get<TradingSettings>() ?? new();
        settings.Validate();

        TradingCommandOptions? options = null;
        TradingCommandParser parser = new();
        if (!parser.TryParse(args, out options))
        {
            PrintUsage(settings, configuration.GetSection("Accounts").GetChildren()
                .Select(account => new KeyValuePair<string, string>(account.Key, account["DisplayName"] ?? account.Key)));
            return 2;
        }

        decimal sellTargetPercentage = options!.SellTargetPercentage ?? settings.SellTargetPercentage;
        using ILoggerFactory loggerFactory = BuildLoggerFactory(configuration);
        ILogger<Program> logger = loggerFactory.CreateLogger<Program>();
        ILogger<TradingCommandRunner> runnerLogger = loggerFactory.CreateLogger<TradingCommandRunner>();

        Console.WriteLine("BKG.Trading command runner");
        logger.LogInformation("Trading command execution started. Command={Command}", options.Command);

        try
        {
            TradingServiceFactory serviceFactory = new();
            IServiceProvider serviceProvider = await serviceFactory.BuildAsync(
                configuration,
                loggerFactory,
                settings,
                options.AccountId,
                configureAdditionalServices: services => services.AddTransient<TradingCommandRunner>());
            logger.LogInformation("Selected trading account. Account={AccountId}", options.AccountId);

            TradingCommandRunner runner = serviceProvider.GetRequiredService<TradingCommandRunner>();
            await runner.RunAsync(options, sellTargetPercentage, runnerLogger);

            logger.LogInformation("Trading command execution completed successfully. Command={Command}", options.Command);
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Trading command failed. Command={Command}", options.Command);
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine();
            Console.WriteLine($"Trading command failed: {ex.Message}");
            Console.ResetColor();
            return 1;
        }
    }

    private static IConfiguration BuildConfiguration()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .AddEnvironmentVariables()
            .Build();
    }

    private static ILoggerFactory BuildLoggerFactory(IConfiguration configuration)
    {
        string logDirectoryPath = Path.Combine(AppContext.BaseDirectory, "Logs");
        string logLevelValue = configuration["Logging:MinimumLevel"] ?? "Information";
        if (!Enum.TryParse(logLevelValue, ignoreCase: true, out LogLevel minimumLogLevel))
        {
            throw new InvalidOperationException($"Logging:MinimumLevel '{logLevelValue}' is not a valid log level.");
        }

        string timestampFormat = configuration["Logging:TimestampFormat"] ?? "HH:mm:ss ";
        string logFileNamePrefix = configuration["Logging:FileNamePrefix"] ?? "Trading";

        return LoggerFactory.Create(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(minimumLogLevel);
            logging.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = timestampFormat;
            });
            logging.AddFilter<ConsoleLoggerProvider>((category, level) => false);
            logging.AddProvider(new TextFileLoggerProvider(logDirectoryPath, logFileNamePrefix));
        });
    }

    private static void PrintUsage(TradingSettings settings, IEnumerable<KeyValuePair<string, string>> accounts)
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  BKG.Trading.Console etfaverage purchase --account <account-id>");
        Console.WriteLine("  BKG.Trading.Console stockswing purchase --account <account-id>");
        Console.WriteLine($"  BKG.Trading.Console stockswing set-sell-target --account <account-id> [--percentage <percent|NULL>] (default {settings.SellTargetPercentage:N2}%)");

        string configuredAccounts = string.Join(", ", accounts.Select(account => $"{account.Value} ({account.Key})"));
        Console.WriteLine($"Configured accounts: {(string.IsNullOrWhiteSpace(configuredAccounts) ? "none" : configuredAccounts)}");
    }
}
