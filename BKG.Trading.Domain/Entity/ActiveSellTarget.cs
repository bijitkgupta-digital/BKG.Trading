namespace BKG.Trading.Domain.Entity;

public sealed record ActiveSellTarget(
    string Symbol,
    decimal SellPrice,
    string TriggerId);
