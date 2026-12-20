using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Facades
{
    public interface IPortfolioFacade
    {
        Task<Portfolio> GetPortfolioAsync(string accountId);

        Task<IReadOnlyCollection<Position>> GetPositionsAsync(string accountId);

        Task<decimal> GetAvailableCashAsync(string accountId);

        Task<IReadOnlyCollection<SellTarget>> GetActiveSellTargetsAsync(string accountId);
    }
}
