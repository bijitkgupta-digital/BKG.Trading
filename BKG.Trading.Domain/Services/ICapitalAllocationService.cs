using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.Services;

public interface ICapitalAllocationService
{
    IReadOnlyCollection<AllocationResult> Allocate(Portfolio portfolio, IReadOnlyCollection<ScreeningCandidate> candidates, decimal maximumPositionSize);
}