using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using KiteConnect;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace BKG.Trading.Adapters;

public sealed class KiteConnectClient : IBroker
{
    private readonly string _accountId;
    private readonly string _tokenFilePrefix;
    private readonly string _tokenFilePath;
    private readonly HashSet<string> _etfSymbols;
    private readonly Kite _kite;
    private readonly TradingSettings _settings;
    private readonly string _apiKey;
    private readonly string _apiSecret;
    private readonly ILogger<KiteConnectClient>? _logger;
    private readonly Func<string, string?> _promptForInput;

    private KiteConnectClient(
        string accountId,
        string apiKey,
        string apiSecret,
        IEnumerable<string> etfSymbols,
        TradingSettings settings,
        Func<string, string?> promptForInput,
        ILogger<KiteConnectClient>? logger,
        string tokenFilePrefix)
    {
        _accountId = accountId;
        _tokenFilePrefix = tokenFilePrefix;
        _tokenFilePath = GetTokenFilePath(tokenFilePrefix, settings.GetBrokerTokenCacheDirectory());
        _etfSymbols = etfSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _apiKey = apiKey;
        _apiSecret = apiSecret;
        _settings = settings;
        _promptForInput = promptForInput;
        _logger = logger;

        _kite = new Kite(apiKey, Debug: settings.KiteDebug);
        try
        {
            _kite.SetSessionExpiryHook(OnTokenExpired);
        }
        catch (InvalidOperationException)
        {
            _logger?.LogWarning("Kite session hook setup encountered an invalid operation. Reinitializing session. Account={AccountId}", _accountId);
            CreateAsync(_accountId, _apiKey, _apiSecret, _etfSymbols, _settings, _promptForInput, _logger, _tokenFilePrefix).GetAwaiter().GetResult();
        }
    }

    public static void ClearCachedAccessToken(string tokenFilePrefix, string? tokenCacheDirectory = null)
    {
        string cacheDirectory = tokenCacheDirectory ?? AppContext.BaseDirectory;
        _ = GetTokenFilePath(tokenFilePrefix, cacheDirectory);
        foreach (string tokenFilePath in Directory.EnumerateFiles(
            cacheDirectory,
            $"{tokenFilePrefix}_????????_kitetoken.txt"))
        {
            File.Delete(tokenFilePath);
        }
    }

    private static string GetTokenFilePath(string tokenFilePrefix, string tokenCacheDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenFilePrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenCacheDirectory);
        if (!tokenFilePrefix.All(character => char.IsLetterOrDigit(character) || character is '-' or '_'))
        {
            throw new ArgumentException("Token file prefix can contain only letters, numbers, hyphens, and underscores.", nameof(tokenFilePrefix));
        }

        Directory.CreateDirectory(tokenCacheDirectory);
        string fileDate = DateTime.Today.ToString("ddMMyyyy", CultureInfo.InvariantCulture);
        return Path.Combine(tokenCacheDirectory, $"{tokenFilePrefix}_{fileDate}_kitetoken.txt");
    }

    public static async Task<KiteConnectClient> CreateAsync(
        string accountId,
        string apiKey,
        string apiSecret,
        IEnumerable<string> etfSymbols,
        TradingSettings settings,
        Func<string, string?> promptForInput,
        ILogger<KiteConnectClient>? logger = null,
        string? tokenFilePrefix = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(etfSymbols);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(promptForInput);
        if (!accountId.All(character => char.IsLetterOrDigit(character) || character is '-' or '_'))
        {
            throw new ArgumentException("Account ID can contain only letters, numbers, hyphens, and underscores.", nameof(accountId));
        }

        string effectiveTokenFilePrefix = string.IsNullOrWhiteSpace(tokenFilePrefix) ? accountId : tokenFilePrefix;
        var client = new KiteConnectClient(accountId, apiKey, apiSecret, etfSymbols, settings, promptForInput, logger, effectiveTokenFilePrefix);

        await client.InitializeSessionAsync();

        client._logger?.LogInformation("Kite client initialized successfully.");

        return client;
    }

    private async Task InitializeSessionAsync()
    {
        string accessToken = await GetAccessTokenAsync();

        _kite.SetAccessToken(accessToken);
    }

    private async Task<string> GetAccessTokenAsync()
    {
        if (File.Exists(_tokenFilePath))
        {
            if (File.GetLastWriteTime(_tokenFilePath).Date == DateTime.Today)
            {
                string cachedToken = await File.ReadAllTextAsync(_tokenFilePath);
                if (!string.IsNullOrWhiteSpace(cachedToken))
                {
                    _logger?.LogInformation("Using cached Kite access token from token file.");
                    return cachedToken.Trim();
                }
            }
        }

        _logger?.LogInformation("Kite access token unavailable for today. Interactive login required.");
        string requestToken = _promptForInput(
            $"{Environment.NewLine}Open the URL below in a browser:{Environment.NewLine}{_kite.GetLoginURL()}{Environment.NewLine}{Environment.NewLine}Paste request_token: ")?.Trim()
            ?? throw new InvalidOperationException(
                "request_token cannot be empty.");

        User user = await Task.Run(
            () => _kite.GenerateSession(
                requestToken,
                _apiSecret));

        string accessToken = user.AccessToken;

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException(
                "Failed to generate Kite access token.");
        }

        await File.WriteAllTextAsync(_tokenFilePath, accessToken);

        _logger?.LogInformation("Kite access token generated and stored successfully.");

        return accessToken;
    }

    public async Task<decimal> GetAvailableMarginAsync()
    {
        UserMargin margin = await Task.Run(() => _kite.GetMargins("equity"));
        return margin.Net;
    }

    public async Task PlaceLimitBuyOrderAsync(string symbol, int unitsToBuy, decimal triggerPrice)
    {
        if (unitsToBuy <= 0)
            return;

        await Task.Run(() =>
            _kite.PlaceOrder(
                Exchange: Constants.Exchange.NSE,
                TradingSymbol: symbol,
                TransactionType: Constants.Transaction.Buy,
                Quantity: unitsToBuy,
                TriggerPrice: triggerPrice,
                Price: CalculateLimitOrderPrice(triggerPrice),
                Product: Constants.Product.CNC,
                OrderType: Constants.OrderType.Limit,
                Variety: Constants.Variety.Regular));


    }

    private void OnTokenExpired()
    {
        if (File.Exists(_tokenFilePath))
        {
            File.Delete(_tokenFilePath);
        }

        _logger?.LogWarning("Kite session expired. Deleted local token cache.");
        throw new InvalidOperationException("Kite session expired. Login again.");
    }

    public async Task PlaceMarketBuyOrderAsync(string symbol, int unitsToBuy)
    {
        if (unitsToBuy <= 0)
            return;

        await Task.Run(() =>
            _kite.PlaceOrder(
                Exchange: Constants.Exchange.NSE,
                TradingSymbol: symbol,
                TransactionType: Constants.Transaction.Buy,
                Quantity: unitsToBuy,
                Product: Constants.Product.CNC,
                OrderType: Constants.OrderType.Market,
                MarketProtection: -1,
                Validity: Constants.Validity.Day,
                //Variety: Constants.Variety.AMO
                Variety: Constants.Variety.Regular
            ));
    }

    public async Task<string> PlaceMarketSellOrderAsync(PositionedStock position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Quantity <= 0 || decimal.Truncate(position.Quantity) != position.Quantity || position.Quantity > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Market sell quantity must be a positive whole number within the broker's supported range.");
        }

        OrderResponse orderResponse = await Task.Run(() =>
            _kite.PlaceOrder(
                Exchange: Constants.Exchange.NSE,
                TradingSymbol: position.Symbol,
                TransactionType: Constants.Transaction.Sell,
                Quantity: decimal.ToInt32(position.Quantity),
                Product: string.IsNullOrWhiteSpace(position.Product) ? Constants.Product.CNC : position.Product,
                OrderType: Constants.OrderType.Market,
                MarketProtection: -1,
                Validity: Constants.Validity.Day,
                Variety: Constants.Variety.Regular));

        _logger?.LogInformation(
            "Placed market sell order. Symbol={Symbol}, Quantity={Quantity}, OrderId={OrderId}",
            position.Symbol,
            position.Quantity,
            orderResponse.OrderId);

        return orderResponse.OrderId;
    }

    public async Task<CompletedOrderExecution> PlaceMarketBuyOrderAndWaitForCompletionAsync(
        string symbol,
        int unitsToBuy,
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        if (unitsToBuy <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitsToBuy), "Quantity should be greater than zero.");

        OrderResponse orderResponse = await Task.Run(() =>
            _kite.PlaceOrder(
                Exchange: Constants.Exchange.NSE,
                TradingSymbol: symbol,
                TransactionType: Constants.Transaction.Buy,
                Quantity: unitsToBuy,
                Product: Constants.Product.CNC,
                OrderType: Constants.OrderType.Market,
                MarketProtection: -1,
                Validity: Constants.Validity.Day,
                Variety: Constants.Variety.Regular
            ), cancellationToken);

        _logger?.LogInformation("Placed market buy order. Symbol={Symbol}, Quantity={Quantity}, OrderId={OrderId}", symbol, unitsToBuy, orderResponse.OrderId);

        Order completedOrder = await WaitForOrderCompletionAsync(
            orderResponse.OrderId,
            timeout,
            pollInterval,
            cancellationToken);

        return MapCompletedOrder(completedOrder);
    }

    public async Task<CompletedOrderExecution> PlaceLimitBuyOrderAndWaitForCompletionAsync(
        string symbol,
        int unitsToBuy,
        decimal triggerPrice,
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        if (unitsToBuy <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitsToBuy), "Quantity should be greater than zero.");

        OrderResponse orderResponse = await Task.Run(() =>
            _kite.PlaceOrder(
                Exchange: Constants.Exchange.NSE,
                TradingSymbol: symbol,
                TransactionType: Constants.Transaction.Buy,
                Quantity: unitsToBuy,
                TriggerPrice: triggerPrice,
                Price: CalculateLimitOrderPrice(triggerPrice),
                Product: Constants.Product.CNC,
                OrderType: Constants.OrderType.Limit,
                Variety: Constants.Variety.Regular), cancellationToken);

        _logger?.LogInformation("Placed limit buy order. Symbol={Symbol}, Quantity={Quantity}, TriggerPrice={TriggerPrice}, OrderId={OrderId}", symbol, unitsToBuy, triggerPrice, orderResponse.OrderId);

        Order completedOrder = await WaitForOrderCompletionAsync(
            orderResponse.OrderId,
            timeout,
            pollInterval,
            cancellationToken);

        return MapCompletedOrder(completedOrder);
    }

    public async Task<string> PlaceSingleSellGttAfterCompletionAsync(
        string buyOrderId,
        decimal sellLimitPrice,
        decimal? triggerPrice = null,
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(buyOrderId))
            throw new ArgumentException("OrderId is required.", nameof(buyOrderId));

        if (sellLimitPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(sellLimitPrice), "Sell price should be greater than zero.");

        Order completedOrder = await WaitForOrderCompletionAsync(
            buyOrderId,
            timeout,
            pollInterval,
            cancellationToken);

        decimal completedQuantity = completedOrder.FilledQuantity;
        if (completedQuantity <= 0)
            throw new InvalidOperationException($"Completed order '{buyOrderId}' has zero filled quantity.");

        decimal effectiveTriggerPrice = triggerPrice.GetValueOrDefault(sellLimitPrice);

        var gttParams = new GTTParams
        {
            Exchange = completedOrder.Exchange,
            TradingSymbol = completedOrder.Tradingsymbol,
            InstrumentToken = completedOrder.InstrumentToken,
            LastPrice = completedOrder.AveragePrice > 0 ? completedOrder.AveragePrice : sellLimitPrice,
            TriggerType = Constants.GTT.Trigger.Single,
            TriggerPrices = new List<decimal> { effectiveTriggerPrice },
            Orders = new List<GTTOrderParams>
            {
                new()
                {
                    TransactionType = Constants.Transaction.Sell,
                    Quantity = completedQuantity,
                    Product = string.IsNullOrWhiteSpace(completedOrder.Product)
                        ? Constants.Product.CNC
                        : completedOrder.Product,
                    OrderType = Constants.OrderType.Limit,
                    Price = sellLimitPrice
                }
            }
        };

        Dictionary<string, object> response = await Task.Run(
            () => _kite.PlaceGTT(gttParams),
            cancellationToken);

        if (!TryExtractTriggerId(response, out string triggerId))
        {
            throw new InvalidOperationException("GTT order placed, but trigger_id was not returned in the response.");
        }

        _logger?.LogInformation("Placed single sell GTT. BuyOrderId={BuyOrderId}, TriggerId={TriggerId}, SellLimitPrice={SellLimitPrice}", buyOrderId, triggerId, sellLimitPrice);

        return triggerId;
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

        Dictionary<string, object> response = await Task.Run(() => _kite.PlaceGTT(gttParams));
        if (!TryExtractTriggerId(response, out string triggerId))
        {
            throw new InvalidOperationException("GTT order placed, but trigger_id was not returned in the response.");
        }

        _logger?.LogInformation(
            "Placed sell GTT for positioned stock. Symbol={Symbol}, Quantity={Quantity}, SellLimitPrice={SellLimitPrice}, TriggerId={TriggerId}",
            position.Symbol,
            position.Quantity,
            sellLimitPrice,
            triggerId);

        return triggerId;
    }

    private async Task<Order> WaitForOrderCompletionAsync(
        string orderId,
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            throw new ArgumentException("OrderId cannot be empty.", nameof(orderId));

        TimeSpan effectiveTimeout = timeout ?? TimeSpan.FromSeconds(_settings.OrderCompletionTimeoutSeconds);
        TimeSpan effectivePollInterval = pollInterval ?? TimeSpan.FromSeconds(_settings.OrderStatusPollIntervalSeconds);
        DateTime deadlineUtc = DateTime.UtcNow.Add(effectiveTimeout);

        Order? latestOrder = null;

        while (DateTime.UtcNow <= deadlineUtc)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<Order> orderHistory = await Task.Run(() => _kite.GetOrderHistory(orderId), cancellationToken);

            if (orderHistory.Count > 0)
            {
                Order currentOrder = orderHistory
                    .OrderByDescending(x => x.ExchangeTimestamp ?? x.OrderTimestamp ?? DateTime.MinValue)
                    .First();

                latestOrder = currentOrder;

                _logger?.LogDebug("Order status poll. OrderId={OrderId}, Status={Status}, FilledQuantity={FilledQuantity}, AveragePrice={AveragePrice}", orderId, currentOrder.Status, currentOrder.FilledQuantity, currentOrder.AveragePrice);

                if (string.Equals(currentOrder.Status, Constants.OrderStatus.Complete, StringComparison.OrdinalIgnoreCase))
                {
                    _logger?.LogInformation("Order completed. OrderId={OrderId}, FilledQuantity={FilledQuantity}, AveragePrice={AveragePrice}", orderId, currentOrder.FilledQuantity, currentOrder.AveragePrice);
                    return currentOrder;
                }

                if (string.Equals(currentOrder.Status, Constants.OrderStatus.Cancelled, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(currentOrder.Status, Constants.OrderStatus.Rejected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Order '{orderId}' ended with status '{currentOrder.Status}'. Message: {currentOrder.StatusMessage}");
                }
            }

            await Task.Delay(effectivePollInterval, cancellationToken);
        }

        string latestStatus = latestOrder?.Status ?? "UNKNOWN";
        _logger?.LogWarning("Order completion timeout. OrderId={OrderId}, TimeoutSeconds={TimeoutSeconds}, LatestStatus={LatestStatus}", orderId, effectiveTimeout.TotalSeconds, latestStatus);
        throw new TimeoutException(
            $"Order '{orderId}' was not completed within {effectiveTimeout.TotalSeconds:N0} seconds. Latest status: {latestStatus}.");
    }

    private decimal CalculateLimitOrderPrice(decimal triggerPrice)
    {
        return Math.Ceiling(
            (triggerPrice * _settings.LimitOrderPriceBufferMultiplier) / _settings.LimitOrderTickSize)
            * _settings.LimitOrderTickSize;
    }

    private static CompletedOrderExecution MapCompletedOrder(Order completedOrder)
    {
        return new CompletedOrderExecution(
            completedOrder.OrderId,
            completedOrder.Tradingsymbol,
            completedOrder.AveragePrice,
            completedOrder.FilledQuantity,
            completedOrder.Product);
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

}