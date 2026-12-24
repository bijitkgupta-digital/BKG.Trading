using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services;

public sealed class PurchaseScoringService : ICandidateScoringService
{
    public decimal CalculateScore(ScreeningCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var i = candidate.Indicators;
        var c = candidate.TodayCandle;
        var p = candidate.PrevCandle;

        ArgumentNullException.ThrowIfNull(i);

        decimal score = 0m;

        score += ScoreDMA20VsDMA50(i.DMA20, i.DMA50);
        score += ScoreDMA50VsDMA100(i.DMA50, i.DMA100);
        score += ScoreCloseVsDMA20(c.Close, i.DMA20);
        score += ScoreRSI(i.RSI14);
        score += ScoreRSISlope(i.RSI14, i.PrevRSI14);
        score += ScoreVolumeRatio(i.VolumeRatio);
        score += ScoreSuperTrend(i.SuperTrendDirection, i.PreviousSuperTrendDirection);
        score += ScoreATRVolatility(i.ATR14, c.Close);
        score += ScoreCandleBody(c.Open, c.Close);
        score += ScoreCloseLocation(c.High, c.Low, c.Close);
        score += ScoreDailyChange(p.Close, c.Close);

        return Math.Clamp(score, 0m, TradingConstants.Purchase.MaximumPurchaseScore);
    }

    private static decimal ScoreDMA20VsDMA50(decimal dma20, decimal dma50)
    {
        if (dma50 <= 0m)
            return 0m;

        decimal value = (dma20 - dma50) / dma50 * 100m;

        return value switch
        {
            <= 0m => 0m,
            <= 0.5m => 8m,
            <= 1.5m => 12m,
            <= 3m => 15m,
            <= 5m => 10m,
            _ => 5m
        };
    }

    private static decimal ScoreDMA50VsDMA100(
        decimal dma50,
        decimal dma100)
    {
        if (dma100 <= 0m)
            return 0m;

        decimal value = (dma50 - dma100) / dma100 * 100m;

        return value switch
        {
            <= -5m => 0m,
            <= -2m => 1m,
            <= 0m => 3m,
            <= 3m => 5m,
            <= 6m => 4m,
            _ => 2m
        };
    }

    private static decimal ScoreCloseVsDMA20(
        decimal close,
        decimal dma20)
    {
        if (dma20 <= 0m)
            return 0m;

        decimal value = (close - dma20) / dma20 * 100m;

        return value switch
        {
            <= 0m => 0m,
            <= 0.5m => 6m,
            <= 1.5m => 10m,
            <= 2.5m => 8m,
            <= 4m => 4m,
            _ => 1m
        };
    }

    private static decimal ScoreRSI(decimal rsi)
    {
        return rsi switch
        {
            <= 45m => 0m,
            <= 50m => 3m,
            <= 55m => 7m,
            <= 60m => 10m,
            <= 65m => 9m,
            <= 70m => 6m,
            _ => 2m
        };
    }

    private static decimal ScoreRSISlope(
        decimal rsi,
        decimal previousRsi)
    {
        decimal value = rsi - previousRsi;

        return value switch
        {
            <= -4m => 0m,
            <= 0m => 2m,
            <= 1.5m => 5m,
            <= 3m => 8m,
            <= 5m => 10m,
            _ => 7m
        };
    }

    private static decimal ScoreVolumeRatio(decimal ratio)
    {
        return ratio switch
        {
            < 1m => 0m,
            < 1.2m => 3m,
            < 1.5m => 7m,
            < 2m => 12m,
            < 3m => 15m,
            < 4m => 12m,
            _ => 7m
        };
    }

    private static decimal ScoreSuperTrend(
        int direction,
        int previousDirection)
    {
        if (direction != 1)
            return 0m;

        return previousDirection == -1 ? 10m : 7m;
    }

    private static decimal ScoreATRVolatility(
        decimal atr,
        decimal close)
    {
        if (close <= 0m)
            return 0m;

        decimal value = atr / close * 100m;

        return value switch
        {
            < 1m => 0m,
            < 1.5m => 3m,
            < 2m => 7m,
            < 3.5m => 10m,
            < 5m => 6m,
            _ => 2m
        };
    }

    private static decimal ScoreCandleBody(
        decimal open,
        decimal close)
    {
        if (open <= 0m)
            return 0m;

        decimal value = (close - open) / open * 100m;

        return value switch
        {
            <= 0m => 0m,
            <= 0.5m => 2m,
            <= 1m => 3m,
            <= 2.5m => 5m,
            <= 4m => 3m,
            _ => 1m
        };
    }

    private static decimal ScoreCloseLocation(
        decimal high,
        decimal low,
        decimal close)
    {
        if (high <= low)
            return 0m;

        decimal value = (close - low) / (high - low);

        return value switch
        {
            < 0.4m => 0m,
            < 0.55m => 1m,
            < 0.7m => 2m,
            < 0.8m => 3m,
            < 0.9m => 4m,
            _ => 5m
        };
    }

    private static decimal ScoreDailyChange(
        decimal previousClose,
        decimal close)
    {
        if (previousClose <= 0m)
            return 0m;

        decimal value =
            (close - previousClose) / previousClose * 100m;

        return value switch
        {
            <= -2m => 0m,
            <= 0m => 1m,
            <= 0.5m => 3m,
            <= 1.5m => 5m,
            <= 3m => 4m,
            _ => 2m
        };
    }
}