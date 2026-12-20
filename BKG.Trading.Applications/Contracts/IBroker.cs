using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Contracts;

public interface IBroker
{
    Task<decimal> GetAvailableMarginAsync(string accountId);
    Task<IReadOnlyCollection<SellTarget>> GetActiveSellTargetsAsync(string accountId);
    Task<string> PlaceSellGttAsync(string accountId, Position position, decimal sellLimitPrice);
    Task<string> PlaceMarketSellOrderAsync(string accountId, Position position);
    Task PlaceLimitBuyOrderAsync(string accountId, string symbol, int unitsToBuy, decimal triggerPrice);
    Task PlaceMarketBuyOrderAsync(string accountId, string symbol, int unitsToBuy);
    Task<Portfolio> GetPortfolioAsync(string accountId);
    Task<IReadOnlyCollection<Position>> GetPositionsAsync(string accountId);
}
