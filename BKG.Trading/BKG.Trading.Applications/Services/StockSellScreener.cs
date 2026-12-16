using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.Rules.Swing;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.Applications.StockSwing;

public sealed class StockSellScreener : ISellScreener
{
    private readonly IBroker _broker;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly TechnicalAnalysisBuilder _analysisBuilder;
    private readonly ISellEligibilityRule _eligibilityRule;
    private readonly ISellScoringEngine _scoringEngine;
    private readonly TradingSettings _settings;
    private readonly ILogger<StockSellScreener> _logger;

    public StockSellScreener(
        IBroker broker,
        IMarketDataProvider marketDataProvider,
        TechnicalAnalysisBuilder analysisBuilder,
        ISellEligibilityRule eligibilityRule,
        ISellScoringEngine scoringEngine,
        TradingSettings settings,
        ILogger<StockSellScreener> logger)
    {
        _broker = broker;
        _marketDataProvider = marketDataProvider;
        _analysisBuilder = analysisBuilder;
        _eligibilityRule = eligibilityRule;
        _scoringEngine = scoringEngine;
        _settings = settings;
        _logger = logger;
    }

    public async Task<SellScreenerResult> GetSellStockListAsync(decimal percentage)
    {
        if (percentage < TradingSettings.MinimumSellMarkupPercentage)
        {
            throw new ArgumentOutOfRangeException(
                nameof(percentage),
                $"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%.");
        }

        IReadOnlyCollection<PositionedStock> positions = await _broker.GetPositionedStocksAsync();
        IReadOnlyCollection<ActiveSellTarget> activeTargets = await _broker.GetActiveSellTargetsAsync();
        HashSet<string> activeSymbols = activeTargets
            .Select(target => target.Symbol)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var excludedSymbols = new List<string>();
        var rankedPositions = new List<RankedSellPosition>();

        foreach (PositionedStock position in positions.Where(position => position.Quantity > 0)
            .OrderBy(position => position.Symbol, StringComparer.OrdinalIgnoreCase))
        {
            if (activeSymbols.Contains(position.Symbol))
            {
                excludedSymbols.Add(position.Symbol);
                continue;
            }

            if (position.AveragePrice <= 0 || position.LastPrice <= 0)
            {
                excludedSymbols.Add(position.Symbol);
                continue;
            }

            IReadOnlyList<Candle> candles = await _marketDataProvider.GetHistoryAsync(position.Symbol);
            if (candles.Count < 250)
            {
                excludedSymbols.Add(position.Symbol);
                continue;
            }

            StockAnalysis analysis = _analysisBuilder.Build(position.Symbol, candles);
            decimal unroundedTarget = position.AveragePrice * (1 + percentage / 100m);
            decimal targetPrice = Math.Ceiling(unroundedTarget / _settings.SellPriceTickSize)
                * _settings.SellPriceTickSize;
            decimal profitPercentage = ((position.LastPrice - position.AveragePrice) / position.AveragePrice) * 100m;

            SellPositionAnalysis sellAnalysis = new(
                position,
                candles,
                analysis.CMP,
                analysis.EMA20,
                analysis.EMA50,
                analysis.EMA200,
                analysis.RSI,
                analysis.VolumeRatio,
                profitPercentage,
                targetPrice);

            if (!_eligibilityRule.IsEligible(sellAnalysis))
            {
                excludedSymbols.Add(position.Symbol);
                continue;
            }

            rankedPositions.Add(_scoringEngine.CalculateScore(sellAnalysis, percentage));
        }

        RankedSellPosition[] ranked = rankedPositions
            .OrderByDescending(position => position.Score)
            .ThenBy(position => position.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (RankedSellPosition position in ranked)
        {
            _logger.LogInformation(
                "Sell stock ranked. Symbol={Symbol}, Total={Total}, ProfitTarget={ProfitTarget}, TrendReversal={TrendReversal}, Momentum={Momentum}, EmaDeterioration={EmaDeterioration}, RelativeWeakness={RelativeWeakness}, Volume={Volume}, Rsi={Rsi}, TargetPrice={TargetPrice}",
                position.Symbol,
                position.Score,
                position.ProfitTargetScore,
                position.TrendReversalScore,
                position.MomentumWeakeningScore,
                position.EmaDeteriorationScore,
                position.RelativeWeaknessScore,
                position.VolumeScore,
                position.RsiScore,
                position.TargetPrice);
        }

        string[] symbols = ranked.Select(position => position.Symbol).ToArray();
        string? noSelectionReason = symbols.Length == 0
            ? "No positioned stock met the sell screener eligibility criteria."
            : null;

        return new SellScreenerResult(symbols, ranked, excludedSymbols.ToArray(), noSelectionReason);
    }
}
