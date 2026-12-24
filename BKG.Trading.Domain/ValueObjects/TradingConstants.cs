namespace BKG.Trading.Domain.ValueObjects;

public static class TradingConstants
{
    #region Generic Constants

    // Historical data requirements
    public const int HistoryCalendarDays = 400;
    public const int MaximumConcurrentHistoryRequests = 8;
    public const int MinimumRequiredCandles = 250;

    // Moving average periods
    public const int DMA20Period = 20;
    public const int DMA50Period = 50;
    public const int DMA100Period = 100;
    public const int DMA200Period = 200;

    // Technical indicator periods
    public const int RSI14Period = 14;
    public const int ATR14Period = 14;
    public const int EMA10Period = 10;
    public const int AverageVolumePeriod = 10;

    // SuperTrend configuration
    public const int SuperTrendATRPeriod = 10;
    public const decimal SuperTrendMultiplier = 3m;

    // SuperTrend direction
    public const int BullishSuperTrend = 1;
    public const int BearishSuperTrend = -1;

    #endregion

    #region Purchase Constants

    public static class Purchase
    {
        // Purchase eligibility
        public const decimal MinimumScoreThreshold = 70m;
        public const decimal MinimumEntryRSI = 45m;

        // Scoring boundaries
        public const decimal MaximumPurchaseScore = 100m;

        // Target profit
        public const decimal TargetProfitPercent = 1.57m;
    }

    #endregion

    #region Sell Constants

    public static class Sell
    {
        // RSI deterioration
        public const decimal RsiBreakdownThreshold = 50m;
        public const decimal RsiStrongBreakdownThreshold = 40m;
        public const decimal RsiSharpDropThreshold = -5m;

        // Distribution confirmation
        public const decimal DistributionVolumeRatioThreshold = 1.3m;

        // Minimum volatility for active signals
        public const decimal MinActiveAtrPercent = 1.5m;
    }

    #endregion
}