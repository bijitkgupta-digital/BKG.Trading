using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services
{
    public sealed class EarlyExitSellSignalService : ISellSignalService
    {
        private const decimal RsiBreakdownThreshold = 50m;
        private const decimal RsiSharpDropThreshold = -4m;
        private const decimal DistributionVolumeRatioThreshold = 1.3m;
        private const decimal MinActiveAtrPercent = 1.50m;

        public SellSignal Evaluate(Position position, ScreeningCandidate candidate)
        {
            ArgumentNullException.ThrowIfNull(position);
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(candidate.Indicators);
            ArgumentNullException.ThrowIfNull(candidate.TodayCandle);

            var indicators = candidate.Indicators;
            var today = candidate.TodayCandle;
            decimal currentPrice = candidate.CurrentPrice > 0m ? candidate.CurrentPrice : today.Close;

            if (currentPrice > 0m)
            {
                position.UpdateCurrentPrice(currentPrice);
            }

            // 2. Short-term trend break (Close < EMA10)
            if (indicators.EMA10 > 0m && today.Close < indicators.EMA10)
            {
                return new SellSignal(position, true, $"SELL: Close ({today.Close:0.00}) broke below EMA10 ({indicators.EMA10:0.00})");
            }

            // 3. RSI(14) breakdown below 50
            if (indicators.RSI14 < RsiBreakdownThreshold)
            {
                return new SellSignal(position, true, $"SELL: RSI14 dropped below 50 ({indicators.RSI14:0.00})");
            }

            // 4. RSI(14) sharp 1-day rollover (< -4)
            decimal rsiDelta = indicators.RSI14 - indicators.PrevRSI14;
            if (rsiDelta < RsiSharpDropThreshold)
            {
                return new SellSignal(position, true, $"SELL: RSI14 sharp rollover ({rsiDelta:0.00} in 1 session)");
            }

            // 5. Distribution candle (red candle + Volume > 1.3x AvgVol(10) + Close < Low[1 day ago])
            bool isRedCandle = today.Close < today.Open;
            bool isHeavyVolume = indicators.VolumeRatio > DistributionVolumeRatioThreshold;
            bool brokePriorLow = indicators.PrevLow > 0m && today.Close < indicators.PrevLow;

            if (isRedCandle && isHeavyVolume && brokePriorLow)
            {
                return new SellSignal(position, true, $"SELL: Distribution breakdown (VolRatio {indicators.VolumeRatio:0.00}x, Close < PrevLow {indicators.PrevLow:0.00})");
            }

            // 6. Momentum & volatility stall (EMA10 flat/falling AND ATR14/Close compressed below 1.50%)
            decimal atrPercent = today.Close > 0m ? (indicators.ATR14 / today.Close) * 100m : 0m;
            bool ema10Flattened = indicators.EMA10 > 0m && indicators.PrevEMA10 > 0m && indicators.EMA10 <= indicators.PrevEMA10;
            bool volatilityCompressed = atrPercent > 0m && atrPercent < MinActiveAtrPercent;

            if (ema10Flattened && volatilityCompressed)
            {
                return new SellSignal(position, true, $"SELL: Trend and range stalled (EMA10 {indicators.EMA10:0.00} <= PrevEMA10 {indicators.PrevEMA10:0.00}, ATR% {atrPercent:0.00}%)");
            }

            return new SellSignal(position, false, "Continue holding");
        }
    }
}
