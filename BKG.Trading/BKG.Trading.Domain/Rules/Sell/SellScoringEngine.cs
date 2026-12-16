using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Rules.Sell;

public sealed class SellScoringEngine : ISellScoringEngine
{
    public RankedSellPosition CalculateScore(SellPositionAnalysis analysis, decimal sellTargetPercentage)
    {
        decimal profitTargetScore = analysis.ProfitPercentage >= sellTargetPercentage
            ? 25m
            : analysis.ProfitPercentage >= sellTargetPercentage * 0.75m
                ? 18m
                : analysis.ProfitPercentage >= sellTargetPercentage * 0.5m
                    ? 10m
                    : 0m;

        decimal trendReversalScore = analysis.CMP < analysis.EMA20
            ? 20m
            : analysis.EMA20 < analysis.EMA50
                ? 15m
                : 0m;

        decimal momentumWeakeningScore = analysis.RSI > 70m
            ? 15m
            : analysis.RSI >= 65m
                ? 10m
                : 0m;

        decimal emaDeteriorationScore = analysis.EMA20 < analysis.EMA50
            ? 15m
            : analysis.EMA50 < analysis.EMA200
                ? 10m
                : 0m;

        decimal relativeWeaknessScore = analysis.CMP < analysis.EMA200
            ? 10m
            : 0m;

        decimal volumeScore = analysis.VolumeRatio >= 2m
            ? 10m
            : analysis.VolumeRatio >= 1.5m
                ? 5m
                : 0m;

        decimal rsiScore = analysis.RSI > 70m
            ? 5m
            : 0m;

        decimal total = profitTargetScore
            + trendReversalScore
            + momentumWeakeningScore
            + emaDeteriorationScore
            + relativeWeaknessScore
            + volumeScore
            + rsiScore;

        return new RankedSellPosition(
            analysis.Position.Symbol,
            total,
            profitTargetScore,
            trendReversalScore,
            momentumWeakeningScore,
            emaDeteriorationScore,
            relativeWeaknessScore,
            volumeScore,
            rsiScore,
            analysis.TargetPrice);
    }
}
