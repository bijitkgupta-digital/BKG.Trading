using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class ScreeningCandidate
{
    public StockSymbol Symbol { get; }
    public Indicators? Indicators { get; init; }
    public decimal CurrentPrice { get; init; }
    public bool IsReadyForScreening => Indicators is not null && TodayCandle is not null;
    public Candle TodayCandle { get; init; }
    public Candle PrevCandle { get; init; }

    // Caller must provide SwingTrading:MinimumRequiredCandles from appsettings.
    public ScreeningCandidate(StockSymbol symbol, IReadOnlyCollection<Candle> historicalCandles, int minimumRequiredCandles)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentNullException.ThrowIfNull(historicalCandles);
        if (minimumRequiredCandles < 200)
            throw new ArgumentOutOfRangeException(nameof(minimumRequiredCandles), "At least 200 candles are required for DMA200.");
        if (historicalCandles.Count < minimumRequiredCandles)
            throw new InvalidOperationException($"At least {minimumRequiredCandles} candles are required.");
        Symbol = symbol;
        var orderedCandles = historicalCandles.OrderBy(x => x.Date).ToList();
        TodayCandle = orderedCandles[^1];
        PrevCandle = orderedCandles[^2];
        CurrentPrice = TodayCandle.Close;
        Indicators = BuildIndicators(orderedCandles);
    }

    private static Indicators BuildIndicators(IReadOnlyList<Candle> candles)
    {
        int count = candles.Count;
        decimal dma20 = CalculateSMA(candles, 20);
        decimal dma50 = CalculateSMA(candles, 50);
        decimal dma100 = CalculateSMA(candles, 100);
        decimal dma200 = CalculateSMA(candles, 200);
        var (ema10, prevEma10) = CalculateEmaWithPrevious(candles, 10);
        decimal prevLow = candles[^2].Low;
        var (rsi14, prevRsi14, rs) = CalculateWilderRSI(candles, 14);
        decimal atr14 = CalculateWilderATR(candles, 14);
        decimal avgVolume10 = 0m;
        for (int i = count - 11; i < count - 1; i++) avgVolume10 += candles[i].Volume;
        avgVolume10 /= 10m;
        decimal volumeRatio = avgVolume10 > 0m ? candles[^1].Volume / avgVolume10 : 0m;
        return new Indicators
        {
            DMA20 = Round4(dma20),
            DMA50 = Round4(dma50),
            DMA100 = Round4(dma100),
            DMA200 = Round4(dma200),
            RSI14 = Round4(rsi14),
            PrevRSI14 = Round4(prevRsi14),
            RS = Round4(rs),
            ATR = Round4(atr14),
            ATR14 = Round4(atr14),
            VolumeRatio = Round4(volumeRatio),
            EMA10 = Round4(ema10),
            PrevEMA10 = Round4(prevEma10),
            PrevLow = Round4(prevLow),
            CalculatedOnUtc = DateTime.UtcNow
        };
    }

    private static (decimal CurrentEma, decimal PreviousEma) CalculateEmaWithPrevious(IReadOnlyList<Candle> candles, int period)
    {
        decimal multiplier = 2m / (period + 1m);
        decimal ema = 0m;
        for (int i = 0; i < period; i++) ema += candles[i].Close;
        ema /= period;
        decimal prevEma = ema;
        for (int i = period; i < candles.Count; i++)
        {
            prevEma = ema;
            ema = ((candles[i].Close - ema) * multiplier) + ema;
        }
        return (ema, prevEma);
    }

    private static decimal CalculateSMA(IReadOnlyList<Candle> candles, int period)
    {
        decimal sum = 0m;
        for (int i = candles.Count - period; i < candles.Count; i++) sum += candles[i].Close;
        return sum / period;
    }

    private static (decimal CurrentRsi, decimal PreviousRsi, decimal CurrentRs) CalculateWilderRSI(IReadOnlyList<Candle> candles, int period)
    {
        decimal gainSum = 0m, lossSum = 0m;
        for (int i = 1; i <= period; i++)
        {
            decimal change = candles[i].Close - candles[i - 1].Close;
            if (change > 0m) gainSum += change;
            else lossSum += -change;
        }
        decimal avgGain = gainSum / period, avgLoss = lossSum / period;
        var (currentRsi, currentRs) = ComputeRSIFromAverages(avgGain, avgLoss);
        decimal prevRsi = currentRsi;
        for (int i = period + 1; i < candles.Count; i++)
        {
            prevRsi = currentRsi;
            decimal change = candles[i].Close - candles[i - 1].Close;
            decimal gain = change > 0m ? change : 0m;
            decimal loss = change < 0m ? -change : 0m;
            avgGain = ((avgGain * (period - 1)) + gain) / period;
            avgLoss = ((avgLoss * (period - 1)) + loss) / period;
            (currentRsi, currentRs) = ComputeRSIFromAverages(avgGain, avgLoss);
        }
        return (currentRsi, prevRsi, currentRs);
    }

    private static (decimal Rsi, decimal Rs) ComputeRSIFromAverages(decimal avgGain, decimal avgLoss)
    {
        if (avgLoss == 0m)
            return (avgGain == 0m ? 50m : 100m, avgGain == 0m ? 1m : 100m);
        decimal rs = avgGain / avgLoss;
        return (100m - 100m / (1m + rs), rs);
    }

    private static decimal CalculateWilderATR(IReadOnlyList<Candle> candles, int period)
    {
        decimal trSum = 0m;
        for (int i = 1; i <= period; i++) trSum += CalculateTrueRange(candles[i], candles[i - 1].Close);
        decimal atr = trSum / period;
        for (int i = period + 1; i < candles.Count; i++)
            atr = ((atr * (period - 1)) + CalculateTrueRange(candles[i], candles[i - 1].Close)) / period;
        return atr;
    }

    private static decimal CalculateTrueRange(Candle current, decimal previousClose) =>
        Math.Max(current.High - current.Low,
            Math.Max(Math.Abs(current.High - previousClose), Math.Abs(current.Low - previousClose)));

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
