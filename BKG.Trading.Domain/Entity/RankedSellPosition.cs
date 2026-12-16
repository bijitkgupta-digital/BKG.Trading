namespace BKG.Trading.Domain.Entity;

public sealed record RankedSellPosition(
    string Symbol,
    decimal Score,
    decimal ProfitTargetScore,
    decimal TrendReversalScore,
    decimal MomentumWeakeningScore,
    decimal EmaDeteriorationScore,
    decimal RelativeWeaknessScore,
    decimal VolumeScore,
    decimal RsiScore,
    decimal TargetPrice);
