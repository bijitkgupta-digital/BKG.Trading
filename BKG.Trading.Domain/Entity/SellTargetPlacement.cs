namespace BKG.Trading.Domain.Entity;

public sealed record SellTargetPlacement(
    string Symbol,
    decimal Quantity,
    decimal AveragePrice,
    decimal SellTargetPrice,
    string OrderType,
    string OrderId);
