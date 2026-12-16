namespace BKG.Trading.Domain.Entity;

public sealed record SellTargetOption(
    PositionedStock Position,
    decimal SellTargetPrice,
    bool IsMarketSell)
{
    public string OrderType => IsMarketSell ? "Market Sell" : "New GTT";
}
