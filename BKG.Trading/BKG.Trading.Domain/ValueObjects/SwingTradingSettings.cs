namespace BKG.Trading.Domain.ValueObjects;

public sealed record SwingTradingSettings
{
    public decimal MinimumScore { get; init; }

    public decimal TargetProfitPercent { get; init; }

    public decimal MinimumRsi { get; init; }

    public decimal MinimumVolumeRatio { get; init; }

    public int MinimumRequiredCandles { get; init; }
}