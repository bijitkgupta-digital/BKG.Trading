using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Entity;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public class PortfolioFacade : IPortfolioFacade
    {
        public Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task<decimal> GetAvailableCashAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task<Portfolio> GetPortfolioAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyCollection<Position>> GetPositionsAsync(string accountId)
        {
            throw new NotImplementedException();
        }
    }
}
