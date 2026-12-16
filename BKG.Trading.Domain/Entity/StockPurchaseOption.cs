namespace BKG.Trading.Domain.Entity;

public sealed record StockPurchaseOption(
    string Symbol,
    decimal Ltp,
    int UnitsToPurchase,
    decimal CapitalAllocation);
