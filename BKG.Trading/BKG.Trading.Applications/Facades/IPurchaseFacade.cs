using BKG.Trading.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public interface IPurchaseFacade
    {
        Task<IReadOnlyCollection<AllocationResult>> GetPurchasePlanAsync(string accountId);
        Task PurchaseAsync(string accountId, IReadOnlyCollection<AllocationResult> allocations);
    }
}
