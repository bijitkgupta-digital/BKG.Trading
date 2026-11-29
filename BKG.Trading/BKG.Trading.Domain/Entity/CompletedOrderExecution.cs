namespace BKG.Trading.Domain.Entity;

public sealed record CompletedOrderExecution(
    string OrderId,
    string TradingSymbol,
    decimal AveragePrice,
    decimal FilledQuantity,
    string Product);