using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class ScreeningCandidate
{
    private const int MinimumRequiredCandles = 250;

    public StockSymbol Symbol { get; }

    public Indicators? Indicators { get; private set; }

    public decimal CurrentPrice { get; private set; }

    public bool IsReadyForScreening => Indicators is not null;

    public ScreeningCandidate(StockSymbol symbol, IReadOnlyCollection<Candle> historicalCandles)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        Symbol = symbol;
        RefreshIndicators(historicalCandles);
    }

    private void RefreshIndicators(IReadOnlyCollection<Candle> historicalCandles)
    {
        ValidateHistoricalCandles(historicalCandles);

        var orderedCandles = historicalCandles.OrderBy(x => x.Date).ToList();

        CurrentPrice = orderedCandles[^1].Close;
        Indicators = BuildIndicators(orderedCandles);
    }

    private static void ValidateHistoricalCandles(IReadOnlyCollection<Candle> candles)
    {
        if (candles == null)
            throw new ArgumentNullException(nameof(candles));

        if (candles.Count < MinimumRequiredCandles)
            throw new InvalidOperationException($"At least {MinimumRequiredCandles} candles are required.");
    }

    private static Indicators BuildIndicators(IReadOnlyList<Candle> candles)
    {
        return new Indicators
        {
            DMA20 = 0m,
            DMA50 = 0m,
            DMA100 = 0m,
            DMA200 = 0m,
            RSI = 0m,
            RS = 0m,
            ATR = 0m,
            VolumeRatio = 0m,
            CalculatedOnUtc = DateTime.UtcNow
        };
    }
}