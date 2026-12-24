namespace BKG.Trading.Domain.Entities;

public sealed class AllocationResult
{
    public ScreeningCandidate Candidate { get; }
    public decimal AllocationAmount { get; }
    public int Quantity => Candidate.CurrentPrice <= 0 ? 0 : (int)Math.Floor(AllocationAmount / Candidate.CurrentPrice);
    public decimal ActualInvestment => Quantity * Candidate.CurrentPrice;
    public decimal UnusedAmount => AllocationAmount - ActualInvestment;

    public AllocationResult(ScreeningCandidate candidate, decimal allocationAmount)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(allocationAmount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(candidate.CurrentPrice);

        Candidate = candidate;
        AllocationAmount = allocationAmount;
    }
}