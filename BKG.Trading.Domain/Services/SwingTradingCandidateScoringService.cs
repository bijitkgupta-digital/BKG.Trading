using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public sealed class SwingTradingCandidateScoringService
    : ICandidateScoringService
{
    public decimal CalculateScore(ScreeningCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(candidate.Indicators);

        var indicators = candidate.Indicators;
        var candle = candidate.TodayCandle;

        // ==================================================
        // 1. DATA SANITY VALIDATION
        // ==================================================

        if (indicators.DMA20 <= 0m ||
            indicators.DMA50 <= 0m ||
            indicators.DMA100 <= 0m ||
            indicators.DMA200 <= 0m ||
            indicators.ATR14 <= 0m ||
            indicators.RSI14 < 0m ||
            indicators.RSI14 > 100m ||
            indicators.PrevRSI14 < 0m ||
            indicators.PrevRSI14 > 100m ||
            indicators.VolumeRatio <= 0m ||
            candle.Open <= 0m ||
            candle.Close <= 0m ||
            candle.Low <= 0m ||
            candle.High <= candle.Low ||
            candle.High < candle.Open ||
            candle.High < candle.Close ||
            candle.Low > candle.Open ||
            candle.Low > candle.Close)
        {
            return 0m;
        }

        // ==================================================
        // 2. CALCULATE DERIVED INDICATORS
        // ==================================================

        decimal dma50Vs100Pct =
            ((indicators.DMA50 - indicators.DMA100)
            / indicators.DMA100) * 100m;

        decimal dma100Vs200Pct =
            ((indicators.DMA100 - indicators.DMA200)
            / indicators.DMA200) * 100m;

        decimal closeVsDma20Pct =
            ((candle.Close - indicators.DMA20)
            / indicators.DMA20) * 100m;

        decimal rsiSlope =
            indicators.RSI14 - indicators.PrevRSI14;

        decimal volumeRatio =
            indicators.VolumeRatio;

        decimal candleBodyPct =
            ((candle.Close - candle.Open)
            / candle.Open) * 100m;

        decimal clv =
            (candle.Close - candle.Low)
            / (candle.High - candle.Low);

        decimal atrVolatilityPct =
            (indicators.ATR14 / candle.Close) * 100m;

        // Replace property name if required.
        decimal prevClose = candidate.Indicators.PrevLow;

        if (prevClose <= 0m)
            return 0m;

        decimal dailyChangePct =
            ((candle.Close - prevClose) / prevClose) * 100m;

        // ==================================================
        // 3. MANDATORY ENTRY GATES
        // ==================================================

        bool passesAndRules =

            // Established bullish trend
            indicators.DMA50 > indicators.DMA100 &&
            indicators.DMA100 > indicators.DMA200 &&

            // Price above short-term average
            candle.Close > indicators.DMA20 &&

            // Broader momentum zone
            indicators.RSI14 >= 50m &&
            indicators.RSI14 <= 72m &&

            // Minimum participation
            volumeRatio >= 1.20m &&

            // Minimum volatility
            atrVolatilityPct >= 1.80m &&

            // Positive daily price movement
            dailyChangePct > 0m;

        if (!passesAndRules)
            return 0m;

        decimal score = 0m;

        // ==================================================
        // 4. DMA50 vs DMA100 — MAX 5 POINTS
        // ==================================================

        score += dma50Vs100Pct switch
        {
            <= 0m => 0m,
            <= 2m => 3m,
            <= 5m => 5m,
            <= 8m => 4m,
            _ => 2m
        };

        // ==================================================
        // 5. DMA100 vs DMA200 — MAX 5 POINTS
        // ==================================================

        score += dma100Vs200Pct switch
        {
            <= 0m => 0m,
            <= 3m => 3m,
            <= 8m => 5m,
            <= 12m => 4m,
            _ => 2m
        };

        // ==================================================
        // 6. CLOSE vs DMA20 — MAX 10 POINTS
        // Penalize overextended stocks
        // ==================================================

        score += closeVsDma20Pct switch
        {
            <= 0m => 0m,
            <= 2.5m => 10m,
            <= 4.5m => 7m,
            <= 6.5m => 3m,
            _ => 1m
        };

        // ==================================================
        // 7. RSI14 LEVEL — MAX 10 POINTS
        // ==================================================

        score += indicators.RSI14 switch
        {
            < 50m => 0m,
            < 55m => 6m,
            < 60m => 10m,
            < 65m => 9m,
            < 68m => 7m,
            <= 72m => 4m,
            _ => 0m
        };

        // ==================================================
        // 8. RSI14 MOMENTUM — MAX 10 POINTS
        // No longer a mandatory gate
        // ==================================================

        score += rsiSlope switch
        {
            <= -4m => 0m,
            <= 0m => 2m,
            <= 1.5m => 5m,
            <= 3m => 8m,
            <= 5m => 10m,
            _ => 7m
        };

        // ==================================================
        // 9. VOLUME RATIO — MAX 20 POINTS
        // Reward participation without chasing extreme spikes
        // ==================================================

        score += volumeRatio switch
        {
            < 1.20m => 0m,
            < 1.50m => 8m,
            < 2.00m => 14m,
            < 3.00m => 20m,
            < 4.00m => 17m,
            < 5.00m => 12m,
            _ => 6m
        };

        // ==================================================
        // 10. CANDLE BODY — MAX 5 POINTS
        // Bullish candle is preferred, not mandatory
        // ==================================================

        score += candleBodyPct switch
        {
            <= 0m => 0m,
            <= 0.5m => 2m,
            <= 1.0m => 3m,
            <= 2.5m => 5m,
            <= 4.0m => 3m,
            _ => 1m
        };

        // ==================================================
        // 11. CLOSE LOCATION VALUE — MAX 10 POINTS
        // ==================================================

        score += clv switch
        {
            < 0.40m => 0m,
            < 0.55m => 2m,
            < 0.70m => 5m,
            < 0.80m => 7m,
            < 0.90m => 9m,
            <= 1.00m => 10m,
            _ => 0m
        };

        // ==================================================
        // 12. ATR VOLATILITY — MAX 10 POINTS
        // Prefer moderate volatility
        // ==================================================

        score += atrVolatilityPct switch
        {
            < 1.80m => 0m,
            < 2.50m => 7m,
            < 3.50m => 10m,
            < 4.50m => 6m,
            < 5.50m => 3m,
            _ => 1m
        };

        // ==================================================
        // 13. DAILY PRICE CHANGE — MAX 15 POINTS
        // Avoid chasing stocks that have already jumped
        // ==================================================

        score += dailyChangePct switch
        {
            <= 0m => 0m,
            <= 0.5m => 5m,
            <= 1.5m => 10m,
            <= 3.0m => 15m,
            <= 4.5m => 8m,
            <= 6.0m => 3m,
            _ => 0m
        };

        return Math.Clamp(score, 0m, 100m);
    }
}