using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Facades
{
    public class PortfolioFacade : IPortfolioFacade
    {
        private readonly IBroker _broker;

        public PortfolioFacade(IBroker broker) => _broker = broker ?? throw new ArgumentNullException(nameof(broker));
        public Task<IReadOnlyCollection<SellTarget>> GetActiveSellTargetsAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            return _broker.GetActiveSellTargetsAsync(accountId);
        }

        public Task<decimal> GetAvailableCashAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            return _broker.GetAvailableMarginAsync(accountId);
        }

        public Task<Portfolio> GetPortfolioAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            return _broker.GetPortfolioAsync(accountId);
        }

        public Task<IReadOnlyCollection<Position>> GetPositionsAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            return _broker.GetPositionsAsync(accountId);
        }
    }
}
