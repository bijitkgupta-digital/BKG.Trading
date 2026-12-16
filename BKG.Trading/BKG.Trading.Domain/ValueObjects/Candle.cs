namespace BKG.Trading.Domain.ValueObjects;

public sealed record Candle
(
    DateOnly Date,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    long Volume
);