using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.StockSwing;

public sealed class StockSwingService
{
    private readonly IScreener _screener;
    private readonly ILTPProvider _ltpProvider;
    private readonly IBroker _broker;
    private readonly ILogger<StockSwingService> _logger;
    private readonly TradingSettings _settings;

    public StockSwingService(
        IScreener screener,
        ILTPProvider ltpProvider,
        IBroker broker,
        ILogger<StockSwingService> logger,
        TradingSettings settings)
    {
        _screener = screener;
        _ltpProvider = ltpProvider;
        _broker = broker;
        _logger = logger;
        _settings = settings;
    }

    public async Task<StockPurchaseResult> PurchaseAsync()
    {
        var purchases = new List<StockPurchaseRecord>();

        decimal availableMargin = await _broker.GetAvailableMarginAsync();
        HashSet<string> existingHoldings = (await _broker.GetExistingStockHoldings()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> screenedStocksForToday = await _screener.GetSwingStockListAsync();
        IDictionary<string, KeyValuePair<int, decimal>> finalStockListToPurchase = await AllocateCapital(availableMargin, existingHoldings, screenedStocksForToday);

        if (finalStockListToPurchase.Count == 0)
        {
            return CreatePurchaseResult(purchases);
        }

        var orderPreview = finalStockListToPurchase.OrderBy(x => x.Key).Select(x => new
            {
                Symbol = x.Key,
                Ltp = x.Value.Value,
                Units = x.Value.Key,
                CapitalAllocation = x.Value.Value * x.Value.Key
            });

        decimal totalCapitalAllocation = orderPreview.Sum(x => x.CapitalAllocation);

        Console.WriteLine();
        Console.WriteLine("========================================================");
        Console.WriteLine("ORDER PREVIEW");
        Console.WriteLine("========================================================");
        Console.WriteLine($"{"SYMBOL",-15} {"LTP",12} {"UNITS",10} {"CAPITAL ALLOCATION",20}");

        foreach (var stock in orderPreview)
        {
            Console.WriteLine(
                $"{stock.Symbol,-15} " +
                $"{stock.Ltp,12:N2} " +
                $"{stock.Units,10} " +
                $"{stock.CapitalAllocation,20:N2}");
        }

        Console.WriteLine("--------------------------------------------------------");
        Console.WriteLine($"Total Capital Allocation : ₹{totalCapitalAllocation:N2}");
        Console.WriteLine($"Total Available Capital  : ₹{availableMargin:N2}");
        Console.WriteLine("========================================================");

        Console.WriteLine();
        Console.Write($"Place {_settings.BuyOrderType.ToUpperInvariant()} orders? (Y/N): ");

        ConsoleKeyInfo key = Console.ReadKey();
        Console.WriteLine();

        if (key.Key != ConsoleKey.Y)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("Order placement cancelled by user.");
            Console.ResetColor();
            return CreatePurchaseResult(purchases);
        }

        _logger.LogInformation("Step=OrderSubmissionStarting OrderCount={OrderCount}", finalStockListToPurchase.Count);

        foreach (var stock in finalStockListToPurchase.OrderBy(x => x.Key))
        {
            int quantity = stock.Value.Key;
            decimal ltp = stock.Value.Value;

            _logger.LogInformation(
                "Placing {OrderType} buy order. Symbol={Symbol}, Quantity={Quantity}",
                _settings.BuyOrderType,
                stock.Key,
                quantity);

            if (string.Equals(_settings.BuyOrderType, "Market", StringComparison.OrdinalIgnoreCase))
            {
                await _broker.PlaceMarketBuyOrderAsync(stock.Key, quantity);
            }
            else
            {
                await _broker.PlaceLimitBuyOrderAsync(stock.Key, quantity, ltp);
            }

            await Task.Delay(_settings.BuyOrderPlacementDelayMilliseconds);

            purchases.Add(new StockPurchaseRecord
            {
                Symbol = stock.Key,
                Ltp = ltp,
                UnitsPurchased = quantity
            });
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine();
        Console.WriteLine("========================================================");
        Console.WriteLine("ORDERS PLACED SUCCESSFULLY");
        Console.WriteLine("========================================================");
        Console.WriteLine($"Orders Placed : {purchases.Count}");
        Console.ResetColor();

        _logger.LogInformation("Stock swing execution finished. OrdersPlaced={OrdersPlaced}", purchases.Count);

        return CreatePurchaseResult(purchases);
    }

    private async Task<IDictionary<string, KeyValuePair<int, decimal>>> AllocateCapital(decimal availableMargin, IEnumerable<string> existingHoldings, IEnumerable<string> screenedStocksForToday)
    {
        var finalStockListToPurchase = new Dictionary<string, KeyValuePair<int, decimal>>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> existingHoldingSymbols = existingHoldings.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> stocksExcludingHoldings = screenedStocksForToday
            .Where(symbol => !existingHoldingSymbols.Contains(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (stocksExcludingHoldings.Count == 0)
        {
            _logger.LogWarning("No eligible stocks available after excluding existing holdings.");

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine();
            Console.WriteLine("No eligible stocks available after holding exclusion.");
            Console.ResetColor();

            return finalStockListToPurchase;
        }

        IDictionary<string, decimal> stockPrices = await _ltpProvider.FetchLTPAsync(stocksExcludingHoldings);
        List<KeyValuePair<string, decimal>> eligibleStocks = stockPrices
            .Where(stock => stock.Value > 0)
            .OrderBy(stock => stock.Key)
            .ToList();

        if (eligibleStocks.Count == 0)
        {
            _logger.LogWarning("No stock prices available.");
            return finalStockListToPurchase;
        }

        decimal capitalPerStock = Math.Min(_settings.PreferredPositionSize, availableMargin / eligibleStocks.Count);
        foreach (KeyValuePair<string, decimal> stock in eligibleStocks)
        {
            int units = (int)(capitalPerStock / stock.Value);
            if (units > 0)
            {
                finalStockListToPurchase.Add(stock.Key, new KeyValuePair<int, decimal>(units, stock.Value));
            }
            else
            {
                _logger.LogWarning(
                    "Skipping stock because its price exceeds the allocated capital. Symbol={Symbol}, Price={Price}, CapitalPerStock={CapitalPerStock}",
                    stock.Key,
                    stock.Value,
                    capitalPerStock);
            }
        }

        if (finalStockListToPurchase.Count == 0)
        {
            _logger.LogWarning(
                "Insufficient margin to purchase whole shares within the per-stock capital limit. AvailableMargin={AvailableMargin}, CapitalPerStock={CapitalPerStock}",
                availableMargin,
                capitalPerStock);

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine();
            Console.WriteLine("Insufficient margin to purchase whole shares within the per-stock capital limit.");
            Console.WriteLine("Skipping swing stock purchase process.");
            Console.ResetColor();
        }

        return finalStockListToPurchase;
    }

    public async Task<IReadOnlyCollection<SellTargetPlacement>> SetSellTargetAsync(decimal percentage)
    {
        if (percentage < TradingSettings.MinimumSellMarkupPercentage)
        {
            throw new ArgumentOutOfRangeException(
                nameof(percentage),
                $"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%.");
        }

        IReadOnlyCollection<PositionedStock> positions = await _broker.GetPositionedStocksAsync();
        IReadOnlyCollection<ActiveSellTarget> activeSellTargets = await _broker.GetActiveSellTargetsAsync();
        Dictionary<string, ActiveSellTarget> activeTargetsBySymbol = activeSellTargets
            .GroupBy(target => target.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var proposedTargets = new List<(PositionedStock Position, decimal TargetPrice, string OrderType)>();

        Console.WriteLine();
        Console.WriteLine("Positioned Stocks and Sell Target Preview");
        Console.WriteLine("-----------------------------------------------------------------------------------------------");
        Console.WriteLine($"{"SYMBOL",-14} {"UNITS",8} {"AVERAGE",12} {"CURRENT",12} {"SELL PRICE",12}  COMMENT");
        Console.WriteLine("-----------------------------------------------------------------------------------------------");

        foreach (PositionedStock position in positions.Where(x => x.Quantity > 0).OrderBy(x => x.Symbol))
        {
            if (activeTargetsBySymbol.TryGetValue(position.Symbol, out ActiveSellTarget? activeTarget))
            {
                Console.WriteLine(
                    $"{position.Symbol,-14} {position.Quantity,8:N0} {position.AveragePrice,12:N2} {position.LastPrice,12:N2} {activeTarget.SellPrice,12:N2}  Existing GTT");
                _logger.LogDebug(
                    "Skipping sell-target placement because an active sell GTT already exists. Symbol={Symbol}, TriggerId={TriggerId}, SellPrice={SellPrice}",
                    position.Symbol,
                    activeTarget.TriggerId,
                    activeTarget.SellPrice);
                continue;
            }

            if (position.AveragePrice <= 0 || position.LastPrice <= 0)
            {
                Console.WriteLine(
                    $"{position.Symbol,-14} {position.Quantity,8:N0} {position.AveragePrice,12:N2} {position.LastPrice,12:N2} {"-",12}  Invalid Price");
                _logger.LogWarning(
                    "Skipping sell target due to invalid position prices. Symbol={Symbol}, AveragePrice={AveragePrice}, CurrentPrice={CurrentPrice}",
                    position.Symbol,
                    position.AveragePrice,
                    position.LastPrice);
                continue;
            }

            decimal unroundedTarget = position.AveragePrice * (1 + percentage / 100m);
            decimal sellTargetPrice = Math.Ceiling(unroundedTarget / _settings.SellPriceTickSize)
                * _settings.SellPriceTickSize;
            string orderType = sellTargetPrice <= position.LastPrice ? "Market Sell" : "New GTT";
            proposedTargets.Add((position, sellTargetPrice, orderType));

            Console.WriteLine(
                $"{position.Symbol,-14} {position.Quantity,8:N0} {position.AveragePrice,12:N2} {position.LastPrice,12:N2} {sellTargetPrice,12:N2}  {orderType}");
        }

        Console.WriteLine("-----------------------------------------------------------------------------------------------");
        if (proposedTargets.Count == 0)
        {
            Console.WriteLine("No new sell orders to place.");
            _logger.LogInformation("No sell-target orders available for placement. Percentage={Percentage}", percentage);
            return Array.Empty<SellTargetPlacement>();
        }

        Console.WriteLine($"Place {proposedTargets.Count} sell order(s) at {percentage:N2}% target? Type Y to confirm: ");
        string? confirmation = Console.ReadLine();
        if (!string.Equals(confirmation?.Trim(), "Y", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Sell-target placement cancelled by user. ProposedOrderCount={OrderCount}", proposedTargets.Count);
            Console.WriteLine("Sell-target placement cancelled; no orders were placed.");
            return Array.Empty<SellTargetPlacement>();
        }

        var placements = new List<SellTargetPlacement>();
        foreach ((PositionedStock position, decimal sellTargetPrice, string orderType) in proposedTargets)
        {
            string orderId;
            if (orderType == "Market Sell")
            {
                orderId = await _broker.PlaceMarketSellOrderAsync(position);
            }
            else
            {
                orderId = await _broker.PlaceSellGttAsync(position, sellTargetPrice);
            }

            placements.Add(new SellTargetPlacement(
                position.Symbol,
                position.Quantity,
                position.AveragePrice,
                sellTargetPrice,
                orderType,
                orderId));

            _logger.LogInformation(
                "Sell order placed. Symbol={Symbol}, Quantity={Quantity}, AveragePrice={AveragePrice}, CurrentPrice={CurrentPrice}, TargetPrice={TargetPrice}, Percentage={Percentage}, OrderType={OrderType}, OrderId={OrderId}",
                position.Symbol,
                position.Quantity,
                position.AveragePrice,
                position.LastPrice,
                sellTargetPrice,
                percentage,
                orderType,
                orderId);
        }

        return placements;
    }

    private static StockPurchaseResult CreatePurchaseResult(IReadOnlyCollection<StockPurchaseRecord> purchases)
    {
        return new StockPurchaseResult
        {
            ExecutedAt = DateTime.UtcNow,
            Purchases = purchases
        };
    }
}
