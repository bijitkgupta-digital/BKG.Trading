using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services;

public sealed class EarlyExitSellSignalService : ISellSignalService
{
    // Account-specific settings are provided by the application caller.
    public SellSignal Evaluate(Position position, ScreeningCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(candidate.Indicators);
        var i = candidate.Indicators;
        var today = candidate.TodayCandle;
        decimal currentPrice = candidate.CurrentPrice > 0m ? candidate.CurrentPrice : today.Close;
        if (currentPrice > 0m) position.UpdateCurrentPrice(currentPrice);
        if (today.Close <= 0m || today.Open <= 0m)
            return new SellSignal(position, false, "HOLD: Insufficient market data");

        decimal rsiDelta = i.RSI14 - i.PrevRSI14;
        decimal atrPercent = i.ATR14 / today.Close * 100m;
        bool isRedCandle = today.Close < today.Open;
        bool isHeavyVolume = i.VolumeRatio >= TradingConstants.Sell.DistributionVolumeRatioThreshold;
        bool brokePriorLow = i.PrevLow > 0m && today.Close < i.PrevLow;
        bool belowEMA10 = i.EMA10 > 0m && today.Close < i.EMA10;
        bool belowDMA20 = i.DMA20 > 0m && today.Close < i.DMA20;
        bool ema10Falling = i.EMA10 > 0m && i.PrevEMA10 > 0m && i.EMA10 < i.PrevEMA10;
        bool rsiFalling = i.RSI14 < i.PrevRSI14;
        bool volatilityCompressed = atrPercent > 0m && atrPercent < TradingConstants.Sell.MinActiveAtrPercent;

        if (isRedCandle && isHeavyVolume && brokePriorLow)
            return new SellSignal(position, true,
                $"SELL: Distribution breakdown | Volume: {i.VolumeRatio:0.00}x | Close: {today.Close:0.00} | Previous Low: {i.PrevLow:0.00}");
        if (i.RSI14 < TradingConstants.Sell.RsiStrongBreakdownThreshold && belowEMA10 && isRedCandle)
            return new SellSignal(position, true,
                $"SELL: Strong momentum breakdown | RSI14: {i.RSI14:0.00} | Close below EMA10");
        if (belowDMA20 && belowEMA10 && i.RSI14 < TradingConstants.Sell.RsiBreakdownThreshold && isRedCandle)
            return new SellSignal(position, true,
                $"SELL: Confirmed trend breakdown | Close: {today.Close:0.00} | DMA20: {i.DMA20:0.00} | RSI14: {i.RSI14:0.00}");
        if (belowEMA10 && i.RSI14 < TradingConstants.Sell.RsiBreakdownThreshold && rsiFalling && isRedCandle)
            return new SellSignal(position, true,
                $"SELL: Short-term momentum breakdown | Close: {today.Close:0.00} | EMA10: {i.EMA10:0.00} | RSI14: {i.RSI14:0.00}");
        if (rsiDelta <= TradingConstants.Sell.RsiSharpDropThreshold && belowEMA10 && isRedCandle)
            return new SellSignal(position, true,
                $"SELL: Sharp RSI rollover | RSI Delta: {rsiDelta:0.00} | Close below EMA10");
        if (ema10Falling && volatilityCompressed && belowEMA10 && i.RSI14 < TradingConstants.Sell.RsiBreakdownThreshold && rsiFalling)
            return new SellSignal(position, true,
                $"SELL: Momentum and volatility deteriorated | EMA10: {i.EMA10:0.00} | Previous EMA10: {i.PrevEMA10:0.00} | ATR: {atrPercent:0.00}% | RSI14: {i.RSI14:0.00}");
        return new SellSignal(position, false,
            $"HOLD: No confirmed bearish signal | RSI14: {i.RSI14:0.00} | RSI Delta: {rsiDelta:0.00} | ATR: {atrPercent:0.00}%");
    }
}
