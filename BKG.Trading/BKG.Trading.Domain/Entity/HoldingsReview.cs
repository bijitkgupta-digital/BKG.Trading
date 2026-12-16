namespace BKG.Trading.Domain.Entity;

public sealed record HoldingsReview(
    IReadOnlyCollection<string> StockHoldings,
    IReadOnlyCollection<string> ETFHoldings,
    IReadOnlyCollection<PositionedStock> Positions,
    IReadOnlyCollection<ActiveSellTarget> ActiveSellTargets);
