namespace BKG.Trading.Domain.Entity;

public sealed record StockPurchasePlan(
    decimal AvailableMargin,
    IReadOnlyCollection<StockPurchaseOption> Options)
{
    public IReadOnlyCollection<RankedSwingStock> RankedStocks { get; init; } = Array.Empty<RankedSwingStock>();

    public string? NoPurchaseReason { get; init; }
}
