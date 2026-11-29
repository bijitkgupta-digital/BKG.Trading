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
    private readonly StockSwingSettings _stockSwingSettings;

    public StockSwingService(
        IScreener screener,
        ILTPProvider ltpProvider,
        IBroker broker,
        ILogger<StockSwingService> logger,
        TradingSettings settings,
        StockSwingSettings stockSwingSettings)
    {
        _screener = screener;
        _ltpProvider = ltpProvider;
        _broker = broker;
        _logger = logger;
        _settings = settings;
        _stockSwingSettings = stockSwingSettings;
    }

    public async Task<StockPurchaseResult> PurchaseAsync()
    {
        var purchases = new List<StockPurchaseRecord>();
        decimal availableMargin = await _broker.GetAvailableMarginAsync();
        if (availableMargin < _stockSwingSettings.MinimumFundAllotment)
        {
            _logger.LogWarning(
                "Skipping stock swing due to insufficient margin. AvailableMargin={AvailableMargin}, MinimumRequired={MinimumRequired}",
                availableMargin,
                _stockSwingSettings.MinimumFundAllotment);

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine();
            Console.WriteLine("Insufficient margin available.");
            Console.WriteLine("Skipping swing stock purchase process.");
            Console.ResetColor();

            return CreatePurchaseResult(purchases);
        }

        HashSet<string> existingHoldings = (await _broker.GetExistingStockHoldings())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int maximumStocksToPurchase = Math.Max(0, Math.Min(
            (int)(availableMargin / _stockSwingSettings.MinimumFundAllotment),
            _settings.MaximumStockPoolSize - existingHoldings.Count));

        IEnumerable<string> selectedStocks = (await _screener.GetSwingStockListAsync())
            .Where(x => !existingHoldings.Contains(x.Key))
            .OrderBy(x => x.Value)
            .Take(maximumStocksToPurchase)
            .Select(x => x.Key)
            .ToList();

        if (!selectedStocks.Any())
        {
            _logger.LogWarning("No eligible stocks available after excluding existing holdings.");

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine();
            Console.WriteLine("No eligible stocks available after holding exclusion.");
            Console.ResetColor();

            return CreatePurchaseResult(purchases);
        }

        decimal fundAllotmentPerStock = availableMargin / selectedStocks.Count();
        IDictionary<string, decimal> stockPrices = await _ltpProvider.FetchLTPAsync(selectedStocks);
        IDictionary<string, int> stockUnits = stockPrices
            .Where(x => x.Value > 0)
            .ToDictionary(x => x.Key, x => Math.Max(1, (int)(fundAllotmentPerStock / x.Value)));

        var orderPreview = stockUnits
            .OrderBy(x => x.Key)
            .Select(x => new
            {
                Symbol = x.Key,
                Ltp = stockPrices[x.Key],
                Units = x.Value,
                CapitalAllocation = stockPrices[x.Key] * x.Value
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
        Console.WriteLine($"Press ENTER to place {_settings.BuyOrderType.ToUpperInvariant()} orders...");
        Console.ReadLine();

        _logger.LogInformation("Step=OrderSubmissionStarting OrderCount={OrderCount}", stockUnits.Count);

        foreach (var stock in stockUnits.Where(x => x.Value > 0))
        {
            _logger.LogInformation(
                "Placing {OrderType} buy order. Symbol={Symbol}, Quantity={Quantity}",
                _settings.BuyOrderType,
                stock.Key,
                stock.Value);

            if (string.Equals(_settings.BuyOrderType, "Market", StringComparison.OrdinalIgnoreCase))
            {
                await _broker.PlaceMarketBuyOrderAsync(stock.Key, stock.Value);
            }
            else
            {
                await _broker.PlaceLimitBuyOrderAsync(stock.Key, stock.Value, stockPrices[stock.Key]);
            }

            await Task.Delay(_settings.BuyOrderPlacementDelayMilliseconds);

            purchases.Add(new StockPurchaseRecord
            {
                Symbol = stock.Key,
                Ltp = stockPrices[stock.Key],
                UnitsPurchased = stock.Value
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
