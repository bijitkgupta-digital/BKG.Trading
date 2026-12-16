using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public interface ISalesFacade
    {
        Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId);

        Task MarketSellAsync(string accountId, IReadOnlyCollection<Position> positions);

        Task<IReadOnlyCollection<SellTarget>> GetSellTargetsAsync(string accountId);

        Task<decimal?> GetSellTargetAsync(string accountId, Position position);

        Task SetSellTargetAsync(string accountId, Position position);

        Task<int> SetMissingSellTargetsAsync(string accountId);
    }


}
