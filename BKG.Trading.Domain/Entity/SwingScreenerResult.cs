namespace BKG.Trading.Domain.Entity;

public sealed record SwingScreenerResult(
    IReadOnlyCollection<string> Symbols,
    IReadOnlyCollection<RankedSwingStock> RankedStocks,
    string? NoSelectionReason = null);
