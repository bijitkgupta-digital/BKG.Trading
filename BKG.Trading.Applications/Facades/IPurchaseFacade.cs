using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Applications.Facades
{
    public interface IPurchaseFacade
    {
        Task<IReadOnlyCollection<AllocationResult>> GetPurchasePlanAsync(string accountId);
        Task ExecutePurchasePlanAsync(string accountId, IReadOnlyCollection<AllocationResult> allocations);
    }
}
