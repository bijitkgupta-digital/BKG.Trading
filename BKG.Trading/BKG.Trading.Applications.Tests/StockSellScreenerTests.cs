using BKG.Trading.Applications.Contracts;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.Rules.Sell;
using BKG.Trading.Domain.Rules.Swing;
using Microsoft.Extensions.Logging.Abstractions;

namespace BKG.Trading.Applications.Tests;

public sealed class StockSellScreenerTests
{
    [Fact]
    public async Task Sell_screener_returns_ranked_position_above_buy_average()
    {
        PositionedStock position = new(
            "TEST",
            10,
            100m,
            112m,
            1,
            "NSE",
            "CNC");
        IReadOnlyList<Candle> candles = CreateCandles(112m);
        FakeBroker broker = new(position);
        FakeMarketDataProvider marketDataProvider = new(candles);
        StockSellScreener screener = new(
            broker,
            marketDataProvider,
            new TechnicalAnalysisBuilder(),
            new SellEligibilityRule(),
            new SellScoringEngine(),
            new TradingSettings { SellPriceTickSize = 0.10m },
            NullLogger<StockSellScreener>.Instance);

        SellScreenerResult result = await screener.GetSellStockListAsync(1.57m);

        Assert.Single(result.RankedPositions);
        Assert.Equal("TEST", result.RankedPositions.Single().Symbol);
        Assert.Equal(101.60m, result.RankedPositions.Single().TargetPrice);
    }

    [Fact]
    public async Task Sell_screener_excludes_active_sell_target()
    {
        PositionedStock position = new("TEST", 10, 100m, 112m, 1, "NSE", "CNC");
        FakeBroker broker = new(position, new ActiveSellTarget("TEST", 120m, "123"));
        StockSellScreener screener = new(
            broker,
            new FakeMarketDataProvider(CreateCandles(112m)),
            new TechnicalAnalysisBuilder(),
            new SellEligibilityRule(),
            new SellScoringEngine(),
            new TradingSettings { SellPriceTickSize = 0.10m },
            NullLogger<StockSellScreener>.Instance);

        SellScreenerResult result = await screener.GetSellStockListAsync(1.57m);

        Assert.Empty(result.RankedPositions);
        Assert.Contains("TEST", result.ExcludedSymbols);
    }

    [Fact]
    public void Sell_eligibility_rejects_zero_quantity()
    {
        PositionedStock position = new("TEST", 0, 100m, 112m, 1, "NSE", "CNC");
        SellPositionAnalysis analysis = new(
            position,
            CreateCandles(112m),
            112m,
            110m,
            108m,
            105m,
            75m,
            2m,
            12m,
            102m);

        bool eligible = new SellEligibilityRule().IsEligible(analysis);

        Assert.False(eligible);
    }

    private static IReadOnlyList<Candle> CreateCandles(decimal finalClose)
    {
        var candles = new List<Candle>(250);
        decimal close = finalClose - 50m;

        for (int index = 0; index < 250; index++)
        {
            close += 0.20m;
            candles.Add(new Candle
            {
                Date = new DateTime(2025, 1, 1).AddDays(index),
                Open = close,
                High = close + 1m,
                Low = close - 1m,
                Close = close,
                Volume = 1000
            });
        }

        candles[^1] = new Candle
        {
            Date = candles[^1].Date,
            Open = finalClose,
            High = finalClose + 1m,
            Low = finalClose - 1m,
            Close = finalClose,
            Volume = 1000
        };
        return candles;
    }

    private sealed class FakeBroker : IBroker
    {
        private readonly PositionedStock _position;
        private readonly IReadOnlyCollection<ActiveSellTarget> _targets;

        public FakeBroker(PositionedStock position, params ActiveSellTarget[] targets)
        {
            _position = position;
            _targets = targets;
        }

        public Task<decimal> GetAvailableMarginAsync() => Task.FromResult(100000m);
        public Task<IEnumerable<string>> GetExistingStockHoldings() => Task.FromResult<IEnumerable<string>>(new[] { _position.Symbol });
        public Task<IEnumerable<string>> GetExistingETFHoldings() => Task.FromResult<IEnumerable<string>>(Array.Empty<string>());
        public Task<IReadOnlyCollection<PositionedStock>> GetPositionedStocksAsync() => Task.FromResult<IReadOnlyCollection<PositionedStock>>(new[] { _position });
        public Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync() => Task.FromResult(_targets);
        public Task PlaceLimitBuyOrderAsync(string symbol, int unitsToBuy, decimal triggerPrice) => Task.CompletedTask;
        public Task PlaceMarketBuyOrderAsync(string symbol, int unitsToBuy) => Task.CompletedTask;
        public Task<string> PlaceSellGttAsync(PositionedStock position, decimal sellLimitPrice) => Task.FromResult("1");
        public Task<string> PlaceMarketSellOrderAsync(PositionedStock position) => Task.FromResult("2");
        public Task<CompletedOrderExecution> PlaceMarketBuyOrderAndWaitForCompletionAsync(string symbol, int unitsToBuy, TimeSpan? timeout = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CompletedOrderExecution> PlaceLimitBuyOrderAndWaitForCompletionAsync(string symbol, int unitsToBuy, decimal triggerPrice, TimeSpan? timeout = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> PlaceSingleSellGttAfterCompletionAsync(string buyOrderId, decimal sellLimitPrice, decimal? triggerPrice = null, TimeSpan? timeout = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeMarketDataProvider : IMarketDataProvider
    {
        private readonly IReadOnlyList<Candle> _candles;

        public FakeMarketDataProvider(IReadOnlyList<Candle> candles)
        {
            _candles = candles;
        }

        public Task<decimal> GetLtpAsync(string symbol) => Task.FromResult(112m);
        public Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols) => Task.FromResult<IDictionary<string, decimal>>(symbols.ToDictionary(symbol => symbol, _ => 112m, StringComparer.OrdinalIgnoreCase));
        public Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300) => Task.FromResult(_candles);
    }
}
