
using BKG.Trading.Adapters.Authentication;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
using KiteConnect;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace BKG.Trading.Adapters;

public sealed class KiteConnectClient : IBroker
{
    private readonly ILogger<KiteConnectClient>? _logger;
    private readonly IBrokerSessionProvider<Kite> _sessionProvider;

    public KiteConnectClient(
        IBrokerSessionProvider<Kite> authentication,
        ILogger<KiteConnectClient>? logger)
    {
        _sessionProvider = authentication
            ?? throw new ArgumentNullException(nameof(authentication));

        _logger = logger;
    }

    private void ValidateAccountID(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        if (!accountId.All(character =>
            char.IsLetterOrDigit(character) || character is '-' or '_'))
        {
            throw new ArgumentException(
                "Account ID can contain only letters, numbers, hyphens, and underscores.",
                nameof(accountId));
        }
    }

    public async Task<decimal> GetAvailableMarginAsync(string accountId)
    {
        ValidateAccountID(accountId);

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

        UserMargin margin = await Task.Run(() => kite.GetMargins("equity"));

        return margin.Net;
    }

    public async Task PlaceMarketBuyOrderAsync(
        string accountId,
        string symbol,
        int unitsToBuy)
    {
        ValidateAccountID(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        if (unitsToBuy <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitsToBuy));

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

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

    public async Task<string> PlaceMarketSellOrderAsync(string accountId, BKG.Trading.Domain.Entities.Position position)
    {
        ValidateAccountID(accountId);
        ArgumentNullException.ThrowIfNull(position);

        if (position.Quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position),
                "Market sell quantity must be greater than zero.");
        }

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

        OrderResponse response = await Task.Run(() => kite.PlaceOrder(
            Exchange: Constants.Exchange.NSE,
            TradingSymbol: position.Symbol.Value,
            TransactionType: Constants.Transaction.Sell,
            Quantity: position.Quantity,
            Product: Constants.Product.CNC,
            OrderType: Constants.OrderType.Market,
            MarketProtection: -1,
            Validity: Constants.Validity.Day,
            Variety: Constants.Variety.Regular));

        _logger?.LogInformation(
            "Placed market sell order. Symbol={Symbol}, Quantity={Quantity}, OrderId={OrderId}",
            position.Symbol.Value,
            position.Quantity,
            response.OrderId);

        return response.OrderId;
    }

    public async Task<string> PlaceSellGttAsync(
        string accountId,
        BKG.Trading.Domain.Entities.Position position,
        decimal sellLimitPrice)
    {
        ValidateAccountID(accountId);
        ArgumentNullException.ThrowIfNull(position);

        if (position.Quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(position));

        if (sellLimitPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(sellLimitPrice));

        if (position.CurrentPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position),
                "Current position price must be greater than zero.");
        }

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

        // Resolve the instrument token internally.
        var instruments = await Task.Run(() => kite.GetInstruments(Constants.Exchange.NSE));

        var instrument = instruments.FirstOrDefault(item =>
            string.Equals(item.TradingSymbol, position.Symbol.Value, StringComparison.OrdinalIgnoreCase));

        // Retrieve the instrument's actual tick size.
        decimal tickSize = Convert.ToDecimal(instrument.TickSize);

        if (tickSize <= 0)
            throw new InvalidOperationException($"Invalid tick size for {position.Symbol.Value}.");

        // Normalize the calculated profit target.
        decimal normalizedSellPrice = PriceTickHelper.RoundUpToTick(sellLimitPrice, tickSize);

        var gttParams = new GTTParams
        {
            Exchange = Constants.Exchange.NSE,
            TradingSymbol = position.Symbol.Value,
            InstrumentToken = instrument.InstrumentToken,
            LastPrice = position.CurrentPrice,
            TriggerType = Constants.GTT.Trigger.Single,
            TriggerPrices = new List<decimal> { normalizedSellPrice },
            Orders = new List<GTTOrderParams>
            {
                new()
                {
                    TransactionType = Constants.Transaction.Sell,
                    Quantity = position.Quantity,
                    Product = Constants.Product.CNC,
                    OrderType = Constants.OrderType.Limit,
                    Price = normalizedSellPrice
                }
            }
        };

        Dictionary<string, object> response =
            await Task.Run(() => kite.PlaceGTT(gttParams));

        if (!TryExtractTriggerId(response, out string triggerId))
        {
            throw new InvalidOperationException(
                "GTT order placed, but trigger_id was not returned in the response.");
        }

        _logger?.LogInformation(
            "Placed sell GTT. Symbol={Symbol}, Quantity={Quantity}, SellLimitPrice={SellLimitPrice}, TriggerId={TriggerId}",
            position.Symbol.Value,
            position.Quantity,
            sellLimitPrice,
            triggerId);

        return triggerId;
    }

    public async Task<IReadOnlyCollection<SellTarget>> GetActiveSellTargetsAsync(string accountId)
    {
        ValidateAccountID(accountId);

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

        var gttsTask = Task.Run(() => kite.GetGTTs());
        var positionsTask = GetPositionsAsync(accountId);

        await Task.WhenAll(gttsTask, positionsTask);

        var positions = positionsTask.Result.ToDictionary(
            position => position.Symbol.Value,
            StringComparer.OrdinalIgnoreCase);

        var activeTargets = gttsTask.Result
            .Where(gtt => string.Equals(
                gtt.Status,
                "active",
                StringComparison.OrdinalIgnoreCase))
            .Where(gtt => gtt.Orders.Any(order =>
                string.Equals(
                    order.TransactionType,
                    Constants.Transaction.Sell,
                    StringComparison.OrdinalIgnoreCase)))
            .Where(gtt => gtt.Condition.HasValue
                && !string.IsNullOrWhiteSpace(
                    gtt.Condition.Value.TradingSymbol))
            .Select(gtt => new
            {
                Symbol = gtt.Condition!.Value.TradingSymbol,
                SellPrice = gtt.Orders.First(order =>
                    string.Equals(
                        order.TransactionType,
                        Constants.Transaction.Sell,
                        StringComparison.OrdinalIgnoreCase)).Price
            })
            .GroupBy(
                target => target.Symbol,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(target => target.SellPrice)
                .First());

        var result = new List<SellTarget>();

        foreach (var target in activeTargets)
        {
            if (positions.TryGetValue(target.Symbol, out var position))
            {
                result.Add(new SellTarget(position, target.SellPrice));
            }
        }

        return result;
    }

    private static bool TryExtractTriggerId(
        IDictionary<string, object> response,
        out string triggerId)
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

    private static bool TryExtractTriggerIdValue(
        IDictionary<string, object> dictionary,
        out string triggerId)
    {
        triggerId = string.Empty;

        if (!dictionary.TryGetValue("trigger_id", out object? triggerIdValue)
            || triggerIdValue is null)
        {
            return false;
        }

        triggerId = Convert.ToString(
            triggerIdValue,
            CultureInfo.InvariantCulture) ?? string.Empty;

        return !string.IsNullOrWhiteSpace(triggerId);
    }

    public Task PlaceLimitBuyOrderAsync(
        string accountId,
        string symbol,
        int unitsToBuy,
        decimal triggerPrice)
    {
        ValidateAccountID(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        if (unitsToBuy <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitsToBuy));

        if (triggerPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(triggerPrice));

        throw new NotImplementedException();
    }

    public async Task<Portfolio> GetPortfolioAsync(string accountId)
    {
        ValidateAccountID(accountId);

        var kite = await _sessionProvider.GetActiveSessionAsync(accountId);

        // ==========================================
        // 1. RETRIEVE BROKER DATA
        // ==========================================

        var holdingsTask = Task.Run(() => kite.GetHoldings());

        var positionsTask = Task.Run(() => kite.GetPositions());

        var marginsTask = Task.Run(() =>
            kite.GetMargins(Constants.Margin.Equity));

        await Task.WhenAll(
            holdingsTask,
            positionsTask,
            marginsTask);


        // ==========================================
        // 2. MAP EXISTING HOLDINGS
        // ==========================================

        var holdingLots = holdingsTask.Result

            // Exclude holdings with no remaining quantity.
            .Where(h =>
                !string.IsNullOrWhiteSpace(h.TradingSymbol)
                && h.Quantity + h.T1Quantity > 0)

            .Select(h =>
                new BKG.Trading.Domain.Entities.Position(
                    new StockSymbol(h.TradingSymbol),
                    checked((int)(h.Quantity + h.T1Quantity)),
                    h.AveragePrice,
                    h.LastPrice));


        // ==========================================
        // 3. MAP OPEN NET POSITIONS
        // ==========================================

        var openNetLots = positionsTask.Result.Net

            // Only include positive open positions.
            // Negative CNC quantities may represent
            // holdings sold during the trading day.
            .Where(p =>
                !string.IsNullOrWhiteSpace(p.TradingSymbol)
                && p.Quantity > 0)

            .Select(p =>
                new BKG.Trading.Domain.Entities.Position(
                    new StockSymbol(p.TradingSymbol),
                    checked((int)p.Quantity),
                    p.AveragePrice,
                    p.LastPrice));


        // ==========================================
        // 4. MERGE HOLDINGS AND OPEN POSITIONS
        // ==========================================

        var domainPositions = holdingLots

            .Concat(openNetLots)

            .GroupBy(
                lot => lot.Symbol.Value,
                StringComparer.OrdinalIgnoreCase)

            .Select(MergeLots)

            .Where(position => position.Quantity > 0);


        // ==========================================
        // 5. AVAILABLE CASH
        // ==========================================

        UserMargin equityMargins = marginsTask.Result;

        var portfolio = new Portfolio(equityMargins.Net);


        // ==========================================
        // 6. POPULATE PORTFOLIO
        // ==========================================

        portfolio.ReplacePositions(domainPositions);

        return portfolio;
    }

    private static BKG.Trading.Domain.Entities.Position MergeLots(IGrouping<string, BKG.Trading.Domain.Entities.Position> group)
    {
        decimal totalQuantity = group.Sum(lot => lot.Quantity);

        decimal weightedAveragePrice =
            group.Sum(lot => lot.AveragePrice * lot.Quantity)
            / totalQuantity;

        decimal latestPrice = group.Last().CurrentPrice;

        return new BKG.Trading.Domain.Entities.Position(
            new StockSymbol(group.Key),
            (int)totalQuantity,
            Math.Max(0m, weightedAveragePrice),
            Math.Max(0m, latestPrice));
    }

    public async Task<IReadOnlyCollection<BKG.Trading.Domain.Entities.Position>> GetPositionsAsync(string accountId)
        => (await GetPortfolioAsync(accountId)).Positions;
}
