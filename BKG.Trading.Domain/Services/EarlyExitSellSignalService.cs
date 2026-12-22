using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services
{
    public sealed class EarlyExitSellSignalService : ISellSignalService
    {
        private const decimal RsiBreakdownThreshold = 50m;
        private const decimal RsiStrongBreakdownThreshold = 40m;
        private const decimal RsiSharpDropThreshold = -5m;
        private const decimal DistributionVolumeRatioThreshold = 1.3m;
        private const decimal MinActiveAtrPercent = 1.50m;

        public SellSignal Evaluate(
            Position position,
            ScreeningCandidate candidate)
        {
            ArgumentNullException.ThrowIfNull(position);
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(candidate.Indicators);
            ArgumentNullException.ThrowIfNull(candidate.TodayCandle);

            var indicators = candidate.Indicators;
            var today = candidate.TodayCandle;

            decimal currentPrice = candidate.CurrentPrice > 0m
                ? candidate.CurrentPrice
                : today.Close;

            if (currentPrice > 0m)
            {
                position.UpdateCurrentPrice(currentPrice);
            }

            // Validate essential market data.
            if (today.Close <= 0m || today.Open <= 0m)
            {
                return new SellSignal(
                    position,
                    false,
                    "HOLD: Insufficient market data");
            }

            // -------------------------------------------------
            // Calculate supporting indicators
            // -------------------------------------------------

            decimal rsiDelta = indicators.RSI14
                             - indicators.PrevRSI14;

            decimal atrPercent = (indicators.ATR14 / today.Close) * 100m;

            bool isRedCandle =
                today.Close < today.Open;

            bool isHeavyVolume =
                indicators.VolumeRatio >= DistributionVolumeRatioThreshold;

            bool brokePriorLow =
                indicators.PrevLow > 0m &&
                today.Close < indicators.PrevLow;

            bool belowEMA10 =
                indicators.EMA10 > 0m &&
                today.Close < indicators.EMA10;

            bool belowDMA20 =
                indicators.DMA20 > 0m &&
                today.Close < indicators.DMA20;

            bool ema10Falling =
                indicators.EMA10 > 0m &&
                indicators.PrevEMA10 > 0m &&
                indicators.EMA10 < indicators.PrevEMA10;

            bool rsiFalling =
                indicators.RSI14 < indicators.PrevRSI14;

            bool volatilityCompressed =
                atrPercent > 0m &&
                atrPercent < MinActiveAtrPercent;

            // -------------------------------------------------
            // 1. Strong distribution breakdown
            // -------------------------------------------------

            if (isRedCandle &&
                isHeavyVolume &&
                brokePriorLow)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Distribution breakdown | " +
                    $"Volume: {indicators.VolumeRatio:0.00}x | " +
                    $"Close: {today.Close:0.00} | " +
                    $"Previous Low: {indicators.PrevLow:0.00}");
            }

            // -------------------------------------------------
            // 2. Strong RSI breakdown
            // -------------------------------------------------

            if (indicators.RSI14 < RsiStrongBreakdownThreshold &&
                belowEMA10 &&
                isRedCandle)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Strong momentum breakdown | " +
                    $"RSI14: {indicators.RSI14:0.00} | " +
                    $"Close below EMA10");
            }

            // -------------------------------------------------
            // 3. DMA20 trend breakdown
            // -------------------------------------------------

            if (belowDMA20 &&
                belowEMA10 &&
                indicators.RSI14 < RsiBreakdownThreshold &&
                isRedCandle)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Confirmed trend breakdown | " +
                    $"Close: {today.Close:0.00} | " +
                    $"DMA20: {indicators.DMA20:0.00} | " +
                    $"RSI14: {indicators.RSI14:0.00}");
            }

            // -------------------------------------------------
            // 4. EMA10 breakdown with RSI confirmation
            // -------------------------------------------------

            if (belowEMA10 &&
                indicators.RSI14 < RsiBreakdownThreshold &&
                rsiFalling &&
                isRedCandle)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Short-term momentum breakdown | " +
                    $"Close: {today.Close:0.00} | " +
                    $"EMA10: {indicators.EMA10:0.00} | " +
                    $"RSI14: {indicators.RSI14:0.00}");
            }

            // -------------------------------------------------
            // 5. Sharp RSI rollover with price confirmation
            // -------------------------------------------------

            if (rsiDelta <= RsiSharpDropThreshold &&
                belowEMA10 &&
                isRedCandle)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Sharp RSI rollover | " +
                    $"RSI Delta: {rsiDelta:0.00} | " +
                    $"Close below EMA10");
            }

            // -------------------------------------------------
            // 6. Momentum and volatility deterioration
            // -------------------------------------------------

            if (ema10Falling &&
                volatilityCompressed &&
                belowEMA10 &&
                indicators.RSI14 < RsiBreakdownThreshold &&
                rsiFalling)
            {
                return new SellSignal(
                    position,
                    true,
                    $"SELL: Momentum and volatility deteriorated | " +
                    $"EMA10: {indicators.EMA10:0.00} | " +
                    $"Previous EMA10: {indicators.PrevEMA10:0.00} | " +
                    $"ATR: {atrPercent:0.00}% | " +
                    $"RSI14: {indicators.RSI14:0.00}");
            }

            // -------------------------------------------------
            // 7. Continue holding
            // -------------------------------------------------

            return new SellSignal(
                position,
                false,
                $"HOLD: No confirmed bearish signal | " +
                $"RSI14: {indicators.RSI14:0.00} | " +
                $"RSI Delta: {rsiDelta:0.00} | " +
                $"ATR: {atrPercent:0.00}%");
        }
    }
}