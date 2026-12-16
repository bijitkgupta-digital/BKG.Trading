using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface ISellScoringEngine
{
    RankedSellPosition CalculateScore(SellPositionAnalysis analysis, decimal sellTargetPercentage);
}
