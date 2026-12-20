using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public sealed class SwingTradingCandidateScoringService : ICandidateScoringService
{
    public decimal CalculateScore(ScreeningCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(candidate.Indicators);

        var indicators = candidate.Indicators;

        if (indicators.DMA100 <= 0m ||
            indicators.DMA200 <= 0m ||
            indicators.DMA20 <= 0m ||
            candidate.TodayCandle.Open <= 0m ||
            candidate.TodayCandle.Close <= 0m ||
            candidate.TodayCandle.High <= candidate.TodayCandle.Low)
        {
            return 0m;
        }

        decimal dma50Vs100Pct = ((indicators.DMA50 - indicators.DMA100) / indicators.DMA100) * 100m;
        decimal dma100Vs200Pct = ((indicators.DMA100 - indicators.DMA200) / indicators.DMA200) * 100m;
        decimal closeVsDma20Pct = ((candidate.TodayCandle.Close - indicators.DMA20) / indicators.DMA20) * 100m;
        decimal rsiSlope = indicators.RSI14 - indicators.PrevRSI14;
        decimal volumeRatio = indicators.VolumeRatio;
        decimal candleBodyPct = ((candidate.TodayCandle.Close - candidate.TodayCandle.Open) / candidate.TodayCandle.Open) * 100m;
        decimal clv = (candidate.TodayCandle.Close - candidate.TodayCandle.Low) / (candidate.TodayCandle.High - candidate.TodayCandle.Low);
        decimal atrVolatilityPct = (indicators.ATR14 / candidate.TodayCandle.Close) * 100m;

        bool passesAndRules =
            indicators.DMA50 > indicators.DMA100 &&
            indicators.DMA100 > indicators.DMA200 &&
            candidate.TodayCandle.Close > indicators.DMA20 &&
            indicators.RSI14 > 55m && indicators.RSI14 < 68m &&
            rsiSlope > 0m &&
            volumeRatio > 1.5m &&
            candidate.TodayCandle.Close > candidate.TodayCandle.Open &&
            clv >= 0.70m &&
            atrVolatilityPct >= 1.80m;

        if (!passesAndRules)
            return 0m;

        decimal score = 0m;

        // 1. DMA (50) vs. DMA (100) — max 10 pts
        score += dma50Vs100Pct switch
        {
            <= 0m => 0m,
            <= 2.0m => 5m,
            <= 5.0m => 10m,
            _ => 6m
        };

        // 2. DMA (100) vs. DMA (200) — max 5 pts
        score += dma100Vs200Pct switch
        {
            <= 0m => 0m,
            <= 3.0m => 3m,
            <= 8.0m => 5m,
            _ => 3m
        };

        // 3. Close vs. DMA (20) — max 15 pts
        score += closeVsDma20Pct switch
        {
            <= 0m => 0m,
            <= 2.5m => 15m,
            <= 4.5m => 10m,
            <= 6.5m => 5m,
            _ => 1m
        };

        // 4. RSI (14) Range — max 10 pts
        score += indicators.RSI14 switch
        {
            <= 55m or >= 68m => 0m,
            <= 60m => 10m,
            <= 65m => 7m,
            _ => 3m
        };

        // 5. RSI (14) Slope — max 10 pts
        score += rsiSlope switch
        {
            <= 0m => 0m,
            <= 1.5m => 3m,
            <= 3.0m => 6m,
            _ => 10m
        };

        // 6. Volume Ratio — max 18 pts
        score += volumeRatio switch
        {
            <= 1.5m => 0m,
            <= 2.0m => 8m,
            <= 3.0m => 14m,
            <= 4.0m => 18m,
            _ => 4m
        };

        // 7. Candle Body (Close > Open) — max 7 pts
        score += candleBodyPct switch
        {
            <= 0m => 0m,
            <= 1.0m => 3m,
            <= 2.5m => 7m,
            _ => 4m
        };

        // 8. Close Location Value (CLV) — max 13 pts
        score += clv switch
        {
            <= 0.70m => 0m,
            <= 0.80m => 5m,
            <= 0.90m => 9m,
            <= 1.00m => 13m,
            _ => 0m
        };

        // 9. ATR Volatility % — max 12 pts
        score += atrVolatilityPct switch
        {
            <= 1.80m => 0m,
            <= 2.50m => 6m,
            <= 3.50m => 12m,
            <= 4.50m => 6m,
            _ => 2m
        };

        return score;
    }

}
