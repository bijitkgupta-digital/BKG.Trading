namespace BKG.Trading.Domain.Entity;

public sealed record PositionedStock(
    string Symbol,
    decimal Quantity,
    decimal AveragePrice,
    decimal LastPrice,
    uint InstrumentToken,
    string Exchange,
    string Product);
