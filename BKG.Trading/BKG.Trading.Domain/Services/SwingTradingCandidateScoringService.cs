using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public sealed class SwingTradingCandidateScoringService : ICandidateScoringService
{
    public decimal CalculateScore(ScreeningCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(candidate.Indicators);

        var indicators = candidate.Indicators;

        decimal score = 0;

        if (indicators.DMA20 > indicators.DMA50)
            score += 20;

        if (indicators.DMA50 > indicators.DMA100)
            score += 20;

        if (indicators.DMA100 > indicators.DMA200)
            score += 20;

        if (indicators.RSI >= 55)
            score += 20;

        if (indicators.VolumeRatio >= 1.20m)
            score += 20;

        return score;
    }
}
