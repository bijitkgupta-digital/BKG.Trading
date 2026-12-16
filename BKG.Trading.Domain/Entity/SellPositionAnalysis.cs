namespace BKG.Trading.Domain.Entity;

public sealed record SellPositionAnalysis(
    PositionedStock Position,
    IReadOnlyList<Candle> Candles,
    decimal CMP,
    decimal EMA20,
    decimal EMA50,
    decimal EMA200,
    decimal RSI,
    decimal VolumeRatio,
    decimal ProfitPercentage,
    decimal TargetPrice);
