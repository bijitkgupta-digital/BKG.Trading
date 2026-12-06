using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Console.Commands;

public sealed class TradingCommandRunner
{
    private readonly ETFAverageService _etfAverageService;
    private readonly StockSwingService _stockSwingService;

    public TradingCommandRunner(ETFAverageService etfAverageService, StockSwingService stockSwingService)
    {
        _etfAverageService = etfAverageService;
        _stockSwingService = stockSwingService;
    }

    public async Task RunAsync(TradingCommandOptions options, decimal sellTargetPercentage, ILogger<TradingCommandRunner> logger)
    {
        switch (options.Command)
        {
            case TradingCommand.EtfAveragePurchase:
                await RunEtfAveragePurchaseAsync(logger);
                break;
            case TradingCommand.StockSwingPurchase:
                await RunStockSwingPurchaseAsync(logger);
                break;
            case TradingCommand.StockSwingSetSellTarget:
                await RunStockSwingSellTargetAsync(sellTargetPercentage, logger);
                break;
            default:
                throw new InvalidOperationException($"Unsupported command '{options.Command}'.");
        }
    }

    private async Task RunEtfAveragePurchaseAsync(ILogger<TradingCommandRunner> logger)
    {
        System.Console.WriteLine();
        System.Console.WriteLine("Running ETF average purchase...");
        logger.LogInformation("Starting ETF average purchase.");

        ETFPurchaseResult result = await _etfAverageService.PurchaseAsync();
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

    private async Task RunStockSwingPurchaseAsync(ILogger<TradingCommandRunner> logger)
    {
        System.Console.WriteLine();
        System.Console.WriteLine("Running Stock Swing Strategy...");
        logger.LogInformation("Starting stock swing strategy execution.");

        var allPurchases = new List<StockPurchaseRecord>();

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            logger.LogInformation("Running purchase scan {Attempt}/5", attempt);
            System.Console.WriteLine("Fetching live market data from Yahoo...");
            StockPurchasePlan plan = await _stockSwingService.GetPurchasePlanAsync();
            PrintRankedStocks(plan.RankedStocks);

            if (plan.Options.Count == 0)
            {
                System.Console.WriteLine("No eligible stock purchases are available.");
                System.Console.WriteLine($"Reason: {plan.NoPurchaseReason ?? "No purchase options were generated."}");
            }
            else
            {
                System.Console.WriteLine();
                System.Console.WriteLine("ORDER PREVIEW");
                System.Console.WriteLine("========================================================");
                System.Console.WriteLine($"{"SYMBOL",-15} {"LTP",12} {"UNITS",10} {"CAPITAL ALLOCATION",20}");

                foreach (StockPurchaseOption option in plan.Options)
                {
                    System.Console.WriteLine(
                        $"{option.Symbol,-15} " +
                        $"{option.Ltp,12:N2} " +
                        $"{option.UnitsToPurchase,10} " +
                        $"{option.CapitalAllocation,20:N2}");
                }

                decimal totalCapitalAllocation = plan.Options.Sum(option => option.CapitalAllocation);
                System.Console.WriteLine("--------------------------------------------------------");
                System.Console.WriteLine($"Total Capital Allocation : ₹{totalCapitalAllocation:N2}");
                System.Console.WriteLine($"Total Available Capital  : ₹{plan.AvailableMargin:N2}");
                System.Console.WriteLine("========================================================");
                System.Console.Write("Place selected buy orders? (Y/N): ");

                ConsoleKeyInfo key = System.Console.ReadKey();
                System.Console.WriteLine();
                if (key.Key == ConsoleKey.Y)
                {
                    StockPurchaseResult result = await _stockSwingService.PurchaseAsync(plan.Options);
                    allPurchases.AddRange(result.Purchases);
                }
                else
                {
                    System.Console.ForegroundColor = ConsoleColor.Yellow;
                    System.Console.WriteLine("Order placement cancelled by user.");
                    System.Console.ResetColor();
                    logger.LogInformation("Stock purchase placement cancelled by user. Attempt={Attempt}", attempt);
                }
            }

            if (attempt < 5)
            {
                const int waitMinutes = 10;
                logger.LogInformation("Waiting {WaitMinutes} minutes before next scan.", waitMinutes);
                System.Console.WriteLine($"Waiting {waitMinutes} minutes before next scan...");
                await Task.Delay(TimeSpan.FromMinutes(waitMinutes));
            }
        }

        if (allPurchases.Count == 0)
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

        foreach (StockPurchaseRecord purchase in allPurchases)
        {
            System.Console.WriteLine(
                $"{purchase.Symbol,-10} " +
                $"Price: ₹{purchase.Ltp:N2} " +
                $"Units: {purchase.UnitsPurchased}");
        }

        logger.LogInformation("Stock swing finished with {PurchaseCount} purchases.", allPurchases.Count);
        System.Console.ResetColor();
    }

    private static void PrintRankedStocks(IReadOnlyCollection<RankedSwingStock> stocks)
    {
        if (stocks.Count == 0)
        {
            return;
        }

        System.Console.WriteLine();
        System.Console.WriteLine("SWING STOCK RANKING BREAKDOWN");
        System.Console.WriteLine(new string('-', 142));
        System.Console.WriteLine(
            $"{"SYMBOL",-16} {"TOTAL",7} {"FRESH",7} {"PULLBACK",9} {"REL STR",8} {"EMA20",7} {"VOLUME",7} {"BREAKOUT",9} {"TREND",7} {"MOMENTUM",9} {"RSI",6} {"EMA200",7}");
        System.Console.WriteLine(new string('-', 142));

        foreach (RankedSwingStock stock in stocks)
        {
            System.Console.WriteLine(
                $"{stock.Symbol,-16} {stock.Score,7:N0} {stock.TrendFreshnessScore,7:N0} {stock.IntradayPullbackScore,9:N0} {stock.RelativeStrengthScore,8:N2} {stock.Ema20DistanceScore,7:N0} {stock.VolumeScore,7:N1} {stock.BreakoutScore,9:N1} {stock.TrendStrengthScore,7:N0} {stock.MomentumScore,9:N0} {stock.RsiScore,6:N0} {stock.Ema200Score,7:N0}");
        }

        System.Console.WriteLine(new string('-', 142));
    }

    private async Task RunStockSwingSellTargetAsync(decimal percentage, ILogger<TradingCommandRunner> logger)
    {
        System.Console.WriteLine($"Setting sell targets at {percentage.ToString(System.Globalization.CultureInfo.InvariantCulture)}% above average buy price...");
        logger.LogInformation("Starting positioned-stock sell target setup. Percentage={Percentage}", percentage);

        IReadOnlyCollection<SellTargetOption> options = await _stockSwingService.GetSellTargetOptionsAsync(percentage);
        if (options.Count == 0)
        {
            System.Console.WriteLine("No new sell orders to place.");
            return;
        }

        System.Console.WriteLine();
        System.Console.WriteLine("Positioned Stocks and Sell Target Preview");
        System.Console.WriteLine("-----------------------------------------------------------------------------------------------");
        System.Console.WriteLine($"{"SYMBOL",-14} {"UNITS",8} {"AVERAGE",12} {"CURRENT",12} {"SELL PRICE",12}  COMMENT");
        System.Console.WriteLine("-----------------------------------------------------------------------------------------------");
        foreach (SellTargetOption option in options)
        {
            PositionedStock position = option.Position;
            System.Console.WriteLine(
                $"{position.Symbol,-14} {position.Quantity,8:N0} {position.AveragePrice,12:N2} {position.LastPrice,12:N2} {option.SellTargetPrice,12:N2}  {option.OrderType}");
        }

        System.Console.WriteLine("-----------------------------------------------------------------------------------------------");
        System.Console.Write($"Place {options.Count} sell order(s) at {percentage:N2}% target? Type Y to confirm: ");
        string? confirmation = System.Console.ReadLine();
        if (!string.Equals(confirmation?.Trim(), "Y", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Sell-target placement cancelled by user. ProposedOrderCount={OrderCount}", options.Count);
            System.Console.WriteLine("Sell-target placement cancelled; no orders were placed.");
            return;
        }

        IReadOnlyCollection<SellTargetPlacement> placements = await _stockSwingService.SetSellTargetAsync(options, percentage);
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
