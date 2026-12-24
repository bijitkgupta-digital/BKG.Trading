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
    public decimal Score { get; set; }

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
        ValidateIndicators(Indicators);
    }

    private void ValidateIndicators(Indicators indicators)
    {
        ArgumentNullException.ThrowIfNull(indicators);
        var i = indicators;
        var c = TodayCandle;
        if (i.DMA20 <= 0m || i.DMA50 <= 0m || i.DMA100 <= 0m || i.DMA200 <= 0m ||
            i.ATR14 <= 0m || i.RSI14 is < 0m or > 100m || i.PrevRSI14 is < 0m or > 100m ||
            i.VolumeRatio <= 0m || c.Open <= 0m || c.Close <= 0m || c.Low <= 0m ||
            c.High <= c.Low || c.High < c.Open || c.High < c.Close ||
            c.Low > c.Open || c.Low > c.Close || PrevCandle.Close <= 0m)
            throw new InvalidOperationException("Invalid indicators values.");
    }

    private static Indicators BuildIndicators(IReadOnlyList<Candle> candles)
    {
        int count = candles.Count;
        decimal dma20 = CalculateSMA(candles, TradingConstants.DMA20Period);
        decimal dma50 = CalculateSMA(candles, TradingConstants.DMA50Period);
        decimal dma100 = CalculateSMA(candles, TradingConstants.DMA100Period);
        decimal dma200 = CalculateSMA(candles, TradingConstants.DMA200Period);
        var (ema10, prevEma10) = CalculateEmaWithPrevious(candles, TradingConstants.EMA10Period);
        decimal prevLow = candles[^2].Low;
        var (rsi14, prevRsi14, rs) = CalculateWilderRSI(candles, TradingConstants.RSI14Period);
        decimal atr14 = CalculateWilderATR(candles, TradingConstants.ATR14Period);
        var (superTrendDirection, previousSuperTrendDirection) = CalculateSuperTrend(candles, TradingConstants.SuperTrendATRPeriod, TradingConstants.SuperTrendMultiplier);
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
            SuperTrendDirection = superTrendDirection,
            PreviousSuperTrendDirection = previousSuperTrendDirection,
            CalculatedOnUtc = DateTime.UtcNow
        };
    }

    private static (int CurrentDirection, int PreviousDirection) CalculateSuperTrend(IReadOnlyList<Candle> candles, int atrPeriod, decimal multiplier)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(atrPeriod);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(multiplier, 0m);

        if (candles.Count < atrPeriod + 2)
            throw new ArgumentException("Insufficient candles to calculate SuperTrend.", nameof(candles));

        // Calculate initial ATR using the first 'atrPeriod' true ranges.
        decimal trSum = 0m;

        for (int i = 1; i <= atrPeriod; i++)
        {
            Candle current = candles[i];
            decimal previousClose = candles[i - 1].Close;

            decimal tr = Math.Max(current.High - current.Low, Math.Max(Math.Abs(current.High - previousClose), Math.Abs(current.Low - previousClose)));
            trSum += tr;
        }

        decimal atr = trSum / atrPeriod;
        int startIndex = atrPeriod;
        Candle first = candles[startIndex];

        decimal midpoint = (first.High + first.Low) / 2m;

        decimal finalUpperBand = midpoint + multiplier * atr;
        decimal finalLowerBand = midpoint - multiplier * atr;

        // Initialize as bearish until price confirms a bullish reversal.
        int direction = -1;
        int previousDirection = -1;

        for (int i = startIndex + 1; i < candles.Count; i++)
        {
            Candle current = candles[i];
            Candle previous = candles[i - 1];

            decimal tr = Math.Max(current.High - current.Low, Math.Max(Math.Abs(current.High - previous.Close), Math.Abs(current.Low - previous.Close)));

            // Wilder ATR smoothing.
            atr = ((atr * (atrPeriod - 1)) + tr) / atrPeriod;

            midpoint = (current.High + current.Low) / 2m;

            decimal basicUpperBand = midpoint + multiplier * atr;
            decimal basicLowerBand = midpoint - multiplier * atr;

            decimal newUpperBand = basicUpperBand < finalUpperBand || previous.Close > finalUpperBand ? basicUpperBand : finalUpperBand;

            decimal newLowerBand = basicLowerBand > finalLowerBand || previous.Close < finalLowerBand ? basicLowerBand : finalLowerBand;

            previousDirection = direction;

            if (direction == -1)
            {
                // Previous trend was bearish.
                direction = current.Close > newUpperBand ? 1 : -1;
            }
            else
            {
                // Previous trend was bullish.
                direction = current.Close < newLowerBand ? -1 : 1;
            }

            finalUpperBand = newUpperBand;
            finalLowerBand = newLowerBand;
        }

        return (direction, previousDirection);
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
