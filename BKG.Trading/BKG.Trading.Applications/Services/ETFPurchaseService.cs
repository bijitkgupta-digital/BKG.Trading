using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.StockSwing;

public sealed class ETFPurchaseService : IETFPurchaseService
{
    private readonly ITradingRepository _repository;
    private readonly ILTPProvider _ltpProvider;
    private readonly IBroker _broker;
    private readonly ILogger<ETFPurchaseService> _logger;
    private readonly TradingSettings _settings;

    public ETFPurchaseService(
        ITradingRepository repository,
        ILTPProvider ltpProvider,
        IBroker broker,
        ILogger<ETFPurchaseService> logger,
        TradingSettings settings)
    {
        _repository = repository;
        _ltpProvider = ltpProvider;
        _broker = broker;
        _logger = logger;
        _settings = settings;
    }

    public async Task<ETFPurchaseResult> ExecuteAsync()
    {
        var purchases = new List<ETFPurchaseRecord>();

        _logger.LogInformation("ETF averaging execution started.");

        decimal availableMargin = await _broker.GetAvailableMarginAsync();

        _logger.LogInformation("Step=MarginCheck AvailableMargin={AvailableMargin}", availableMargin);

        if (availableMargin <= _settings.MinimumEtfMargin)
        {
            _logger.LogWarning(
                "ETF averaging skipped due to insufficient margin. AvailableMargin={AvailableMargin}, MinimumRequired={MinimumRequired}",
                availableMargin,
                _settings.MinimumEtfMargin);
            return CreateResult(purchases);
        }

        var watchlist = (await _repository.GetETFWatchlistAsync()).ToList();
        _logger.LogInformation("Step=WatchlistLoad WatchlistCount={WatchlistCount}", watchlist.Count);

        var prices = await _ltpProvider.FetchLTPAsync(watchlist.Select(x => x.Symbol));
        _logger.LogInformation("Step=LtpFetch PriceCount={PriceCount}", prices.Count);

        foreach (var etf in watchlist)
        {
            if (!prices.TryGetValue(etf.Symbol, out decimal ltp))
                continue;

            if (ltp > etf.RecentPeakPrice)
            {
                _logger.LogInformation("Updating ETF peak price. Symbol={Symbol}, PreviousPeak={PreviousPeak}, NewPeak={NewPeak}", etf.Symbol, etf.RecentPeakPrice, ltp);
                await _repository.UpdateRecentPeakPriceAsync(etf.Symbol, ltp);

                continue;
            }

            int unitsToBuy = CalculateUnitsToPurchase(ltp, etf.RecentPeakPrice);

            if (unitsToBuy <= 0)
                continue;

            _logger.LogInformation(
                "Placing ETF {OrderType} buy order. Symbol={Symbol}, Units={Units}, Ltp={Ltp}",
                _settings.BuyOrderType,
                etf.Symbol,
                unitsToBuy,
                ltp);

            if (string.Equals(_settings.BuyOrderType, "Market", StringComparison.OrdinalIgnoreCase))
            {
                await _broker.PlaceMarketBuyOrderAsync(etf.Symbol, unitsToBuy);
            }
            else
            {
                await _broker.PlaceLimitBuyOrderAsync(etf.Symbol, unitsToBuy, ltp);
            }

            purchases.Add(new ETFPurchaseRecord
            {
                Symbol = etf.Symbol,
                Ltp = ltp,
                UnitsPurchased = unitsToBuy
            });
        }

        _logger.LogInformation("ETF averaging execution completed. Purchases={PurchaseCount}", purchases.Count);

        return CreateResult(purchases);
    }

    private static int CalculateUnitsToPurchase(decimal ltp, decimal? recentPeakPrice)
    {
        if (!recentPeakPrice.HasValue || recentPeakPrice.Value <= 0)
        {
            return 1;
        }

        decimal dropPercentage = ((recentPeakPrice.Value - ltp) / recentPeakPrice.Value) * 100m;

        int integerDropPercentage = (int)dropPercentage;

        return (int)Math.Pow(2, integerDropPercentage);
    }

    private static ETFPurchaseResult CreateResult(IReadOnlyCollection<ETFPurchaseRecord> purchases)
    {
        return new ETFPurchaseResult
        {
            ExecutedAt = DateTime.UtcNow,
            Purchases = purchases
        };
    }
}