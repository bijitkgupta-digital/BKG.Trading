using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Applications.Facades
{
    public class PurchaseFacade : IPurchaseFacade
    {
        public Task<IReadOnlyCollection<AllocationResult>> GetPurchasePlanAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task PurchaseAsync(string accountId, IReadOnlyCollection<AllocationResult> allocations)
        {
            throw new NotImplementedException();
        }
    }
}
