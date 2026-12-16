using BKG.Trading.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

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
