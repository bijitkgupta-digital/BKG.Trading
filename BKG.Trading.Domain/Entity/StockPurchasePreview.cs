namespace BKG.Trading.Domain.Entity;

public sealed record StockPurchasePreview(
    string Symbol,
    decimal? Ltp,
    int? UnitsToPurchase,
    decimal? CapitalAllocation,
    string? DisabledReason);
