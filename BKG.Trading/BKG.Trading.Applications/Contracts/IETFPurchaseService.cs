using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Applications.Contracts
{
    public interface IETFPurchaseService
    {
        Task<ETFPurchaseResult> ExecuteAsync();
    }
}
