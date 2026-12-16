using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.StockSwing;

public sealed class StockSwingService
{
    private readonly IPurchaseScreener _screener;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IBroker _broker;
    private readonly ILogger<StockSwingService> _logger;
    private readonly TradingSettings _settings;

    public StockSwingService(
        IPurchaseScreener screener,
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
        SwingScreenerResult screeningResult = await _screener.GetBuyStockListAsync();
        (IReadOnlyCollection<StockPurchaseOption> options, IReadOnlyCollection<StockPurchasePreview> previews, string? allocationReason) =
            await AllocateCapital(
                availableMargin,
                existingHoldings,
                screeningResult.Symbols.Concat(screeningResult.RankedStocks.Select(stock => stock.Symbol)));

        return new StockPurchasePlan(availableMargin, options)
        {
            RankedStocks = screeningResult.RankedStocks,
            PurchasePreviews = previews,
            ExistingHoldingSymbols = existingHoldings.OrderBy(symbol => symbol, StringComparer.OrdinalIgnoreCase).ToArray(),
            NoPurchaseReason = options.Count > 0
                ? null
                : screeningResult.Symbols.Count == 0 && screeningResult.RankedStocks.Count == 0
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

    private async Task<(IReadOnlyCollection<StockPurchaseOption> Options, IReadOnlyCollection<StockPurchasePreview> Previews, string? Reason)> AllocateCapital(
        decimal availableMargin,
        IEnumerable<string> existingHoldings,
        IEnumerable<string> screenedStocksForToday)
    {
        List<StockPurchaseOption> options = new();
        List<StockPurchasePreview> previews = new();
        HashSet<string> existingHoldingSymbols = existingHoldings.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] screenedSymbols = screenedStocksForToday
            .Where(symbol => !string.IsNullOrWhiteSpace(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (screenedSymbols.Length == 0)
        {
            return (options, previews, "The screener did not select any stocks.");
        }

        IDictionary<string, decimal> stockPrices = await _marketDataProvider.GetLtpsAsync(screenedSymbols);
        Dictionary<string, decimal> pricesBySymbol = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, decimal> stockPrice in stockPrices)
        {
            pricesBySymbol[stockPrice.Key] = stockPrice.Value;
        }

        int eligibleStockCount = screenedSymbols.Count(symbol =>
            !existingHoldingSymbols.Contains(symbol)
            && pricesBySymbol.TryGetValue(symbol, out decimal price)
            && price > 0);
        decimal capitalPerStock = eligibleStockCount == 0
            ? 0m
            : Math.Max(0m, Math.Min(_settings.PreferredPositionSize, availableMargin / eligibleStockCount));

        foreach (string symbol in screenedSymbols)
        {
            bool hasValidPrice = pricesBySymbol.TryGetValue(symbol, out decimal price) && price > 0;
            decimal? suggestedLtp = hasValidPrice ? price : null;
            int? suggestedUnits = hasValidPrice ? (int)(capitalPerStock / price) : null;
            decimal? suggestedAllocation = hasValidPrice ? price * suggestedUnits : null;
            string? disabledReason = null;

            if (existingHoldingSymbols.Contains(symbol))
            {
                disabledReason = "Already held in your account.";
            }
            else if (!hasValidPrice)
            {
                disabledReason = "No valid live price was returned.";
            }
            else if (suggestedUnits == 0)
            {
                disabledReason = "Price exceeds the available per-stock allocation.";
                _logger.LogWarning(
                    "Skipping stock because its price exceeds the allocated capital. Symbol={Symbol}, Price={Price}, CapitalPerStock={CapitalPerStock}",
                    symbol,
                    price,
                    capitalPerStock);
            }
            else
            {
                options.Add(new StockPurchaseOption(symbol, price, suggestedUnits!.Value, suggestedAllocation!.Value));
            }

            previews.Add(new StockPurchasePreview(symbol, suggestedLtp, suggestedUnits, suggestedAllocation, disabledReason));
        }

        string? reason = options.Count > 0
            ? null
            : string.Join(" ", previews
                .Select(preview => preview.DisabledReason)
                .Where(disabledReason => !string.IsNullOrWhiteSpace(disabledReason))
                .Distinct(StringComparer.Ordinal));

        return (options, previews, reason);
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
