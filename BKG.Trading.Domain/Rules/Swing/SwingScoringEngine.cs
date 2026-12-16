using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Rules.Swing;

public sealed class SwingScoringEngine : ISwingScoringEngine
{
    private readonly TechnicalAnalysisBuilder _analysisBuilder;

    public SwingScoringEngine(TechnicalAnalysisBuilder analysisBuilder)
    {
        _analysisBuilder = analysisBuilder;
    }

    public RankedSwingStock CalculateScore(string symbol, StockAnalysis analysis, IReadOnlyList<decimal> benchmarkCloses)
    {
        decimal trendFreshnessScore = CalculateTrendFreshnessScore(analysis.Closes);
        decimal intradayPullbackScore = CalculateIntradayPullbackScore(analysis.CMP, analysis.DayHigh);
        decimal relativeStrengthScore = CalculateRelativeStrengthScore(analysis.Closes, benchmarkCloses);
        decimal ema20DistanceScore = CalculateEma20DistanceScore(analysis.CMP, analysis.EMA20);
        decimal volumeScore = CalculateVolumeScore(analysis.VolumeRatio);
        decimal breakoutScore = CalculateBreakoutScore(analysis.BreakoutDistance);
        decimal trendStrengthScore = CalculateTrendStrengthScore(analysis.EMA20, analysis.EMA50, analysis.EMA200);
        decimal momentumScore = CalculateMomentumScore(analysis.Closes);
        decimal rsiScore = CalculateRsiScore(analysis.RSI);
        decimal ema200Score = CalculateEma200Score(analysis.CMP, analysis.EMA200);
        decimal totalScore = trendFreshnessScore
            + intradayPullbackScore
            + relativeStrengthScore
            + ema20DistanceScore
            + volumeScore
            + breakoutScore
            + trendStrengthScore
            + momentumScore
            + rsiScore
            + ema200Score;

        return new RankedSwingStock
        {
            Symbol = symbol,
            Score = totalScore,
            TrendFreshnessScore = trendFreshnessScore,
            IntradayPullbackScore = intradayPullbackScore,
            MomentumScore = momentumScore,
            Ema20DistanceScore = ema20DistanceScore,
            TrendStrengthScore = trendStrengthScore,
            RelativeStrengthScore = relativeStrengthScore,
            VolumeScore = volumeScore,
            BreakoutScore = breakoutScore,
            RsiScore = rsiScore,
            Ema200Score = ema200Score
        };
    }

    private decimal CalculateTrendFreshnessScore(IReadOnlyList<decimal> closes)
    {
        const int lookbackTradingDays = 5;
        if (closes.Count <= lookbackTradingDays + 20)
        {
            return 0m;
        }

        decimal ema20Today = _analysisBuilder.CalculateEma(closes, 20);
        List<decimal> closesFiveDaysAgo = closes.Take(closes.Count - lookbackTradingDays).ToList();
        decimal ema20FiveDaysAgo = _analysisBuilder.CalculateEma(closesFiveDaysAgo, 20);
        decimal ema50Today = _analysisBuilder.CalculateEma(closes, 50);
        decimal ema50FiveDaysAgo = _analysisBuilder.CalculateEma(closesFiveDaysAgo, 50);

        if (ema20FiveDaysAgo <= 0m || ema50Today <= 0m || ema50FiveDaysAgo <= 0m)
        {
            return 0m;
        }

        decimal ema20Acceleration = ((ema20Today - ema20FiveDaysAgo) / ema20FiveDaysAgo) * 100m;
        decimal spreadToday = ((ema20Today - ema50Today) / ema50Today) * 100m;
        decimal spreadFiveDaysAgo = ((ema20FiveDaysAgo - ema50FiveDaysAgo) / ema50FiveDaysAgo) * 100m;
        decimal spreadExpansion = spreadToday - spreadFiveDaysAgo;

        if (ema20Acceleration <= 0m)
        {
            return 0m;
        }

        if (spreadExpansion >= 3m) return 20m;
        if (spreadExpansion >= 2m) return 15m;
        if (spreadExpansion >= 1m) return 10m;
        if (spreadExpansion >= 0.5m) return 5m;

        return 0m;
    }

    private static decimal CalculateIntradayPullbackScore(decimal currentPrice, decimal dayHigh)
    {
        if (dayHigh <= 0m || currentPrice <= 0m)
        {
            return 0m;
        }

        decimal pullbackPercent = ((dayHigh - currentPrice) / dayHigh) * 100m;

        if (pullbackPercent >= 1.5m && pullbackPercent < 3m) return 20m;
        if (pullbackPercent >= 0.5m && pullbackPercent < 1.5m) return 15m;
        if (pullbackPercent >= 3m && pullbackPercent <= 4m) return 10m;

        return 0m;
    }

    private static decimal CalculateEma20DistanceScore(decimal cmp, decimal ema20)
    {
        if (ema20 <= 0m)
        {
            return 0m;
        }

        decimal distanceAboveEma20 = ((cmp - ema20) / ema20) * 100m;
        if (distanceAboveEma20 >= 0m && distanceAboveEma20 < 2m) return 15m;
        if (distanceAboveEma20 >= 2m && distanceAboveEma20 < 4m) return 10m;
        if (distanceAboveEma20 >= 4m && distanceAboveEma20 <= 6m) return 5m;

        return 0m;
    }

    private static decimal CalculateMomentumScore(IReadOnlyList<decimal> closes)
    {
        if (closes.Count < 6 || closes[^6] <= 0m)
        {
            return 0m;
        }

        decimal fiveDayReturn = ((closes[^1] - closes[^6]) / closes[^6]) * 100m;
        if (fiveDayReturn >= 5m && fiveDayReturn < 10m) return 10m;
        if (fiveDayReturn >= 2m && fiveDayReturn < 5m) return 5m;
        if (fiveDayReturn >= 10m && fiveDayReturn <= 15m) return 5m;

        return 0m;
    }

    private static decimal CalculateTrendStrengthScore(decimal ema20, decimal ema50, decimal ema200)
    {
        if (ema50 <= 0m || ema200 <= 0m)
        {
            return 0m;
        }

        decimal trendStrength1 = ((ema20 - ema50) / ema50) * 100m;
        decimal trendStrength2 = ((ema50 - ema200) / ema200) * 100m;
        return ScoreEmaSpread(trendStrength1, 8m, 5m, 3m, 1m)
            + ScoreEmaSpread(trendStrength2, 15m, 10m, 5m, 2m);
    }

    private static decimal ScoreEmaSpread(
        decimal spread,
        decimal highestThreshold,
        decimal secondThreshold,
        decimal thirdThreshold,
        decimal lowestThreshold)
    {
        if (spread >= highestThreshold) return 5m;
        if (spread >= secondThreshold) return 4m;
        if (spread >= thirdThreshold) return 3m;
        if (spread >= lowestThreshold) return 2m;

        return 0m;
    }

    private static decimal CalculateRelativeStrengthScore(
        IReadOnlyList<decimal> stockCloses,
        IReadOnlyList<decimal> benchmarkCloses)
    {
        if (stockCloses.Count < 21 || benchmarkCloses.Count < 21)
        {
            return 0m;
        }

        decimal stockClose20DaysAgo = stockCloses[^21];
        decimal benchmarkClose20DaysAgo = benchmarkCloses[^21];
        if (stockClose20DaysAgo <= 0m || benchmarkClose20DaysAgo <= 0m)
        {
            return 0m;
        }

        decimal stockReturn20 = ((stockCloses[^1] - stockClose20DaysAgo) / stockClose20DaysAgo) * 100m;
        decimal benchmarkReturn20 = ((benchmarkCloses[^1] - benchmarkClose20DaysAgo) / benchmarkClose20DaysAgo) * 100m;
        decimal relativeStrength = stockReturn20 - benchmarkReturn20;

        if (relativeStrength >= 10m) return 15m;
        if (relativeStrength >= 7m) return 11.25m;
        if (relativeStrength >= 5m) return 7.5m;
        if (relativeStrength >= 2m) return 3.75m;

        return 0m;
    }

    private static decimal CalculateVolumeScore(decimal volumeRatio)
    {
        if (volumeRatio >= 3m) return 10m;
        if (volumeRatio >= 2m) return 7.5m;
        if (volumeRatio >= 1.5m) return 5m;

        return 0m;
    }

    private static decimal CalculateBreakoutScore(decimal breakoutDistance)
    {
        if (breakoutDistance <= 0.5m) return 10m;
        if (breakoutDistance <= 1m) return 7.5m;
        if (breakoutDistance <= 2m) return 5m;
        if (breakoutDistance <= 3m) return 2.5m;

        return 0m;
    }

    private static decimal CalculateRsiScore(decimal rsi)
    {
        if (rsi >= 60m && rsi <= 65m) return 10m;
        if (rsi >= 55m && rsi < 60m) return 8m;
        if (rsi > 65m && rsi <= 70m) return 6m;

        return 0m;
    }

    private static decimal CalculateEma200Score(decimal cmp, decimal ema200)
    {
        if (ema200 <= 0m)
        {
            return 0m;
        }

        decimal distanceAbove200 = ((cmp - ema200) / ema200) * 100m;
        if (distanceAbove200 >= 5m && distanceAbove200 < 15m) return 10m;
        if (distanceAbove200 >= 15m && distanceAbove200 < 25m) return 7m;
        if (distanceAbove200 >= 25m && distanceAbove200 <= 35m) return 3m;

        return 0m;
    }

}
