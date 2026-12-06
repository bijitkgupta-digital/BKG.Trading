using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.StockSwing;

public sealed class StockSwingService
{
    private readonly IScreener _screener;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IBroker _broker;
    private readonly ILogger<StockSwingService> _logger;
    private readonly TradingSettings _settings;

    public StockSwingService(
        IScreener screener,
        IMarketDataProvider marketDataProvider,
        IBroker broker,
        ILogger<StockSwingService> logger,
        TradingSettings settings)
    {
        _screener = screener;
        _marketDataProvider = marketDataProvider;
        _broker = broker;
        _logger = logger;
        _settings = settings;
    }

    public async Task<StockPurchasePlan> GetPurchasePlanAsync()
    {
        decimal availableMargin = await _broker.GetAvailableMarginAsync();
        HashSet<string> existingHoldings = (await _broker.GetExistingStockHoldings()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        SwingScreenerResult screeningResult = await _screener.GetSwingStockListAsync();
        (IReadOnlyCollection<StockPurchaseOption> options, string? allocationReason) =
            await AllocateCapital(availableMargin, existingHoldings, screeningResult.Symbols);

        return new StockPurchasePlan(availableMargin, options)
        {
            RankedStocks = screeningResult.RankedStocks,
            ExistingHoldingSymbols = existingHoldings.OrderBy(symbol => symbol, StringComparer.OrdinalIgnoreCase).ToArray(),
            NoPurchaseReason = options.Count > 0
                ? null
                : screeningResult.Symbols.Count == 0
                    ? screeningResult.NoSelectionReason ?? "The screener did not select any stocks."
                    : allocationReason ?? screeningResult.NoSelectionReason
        };
    }

    public async Task<StockPurchaseResult> PurchaseAsync(IReadOnlyCollection<StockPurchaseOption> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        StockPurchaseOption[] orderedOptions = options.OrderBy(option => option.Symbol).ToArray();
        if (orderedOptions.Any(option => string.IsNullOrWhiteSpace(option.Symbol) || option.UnitsToPurchase <= 0 || option.Ltp <= 0))
        {
            throw new ArgumentException("Purchase options must have a symbol, positive unit count, and positive price.", nameof(options));
        }

        if (orderedOptions.Select(option => option.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count() != orderedOptions.Length)
        {
            throw new ArgumentException("Purchase options cannot contain duplicate symbols.", nameof(options));
        }

        var purchases = new List<StockPurchaseRecord>();
        _logger.LogInformation("Step=OrderSubmissionStarting OrderCount={OrderCount}", orderedOptions.Length);

        foreach (StockPurchaseOption option in orderedOptions)
        {
            _logger.LogInformation(
                "Placing {OrderType} buy order. Symbol={Symbol}, Quantity={Quantity}",
                _settings.BuyOrderType,
                option.Symbol,
                option.UnitsToPurchase);

            if (string.Equals(_settings.BuyOrderType, "Market", StringComparison.OrdinalIgnoreCase))
            {
                await _broker.PlaceMarketBuyOrderAsync(option.Symbol, option.UnitsToPurchase);
            }
            else
            {
                await _broker.PlaceLimitBuyOrderAsync(option.Symbol, option.UnitsToPurchase, option.Ltp);
            }

            await Task.Delay(_settings.BuyOrderPlacementDelayMilliseconds);

            purchases.Add(new StockPurchaseRecord
            {
                Symbol = option.Symbol,
                Ltp = option.Ltp,
                UnitsPurchased = option.UnitsToPurchase
            });
        }

        _logger.LogInformation("Stock swing execution finished. OrdersPlaced={OrdersPlaced}", purchases.Count);
        return CreatePurchaseResult(purchases);
    }

    private async Task<(IReadOnlyCollection<StockPurchaseOption> Options, string? Reason)> AllocateCapital(decimal availableMargin, IEnumerable<string> existingHoldings, IEnumerable<string> screenedStocksForToday)
    {
        var finalStockListToPurchase = new List<StockPurchaseOption>();
        HashSet<string> existingHoldingSymbols = existingHoldings.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> stocksExcludingHoldings = screenedStocksForToday
            .Where(symbol => !existingHoldingSymbols.Contains(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (stocksExcludingHoldings.Count == 0)
        {
            const string reason = "All screened stocks are already in existing holdings, or the screener returned no stocks.";
            _logger.LogWarning("No eligible stocks available after excluding existing holdings. Reason={Reason}", reason);
            return (finalStockListToPurchase, reason);
        }

        IDictionary<string, decimal> stockPrices = await _marketDataProvider.GetLtpsAsync(stocksExcludingHoldings);
        List<KeyValuePair<string, decimal>> eligibleStocks = stockPrices
            .Where(stock => stock.Value > 0)
            .OrderBy(stock => stock.Key)
            .ToList();

        if (eligibleStocks.Count == 0)
        {
            const string reason = "No valid live prices were returned for screened stocks.";
            _logger.LogWarning("No stock prices available. Reason={Reason}", reason);
            return (finalStockListToPurchase, reason);
        }

        decimal capitalPerStock = Math.Min(_settings.PreferredPositionSize, availableMargin / eligibleStocks.Count);
        foreach (KeyValuePair<string, decimal> stock in eligibleStocks)
        {
            int units = (int)(capitalPerStock / stock.Value);
            if (units > 0)
            {
                finalStockListToPurchase.Add(new StockPurchaseOption(
                    stock.Key,
                    stock.Value,
                    units,
                    stock.Value * units));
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
            const string reason = "Available capital is insufficient to buy at least one whole share at the allocated per-stock amount.";
            _logger.LogWarning(
                "Insufficient margin to purchase whole shares within the per-stock capital limit. AvailableMargin={AvailableMargin}, CapitalPerStock={CapitalPerStock}, Reason={Reason}",
                availableMargin,
                capitalPerStock,
                reason);
            return (finalStockListToPurchase, reason);
        }

        return (finalStockListToPurchase, null);
    }

    public async Task<IReadOnlyCollection<SellTargetOption>> GetSellTargetOptionsAsync(decimal percentage)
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
        var proposedTargets = new List<SellTargetOption>();

        foreach (PositionedStock position in positions.Where(x => x.Quantity > 0).OrderBy(x => x.Symbol))
        {
            if (activeTargetsBySymbol.TryGetValue(position.Symbol, out ActiveSellTarget? activeTarget))
            {
                _logger.LogDebug(
                    "Skipping sell-target placement because an active sell GTT already exists. Symbol={Symbol}, TriggerId={TriggerId}, SellPrice={SellPrice}",
                    position.Symbol,
                    activeTarget.TriggerId,
                    activeTarget.SellPrice);
                continue;
            }

            if (position.AveragePrice <= 0 || position.LastPrice <= 0)
            {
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
            bool isMarketSell = sellTargetPrice <= position.LastPrice;
            proposedTargets.Add(new SellTargetOption(position, sellTargetPrice, isMarketSell));
        }

        if (proposedTargets.Count == 0)
        {
            _logger.LogInformation("No sell-target orders available for placement. Percentage={Percentage}", percentage);
        }

        return proposedTargets;
    }

    public async Task<IReadOnlyCollection<SellTargetPlacement>> SetSellTargetAsync(IReadOnlyCollection<SellTargetOption> options, decimal percentage)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (percentage < TradingSettings.MinimumSellMarkupPercentage)
        {
            throw new ArgumentOutOfRangeException(
                nameof(percentage),
                $"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%.");
        }

        HashSet<string> activeTargetSymbols = (await _broker.GetActiveSellTargetsAsync())
            .Select(target => target.Symbol)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var placements = new List<SellTargetPlacement>();

        foreach (SellTargetOption option in options)
        {
            PositionedStock position = option.Position;
            if (string.IsNullOrWhiteSpace(position.Symbol)
                || position.Quantity <= 0
                || option.SellTargetPrice <= 0)
            {
                throw new ArgumentException("Sell-target options must have a symbol, positive quantity, and positive target price.", nameof(options));
            }

            if (!activeTargetSymbols.Add(position.Symbol))
            {
                _logger.LogWarning("Skipping sell-target placement because an active sell GTT already exists. Symbol={Symbol}", position.Symbol);
                continue;
            }

            string orderId = option.IsMarketSell
                ? await _broker.PlaceMarketSellOrderAsync(position)
                : await _broker.PlaceSellGttAsync(position, option.SellTargetPrice);

            placements.Add(new SellTargetPlacement(
                position.Symbol,
                position.Quantity,
                position.AveragePrice,
                option.SellTargetPrice,
                option.OrderType,
                orderId));

            _logger.LogInformation(
                "Sell order placed. Symbol={Symbol}, Quantity={Quantity}, AveragePrice={AveragePrice}, CurrentPrice={CurrentPrice}, TargetPrice={TargetPrice}, Percentage={Percentage}, OrderType={OrderType}, OrderId={OrderId}",
                position.Symbol,
                position.Quantity,
                position.AveragePrice,
                position.LastPrice,
                option.SellTargetPrice,
                percentage,
                option.OrderType,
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
