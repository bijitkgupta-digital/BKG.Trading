using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public sealed class EqualSplitCapitalAllocationService : ICapitalAllocationService
{
    public IReadOnlyCollection<AllocationResult> Allocate(Portfolio portfolio, IReadOnlyCollection<AllocationCandidate> candidates, decimal maximumPositionSize)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPositionSize);

        if (candidates.Count == 0)
            throw new InvalidOperationException("At least one candidate is required.");
        if (portfolio.AvailableCash <= 0)
            throw new InvalidOperationException("Available cash must be greater than zero.");

        var rawAllocation = portfolio.AvailableCash / candidates.Count;
        var cappedAllocation = Math.Round(Math.Min(rawAllocation, maximumPositionSize), 2);

        return [.. candidates.Select(x => new AllocationResult(x, cappedAllocation)).OrderByDescending(x => x.Candidate.Score)];
    }

}