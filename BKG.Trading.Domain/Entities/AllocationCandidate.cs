using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class AllocationCandidate
{
    public StockSymbol Symbol { get; }
    public decimal Score { get; }
    public decimal CurrentPrice { get; }
    public decimal? RiskScore { get; }

    public AllocationCandidate(StockSymbol symbol, decimal score, decimal currentPrice, decimal? riskScore = null)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfNegative(score);
        ArgumentOutOfRangeException.ThrowIfNegative(currentPrice);
        if (riskScore.HasValue && riskScore.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(riskScore));

        Symbol = symbol;
        Score = score;
        CurrentPrice = currentPrice;
        RiskScore = riskScore;
    }
}