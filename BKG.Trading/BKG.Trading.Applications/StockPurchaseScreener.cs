using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.Rules.Swing;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications;

public sealed class StockPurchaseScreener : IPurchaseScreener
{
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly ISwingEligibilityRule _eligibilityRule;
    private readonly ISwingScoringEngine _scoringEngine;
    private readonly TechnicalAnalysisBuilder _analysisBuilder;
    private readonly TradingSettings _settings;
    private readonly ILogger<StockPurchaseScreener> _logger;

    public StockPurchaseScreener(
        IMarketDataProvider marketDataProvider,
        ISwingEligibilityRule eligibilityRule,
        ISwingScoringEngine scoringEngine,
        TechnicalAnalysisBuilder analysisBuilder,
        TradingSettings settings,
        ILogger<StockPurchaseScreener> logger)
    {
        _marketDataProvider = marketDataProvider;
        _eligibilityRule = eligibilityRule;
        _scoringEngine = scoringEngine;
        _analysisBuilder = analysisBuilder;
        _settings = settings;
        _logger = logger;
    }

    public async Task<SwingScreenerResult> GetBuyStockListAsync()
    {
        IReadOnlyList<Candle> benchmarkCandles = await _marketDataProvider.GetHistoryAsync("^NSEI");
        IReadOnlyList<decimal> benchmarkCloses = benchmarkCandles.Select(candle => candle.Close).ToList();
        RankedSwingStock?[] rankedStocks = await Task.WhenAll(_settings.SwingStockList.Select(symbol => GetRankedSwingStockAsync(symbol, benchmarkCloses)));
        RankedSwingStock[] eligibleStocks = rankedStocks.OfType<RankedSwingStock>().ToArray();

        RankedSwingStock[] selectedStocks = eligibleStocks
            .Where(stock => stock.Score >= _settings.MinimumSwingScore)
            .OrderByDescending(stock => stock.Score)
            .Take(_settings.MaximumStockPoolSize)
            .ToArray();

        foreach (RankedSwingStock stock in selectedStocks)
        {
            _logger.LogInformation(
                "Swing stock ranked. Symbol={Symbol}, Total={Total}, Freshness={Freshness}, Pullback={Pullback}, RelativeStrength={RelativeStrength}, Ema20Distance={Ema20Distance}, Volume={Volume}, Breakout={Breakout}, Trend={Trend}, Momentum={Momentum}, Rsi={Rsi}, Ema200={Ema200}",
                stock.Symbol,
                stock.Score,
                stock.TrendFreshnessScore,
                stock.IntradayPullbackScore,
                stock.RelativeStrengthScore,
                stock.Ema20DistanceScore,
                stock.VolumeScore,
                stock.BreakoutScore,
                stock.TrendStrengthScore,
                stock.MomentumScore,
                stock.RsiScore,
                stock.Ema200Score);
        }

        _logger.LogInformation("Swing stock ranking completed. SelectedStockCount={SelectedStockCount}", selectedStocks.Length);
        string? noSelectionReason = selectedStocks.Length > 0
            ? null
            : eligibleStocks.Length == 0
                ? "No configured stock had sufficient history and met all swing eligibility criteria."
                : $"No eligible stock reached the minimum swing score of {_settings.MinimumSwingScore:N2}.";

        return new SwingScreenerResult(
            selectedStocks.Select(stock => stock.Symbol).ToArray(),
            selectedStocks,
            noSelectionReason);
    }

    private async Task<RankedSwingStock?> GetRankedSwingStockAsync(string symbol, IReadOnlyList<decimal> benchmarkCloses)
    {
        IReadOnlyList<Candle> candles = await _marketDataProvider.GetHistoryAsync(symbol);
        if (candles.Count < 250)
        {
            return null;
        }

        StockAnalysis analysis = _analysisBuilder.Build(symbol, candles);
        if (!_eligibilityRule.IsEligible(analysis))
        {
            return null;
        }

        return _scoringEngine.CalculateScore(symbol, analysis, benchmarkCloses);
    }
}
