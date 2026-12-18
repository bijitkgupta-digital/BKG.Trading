using BKG.Trading.Adapters.Authentication;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using KiteConnect;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace BKG.Trading.Adapters;

public sealed class KiteConnectClient : IBroker
{
    private readonly string _accountId;
    private readonly TradingSettings _settings;
    private readonly HashSet<string> _etfSymbols;
    private readonly ILogger<KiteConnectClient>? _logger;
    private readonly IBrokerSessionProvider<Kite> _sessionProvider;

    private KiteConnectClient(string accountId, IEnumerable<string> etfSymbols, TradingSettings settings, IBrokerSessionProvider<Kite> authentication, ILogger<KiteConnectClient>? logger)
    {
        _accountId = accountId;
        _etfSymbols = etfSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _settings = settings;
        _sessionProvider = authentication ?? throw new ArgumentNullException(nameof(authentication));
        _logger = logger;
    }

    public static Task<KiteConnectClient> CreateAsync(string accountId, IEnumerable<string> etfSymbols, TradingSettings settings, IBrokerSessionProvider<Kite> authentication, ILogger<KiteConnectClient>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(etfSymbols);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(authentication);

        if (!accountId.All(character => char.IsLetterOrDigit(character) || character is '-' or '_'))
            throw new ArgumentException("Account ID can contain only letters, numbers, hyphens, and underscores.", nameof(accountId));

        var client = new KiteConnectClient(accountId, etfSymbols, settings, authentication, logger);

        return Task.FromResult(client);
    }

    private Task<Kite> GetKiteAsync()
    {
        return _sessionProvider.GetActiveSessionAsync(_accountId);
    }

    public async Task<decimal> GetAvailableMarginAsync()
    {
        var kite = await _sessionProvider.GetActiveSessionAsync(_accountId);

        UserMargin margin = await Task.Run(() => kite.GetMargins("equity"));

        return margin.Net;
    }

    public async Task PlaceMarketBuyOrderAsync(string symbol, int unitsToBuy)
    {
        if (unitsToBuy <= 0)
            return;

        var kite = await _sessionProvider.GetActiveSessionAsync(_accountId);

        await Task.Run(() => kite.PlaceOrder(
            Exchange: Constants.Exchange.NSE,
            TradingSymbol: symbol,
            TransactionType: Constants.Transaction.Buy,
            Quantity: unitsToBuy,
            Product: Constants.Product.CNC,
            OrderType: Constants.OrderType.Market,
            MarketProtection: -1,
            Validity: Constants.Validity.Day,
            Variety: Constants.Variety.Regular));
    }

    public async Task<string> PlaceMarketSellOrderAsync(PositionedStock position)
    {
        ArgumentNullException.ThrowIfNull(position);

        if (position.Quantity <= 0 || decimal.Truncate(position.Quantity) != position.Quantity || position.Quantity > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(position), "Market sell quantity must be a positive whole number within the broker's supported range.");

        var kite = await _sessionProvider.GetActiveSessionAsync(_accountId);

        OrderResponse response = await Task.Run(() => kite.PlaceOrder(
            Exchange: Constants.Exchange.NSE,
            TradingSymbol: position.Symbol,
            TransactionType: Constants.Transaction.Sell,
            Quantity: decimal.ToInt32(position.Quantity),
            Product: string.IsNullOrWhiteSpace(position.Product)
                ? Constants.Product.CNC
                : position.Product,
            OrderType: Constants.OrderType.Market,
            MarketProtection: -1,
            Validity: Constants.Validity.Day,
            Variety: Constants.Variety.Regular));

        _logger?.LogInformation("Placed market sell order. Symbol={Symbol}, Quantity={Quantity}, OrderId={OrderId}", position.Symbol, position.Quantity, response.OrderId);

        return response.OrderId;
    }

    public async Task<string> PlaceSellGttAsync(PositionedStock position, decimal sellLimitPrice)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(position), "Position quantity should be greater than zero.");
        if (sellLimitPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(sellLimitPrice), "Sell price should be greater than zero.");
        if (position.LastPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(position), "Current position price should be greater than zero.");

        var gttParams = new GTTParams
        {
            Exchange = position.Exchange,
            TradingSymbol = position.Symbol,
            InstrumentToken = position.InstrumentToken,
            LastPrice = position.LastPrice,
            TriggerType = Constants.GTT.Trigger.Single,
            TriggerPrices = new List<decimal> { sellLimitPrice },
            Orders = new List<GTTOrderParams>
            {
                new()
                {
                    TransactionType = Constants.Transaction.Sell,
                    Quantity = position.Quantity,
                    Product = string.IsNullOrWhiteSpace(position.Product)
                        ? Constants.Product.CNC
                        : position.Product,
                    OrderType = Constants.OrderType.Limit,
                    Price = sellLimitPrice
                }
            }
        };

        var kite = await _sessionProvider.GetActiveSessionAsync(_accountId);

        Dictionary<string, object> response = await Task.Run(() => kite.PlaceGTT(gttParams));
        if (!TryExtractTriggerId(response, out string triggerId))
            throw new InvalidOperationException("GTT order placed, but trigger_id was not returned in the response.");

        _logger?.LogInformation(
            "Placed sell GTT for positioned stock. Symbol={Symbol}, Quantity={Quantity}, SellLimitPrice={SellLimitPrice}, TriggerId={TriggerId}",
            position.Symbol,
            position.Quantity,
            sellLimitPrice,
            triggerId);

        return triggerId;
    }

    private static bool TryExtractTriggerId(IDictionary<string, object> response, out string triggerId)
    {
        triggerId = string.Empty;

        if (TryExtractTriggerIdValue(response, out triggerId))
            return true;

        if (response.TryGetValue("data", out object? dataObject)
            && dataObject is IDictionary<string, object> dataDictionary
            && TryExtractTriggerIdValue(dataDictionary, out triggerId))
        {
            return true;
        }

        return false;
    }

    private static bool TryExtractTriggerIdValue(IDictionary<string, object> dictionary, out string triggerId)
    {
        triggerId = string.Empty;

        if (!dictionary.TryGetValue("trigger_id", out object? triggerIdValue) || triggerIdValue is null)
            return false;

        triggerId = Convert.ToString(triggerIdValue, CultureInfo.InvariantCulture) ?? string.Empty;

        return !string.IsNullOrWhiteSpace(triggerId);
    }

    public async Task<IEnumerable<string>> GetExistingStockHoldings()
    {
        var _kite = await _sessionProvider.GetActiveSessionAsync(_accountId);
        var holdings = await Task.Run(() => _kite.GetHoldings());
        var positions = await Task.Run(() => _kite.GetPositions());

        return holdings
            .Select(h => h.TradingSymbol)
            .Concat(
                positions.Net
                    .Where(p => p.Quantity > 0)
                    .Select(p => p.TradingSymbol))
            .Where(symbol => !string.IsNullOrWhiteSpace(symbol))
            .Where(symbol => !_etfSymbols.Contains(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IEnumerable<string>> GetExistingETFHoldings()
    {
        var _kite = await _sessionProvider.GetActiveSessionAsync(_accountId);
        var holdings = await Task.Run(() => _kite.GetHoldings());

        return holdings
            .Select(holding => holding.TradingSymbol)
            .Where(symbol => !string.IsNullOrWhiteSpace(symbol))
            .Where(symbol => _etfSymbols.Contains(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IReadOnlyCollection<PositionedStock>> GetPositionedStocksAsync()
    {
        var _kite = await _sessionProvider.GetActiveSessionAsync(_accountId);
        var holdingsTask = Task.Run(() => _kite.GetHoldings());
        var positionsTask = Task.Run(() => _kite.GetPositions());
        await Task.WhenAll(holdingsTask, positionsTask);

        var positionsBySymbol = new Dictionary<string, PositionedStock>(StringComparer.OrdinalIgnoreCase);
        foreach (Holding holding in await holdingsTask)
        {
            if (string.IsNullOrWhiteSpace(holding.TradingSymbol))
            {
                continue;
            }

            decimal holdingQuantity = holding.Quantity + holding.T1Quantity;
            positionsBySymbol[holding.TradingSymbol] = new PositionedStock(
                holding.TradingSymbol,
                holdingQuantity,
                holding.AveragePrice,
                holding.LastPrice,
                holding.InstrumentToken,
                holding.Exchange,
                holding.Product);
        }

        foreach (Position dayPosition in (await positionsTask).Day.Where(position =>
            string.Equals(position.Product, Constants.Product.CNC, StringComparison.OrdinalIgnoreCase)
            && position.Quantity != 0
            && !string.IsNullOrWhiteSpace(position.TradingSymbol)))
        {
            if (positionsBySymbol.TryGetValue(dayPosition.TradingSymbol, out PositionedStock? holdingPosition))
            {
                decimal combinedQuantity = holdingPosition.Quantity + dayPosition.Quantity;
                decimal averagePrice = holdingPosition.AveragePrice;

                if (dayPosition.Quantity > 0)
                {
                    decimal existingQuantity = Math.Max(0, holdingPosition.Quantity);
                    averagePrice = combinedQuantity > 0
                        ? ((holdingPosition.AveragePrice * existingQuantity) + (dayPosition.AveragePrice * dayPosition.Quantity)) / combinedQuantity
                        : dayPosition.AveragePrice;
                }

                positionsBySymbol[dayPosition.TradingSymbol] = holdingPosition with
                {
                    Quantity = combinedQuantity,
                    AveragePrice = averagePrice,
                    LastPrice = dayPosition.LastPrice,
                    Product = dayPosition.Product
                };
            }
            else
            {
                positionsBySymbol[dayPosition.TradingSymbol] = new PositionedStock(
                    dayPosition.TradingSymbol,
                    dayPosition.Quantity,
                    dayPosition.AveragePrice,
                    dayPosition.LastPrice,
                    dayPosition.InstrumentToken,
                    dayPosition.Exchange,
                    dayPosition.Product);
            }
        }

        return positionsBySymbol.Values
            .Where(position => position.Quantity > 0)
            .ToArray();
    }

    public async Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync()
    {
        var _kite = await _sessionProvider.GetActiveSessionAsync(_accountId);
        var gtts = await Task.Run(() => _kite.GetGTTs());

        return gtts
            .Where(gtt => string.Equals(gtt.Status, "active", StringComparison.OrdinalIgnoreCase))
            .Where(gtt => gtt.Orders.Any(order =>
                string.Equals(order.TransactionType, Constants.Transaction.Sell, StringComparison.OrdinalIgnoreCase)))
            .Where(gtt => gtt.Condition.HasValue
                && !string.IsNullOrWhiteSpace(gtt.Condition.Value.TradingSymbol))
            .Select(gtt => new ActiveSellTarget(
                gtt.Condition!.Value.TradingSymbol,
                gtt.Orders.First(order =>
                    string.Equals(order.TransactionType, Constants.Transaction.Sell, StringComparison.OrdinalIgnoreCase)).Price,
                gtt.Id.ToString(CultureInfo.InvariantCulture)))
            .GroupBy(target => target.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(target => target.SellPrice).First())
            .ToArray();
    }

    public Task PlaceLimitBuyOrderAsync(string symbol, int unitsToBuy, decimal triggerPrice)
    {
        throw new NotImplementedException();
    }
}