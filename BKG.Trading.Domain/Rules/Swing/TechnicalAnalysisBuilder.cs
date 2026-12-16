using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Rules.Swing;

public sealed class TechnicalAnalysisBuilder
{
    public StockAnalysis Build(string symbol, IReadOnlyList<Candle> candles)
    {
        List<decimal> closes = candles.Select(candle => candle.Close).ToList();

        return new StockAnalysis
        {
            Symbol = symbol,
            CMP = closes[^1],
            EMA20 = CalculateEma(closes, 20),
            EMA50 = CalculateEma(closes, 50),
            EMA200 = CalculateEma(closes, 200),
            RSI = CalculateRsi(closes),
            VolumeRatio = CalculateVolumeRatio(candles),
            BreakoutDistance = CalculateDistanceFrom20DayHigh(candles),
            DayHigh = candles[^1].High,
            Closes = closes
        };
    }

    public decimal CalculateEma(IReadOnlyList<decimal> closes, int period)
    {
        var multiplier = 2m / (period + 1);
        decimal ema = closes.Take(period).Average();

        for (int i = period; i < closes.Count; i++)
        {
            ema = ((closes[i] - ema) * multiplier) + ema;
        }

        return ema;
    }

    private static decimal CalculateRsi(IReadOnlyList<decimal> closes, int period = 14)
    {
        decimal gain = 0;
        decimal loss = 0;

        for (int i = closes.Count - period; i < closes.Count; i++)
        {
            var diff = closes[i] - closes[i - 1];

            if (diff > 0)
            {
                gain += diff;
            }
            else
            {
                loss += Math.Abs(diff);
            }
        }

        if (loss == 0)
        {
            return 100;
        }

        var rs = (gain / period) / (loss / period);
        return 100 - (100 / (1 + rs));
    }

    private static decimal CalculateVolumeRatio(IReadOnlyList<Candle> candles)
    {
        decimal currentVolume = candles[^1].Volume;
        decimal averageVolume = candles.TakeLast(20).Sum(candle => (decimal)candle.Volume) / 20m;

        return averageVolume > 0 ? currentVolume / averageVolume : 0m;
    }

    private static decimal CalculateDistanceFrom20DayHigh(IReadOnlyList<Candle> candles)
    {
        decimal currentPrice = candles[^1].Close;
        decimal high20 = candles.SkipLast(1).TakeLast(20).Max(candle => candle.High);
        return ((high20 - currentPrice) / high20) * 100;
    }
}
