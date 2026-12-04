namespace BKG.Trading.Domain.Entity
{
    public sealed class RankedSwingStock
    {
        public string Symbol { get; init; } = string.Empty;

        public decimal Score { get; init; }

        public decimal TrendFreshnessScore { get; init; }

        public decimal IntradayPullbackScore { get; init; }

        public decimal MomentumScore { get; init; }

        public decimal Ema20DistanceScore { get; init; }

        public decimal TrendStrengthScore { get; init; }

        public decimal RelativeStrengthScore { get; init; }

        public decimal VolumeScore { get; init; }

        public decimal BreakoutScore { get; init; }

        public decimal RsiScore { get; init; }

        public decimal Ema200Score { get; init; }
    }
}
