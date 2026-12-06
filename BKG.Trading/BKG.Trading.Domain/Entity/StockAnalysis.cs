namespace BKG.Trading.Domain.Entity;

public sealed class StockAnalysis
{
    public string Symbol { get; init; } = string.Empty;

    public decimal CMP { get; init; }

    public decimal EMA20 { get; init; }

    public decimal EMA50 { get; init; }

    public decimal EMA200 { get; init; }

    public decimal RSI { get; init; }

    public decimal VolumeRatio { get; init; }

    public decimal BreakoutDistance { get; init; }

    public decimal DayHigh { get; init; }

    public IReadOnlyList<decimal> Closes { get; init; } = Array.Empty<decimal>();
}
