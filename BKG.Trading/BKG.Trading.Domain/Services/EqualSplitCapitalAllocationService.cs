using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public sealed class EqualSplitCapitalAllocationService : ICapitalAllocationService
{
    public IReadOnlyCollection<AllocationResult> Allocate(Portfolio portfolio, IReadOnlyCollection<AllocationCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(candidates);
        if (!candidates.Any())
            throw new InvalidOperationException("At least one candidate is required.");
        if (portfolio.AvailableCash <= 0)
            throw new InvalidOperationException("Available cash must be greater than zero.");

        var allocationPerCandidate = Math.Round(portfolio.AvailableCash / candidates.Count, 2);

        return candidates.Select(x => new AllocationResult(x.Symbol, allocationPerCandidate, x.CurrentPrice)).ToList();
    }
}