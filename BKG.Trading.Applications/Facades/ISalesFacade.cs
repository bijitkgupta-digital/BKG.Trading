using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Facades
{
    public interface ISalesFacade
    {
        Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId);
        Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId, IReadOnlyCollection<Position> positions);
        Task MarketSellAsync(string accountId, IReadOnlyCollection<Position> positions);
        Task<IReadOnlyCollection<SellTarget>> GetSellTargetsAsync(string accountId);
        Task<decimal?> GetSellTargetAsync(string accountId, Position position);
        Task SetSellTargetAsync(string accountId, Position position, decimal targetPercentage = 1.57m);
        Task<int> SetSellTargetsAsync(string accountId, decimal targetPercentage = 1.57m);
        Task<int> SetSellTargetsAsync(string accountId, IReadOnlyCollection<Position> positions, decimal targetPercentage = 1.57m);
    }


}
