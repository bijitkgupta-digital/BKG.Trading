namespace BKG.Trading.Domain.Entity;

public sealed record StockPurchasePlan(
    decimal AvailableMargin,
    IReadOnlyCollection<StockPurchaseOption> Options)
{
    public IReadOnlyCollection<RankedSwingStock> RankedStocks { get; init; } = Array.Empty<RankedSwingStock>();

    public IReadOnlyCollection<StockPurchasePreview> PurchasePreviews { get; init; } = Array.Empty<StockPurchasePreview>();

    public IReadOnlyCollection<string> ExistingHoldingSymbols { get; init; } = Array.Empty<string>();

    public string? NoPurchaseReason { get; init; }
}
