using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Console.Commands;

public sealed class TradingCommandRunner
{
    public async Task RunAsync(TradingCommandOptions options, decimal sellTargetPercentage, IServiceProvider serviceProvider, ILogger<TradingCommandRunner> logger)
    {
        switch (options.Command)
        {
            case TradingCommand.EtfAveragePurchase:
                await RunEtfAveragePurchaseAsync(serviceProvider, logger);
                break;
            case TradingCommand.StockSwingPurchase:
                await RunStockSwingPurchaseAsync(serviceProvider, logger);
                break;
            case TradingCommand.StockSwingSetSellTarget:
                await RunStockSwingSellTargetAsync(serviceProvider, sellTargetPercentage, logger);
                break;
            default:
                throw new InvalidOperationException($"Unsupported command '{options.Command}'.");
        }
    }

    private static async Task RunEtfAveragePurchaseAsync(IServiceProvider serviceProvider, ILogger<TradingCommandRunner> logger)
    {
        ETFAverageService purchaseService = serviceProvider.GetRequiredService<ETFAverageService>();
        System.Console.WriteLine();
        System.Console.WriteLine("Running ETF average purchase...");
        logger.LogInformation("Starting ETF average purchase.");

        ETFPurchaseResult result = await purchaseService.PurchaseAsync();
        if (!result.AnyPurchase)
        {
            System.Console.WriteLine("No ETF purchase levels were triggered.");
            logger.LogInformation("ETF average purchase completed with no orders.");
            return;
        }

        System.Console.WriteLine();
        System.Console.WriteLine("ETF Purchase Summary");
        System.Console.WriteLine("---------------------");
        foreach (ETFPurchaseRecord purchase in result.Purchases)
        {
            System.Console.WriteLine($"{purchase.Symbol,-12} LTP: {purchase.Ltp,10:N2} Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("ETF average purchase completed. PurchaseCount={PurchaseCount}", result.Purchases.Count);
    }

    private static async Task RunStockSwingPurchaseAsync(IServiceProvider serviceProvider, ILogger<TradingCommandRunner> logger)
    {
        System.Console.WriteLine();
        System.Console.WriteLine("Running Stock Swing Strategy...");
        logger.LogInformation("Starting stock swing strategy execution.");

        StockSwingService stockSwingService = serviceProvider.GetRequiredService<StockSwingService>();

        var allPurchases = new List<StockPurchaseRecord>();
        bool anyPurchase = false;

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            logger.LogInformation("Running purchase scan {Attempt}/5", attempt);

            StockPurchaseResult result = await stockSwingService.PurchaseAsync();

            if (result.AnyPurchase)
            {
                anyPurchase = true;
                allPurchases.AddRange(result.Purchases);
            }

            // Wait 10 minutes between runs
            if (attempt < 5)
            {
                logger.LogInformation("Waiting 10 minutes before next scan...");

                await Task.Delay(TimeSpan.FromMinutes(10));
            }
        }

        if (!anyPurchase)
        {
            logger.LogInformation("Stock swing finished with no purchases.");

            System.Console.ForegroundColor = ConsoleColor.Yellow;
            System.Console.WriteLine();
            System.Console.WriteLine("No Stock purchases triggered today.");
            System.Console.ResetColor();
            return;
        }

        System.Console.ForegroundColor = ConsoleColor.Green;

        System.Console.WriteLine();
        System.Console.WriteLine("Stock Purchase Summary");
        System.Console.WriteLine("----------------------");

        foreach (var purchase in allPurchases)
        {
            System.Console.WriteLine(
                $"{purchase.Symbol,-10} " +
                $"Price: ₹{purchase.Ltp:N2} " +
                $"Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("Stock swing finished with {PurchaseCount} purchases.", allPurchases.Count);

        System.Console.ResetColor();
    }

    private static async Task RunStockSwingSellTargetAsync(IServiceProvider serviceProvider, decimal percentage, ILogger<TradingCommandRunner> logger)
    {
        StockSwingService stockSwingService = serviceProvider.GetRequiredService<StockSwingService>();
        System.Console.WriteLine($"Setting sell targets at {percentage.ToString(System.Globalization.CultureInfo.InvariantCulture)}% above average buy price...");
        logger.LogInformation("Starting positioned-stock sell target setup. Percentage={Percentage}", percentage);

        IReadOnlyCollection<SellTargetPlacement> placements = await stockSwingService.SetSellTargetAsync(percentage);
        if (placements.Count == 0)
        {
            return;
        }

        System.Console.WriteLine();
        System.Console.WriteLine("Sell Target Order Summary");
        System.Console.WriteLine("-------------------------");
        foreach (SellTargetPlacement placement in placements)
        {
            System.Console.WriteLine(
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
