using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services;

public sealed class SwingTradingCandidateScoringService : ICandidateScoringService
{
    // Account-specific rules are passed explicitly; the domain service does not read appsettings.
    public decimal CalculateScore(ScreeningCandidate candidate, BuyScreeningOptions options)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(candidate.Indicators);
        var i = candidate.Indicators;
        var c = candidate.TodayCandle;
        if (i.DMA20 <= 0m || i.DMA50 <= 0m || i.DMA100 <= 0m || i.DMA200 <= 0m ||
            i.ATR14 <= 0m || i.RSI14 is < 0m or > 100m || i.PrevRSI14 is < 0m or > 100m ||
            i.VolumeRatio <= 0m || c.Open <= 0m || c.Close <= 0m || c.Low <= 0m ||
            c.High <= c.Low || c.High < c.Open || c.High < c.Close ||
            c.Low > c.Open || c.Low > c.Close || candidate.PrevCandle.Close <= 0m)
            return 0m;

        decimal dma50Vs100 = (i.DMA50 - i.DMA100) / i.DMA100 * 100m;
        decimal dma100Vs200 = (i.DMA100 - i.DMA200) / i.DMA200 * 100m;
        decimal closeVsDMA20 = (c.Close - i.DMA20) / i.DMA20 * 100m;
        decimal rsiSlope = i.RSI14 - i.PrevRSI14;
        decimal candleBody = (c.Close - c.Open) / c.Open * 100m;
        decimal clv = (c.Close - c.Low) / (c.High - c.Low);
        decimal atrPct = i.ATR14 / c.Close * 100m;
        decimal dailyChange = (c.Close - candidate.PrevCandle.Close) / candidate.PrevCandle.Close * 100m;
        var gates = options.EntryRules ?? throw new InvalidOperationException("Missing buy entry rules.");

        if ((gates.RequireDMA50AboveDMA100 && i.DMA50 <= i.DMA100) ||
            (gates.RequireDMA100AboveDMA200 && i.DMA100 <= i.DMA200) ||
            (gates.RequireCloseAboveDMA20 && c.Close <= i.DMA20) ||
            i.RSI14 < gates.MinimumRSI || i.RSI14 > gates.MaximumRSI ||
            i.VolumeRatio < gates.MinimumVolumeRatio || atrPct < gates.MinimumATRVolatilityPercent ||
            (gates.RequirePositiveDailyChange && dailyChange <= 0m))
            return 0m;

        decimal score = 0m;
        score += Score(dma50Vs100, "DMA50Vs100", options);
        score += Score(dma100Vs200, "DMA100Vs200", options);
        score += Score(closeVsDMA20, "CloseVsDMA20", options);
        score += Score(i.RSI14, "RSI14", options);
        score += Score(rsiSlope, "RSISlope", options);
        score += Score(i.VolumeRatio, "VolumeRatio", options);
        score += Score(candleBody, "CandleBodyPercent", options);
        score += Score(clv, "CloseLocationValue", options);
        score += Score(atrPct, "ATRVolatilityPercent", options);
        score += Score(dailyChange, "DailyChangePercent", options);
        return Math.Clamp(score, 0m, 100m);
    }

    private static decimal Score(decimal value, string name, BuyScreeningOptions options)
    {
        if (!options.ScoringRules.TryGetValue(name, out var rule))
            throw new InvalidOperationException($"Missing scoring rule: {name}");
        foreach (var band in rule.Bands)
            if (band.Inclusive ? value <= band.Limit : value < band.Limit)
                return band.Points;
        return rule.AbovePoints;
    }
}
