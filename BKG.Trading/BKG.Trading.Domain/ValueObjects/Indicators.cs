namespace BKG.Trading.Domain.ValueObjects;

public sealed record Indicators
{
    public decimal DMA20 { get; init; }

    public decimal DMA50 { get; init; }

    public decimal DMA100 { get; init; }

    public decimal DMA200 { get; init; }

    public decimal RSI { get; init; }

    public decimal RS { get; init; }

    public decimal ATR { get; init; }

    public decimal VolumeRatio { get; init; }

    public DateTime CalculatedOnUtc { get; init; }
}