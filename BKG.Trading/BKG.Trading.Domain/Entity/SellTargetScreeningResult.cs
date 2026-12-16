namespace BKG.Trading.Domain.Entity;

public sealed record SellTargetScreeningResult(
    SellScreenerResult Screening,
    IReadOnlyCollection<SellTargetOption> SellTargets);
