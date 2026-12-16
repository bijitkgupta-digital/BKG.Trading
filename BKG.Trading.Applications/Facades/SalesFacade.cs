using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public class SalesFacade : ISalesFacade
    {
        public Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task<decimal?> GetSellTargetAsync(string accountId, Position position)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyCollection<SellTarget>> GetSellTargetsAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task MarketSellAsync(string accountId, IReadOnlyCollection<Position> positions)
        {
            throw new NotImplementedException();
        }

        public Task<int> SetMissingSellTargetsAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task SetSellTargetAsync(string accountId, Position position)
        {
            throw new NotImplementedException();
        }
    }
}
