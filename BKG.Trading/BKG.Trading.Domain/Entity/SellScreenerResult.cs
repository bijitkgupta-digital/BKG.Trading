namespace BKG.Trading.Domain.Entity;

public sealed record SellScreenerResult(
    IReadOnlyCollection<string> Symbols,
    IReadOnlyCollection<RankedSellPosition> RankedPositions,
    IReadOnlyCollection<string> ExcludedSymbols,
    string? NoSelectionReason = null);
