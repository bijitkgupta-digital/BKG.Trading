using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Applications.Contracts;

public interface IBroker
{
    Task<decimal> GetAvailableMarginAsync();
    Task<IEnumerable<string>> GetExistingStockHoldings();
    Task<IEnumerable<string>> GetExistingETFHoldings();
    Task<IReadOnlyCollection<PositionedStock>> GetPositionedStocksAsync();
    Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync();
    Task<string> PlaceSellGttAsync(PositionedStock position, decimal sellLimitPrice);
    Task<string> PlaceMarketSellOrderAsync(PositionedStock position);
    Task PlaceLimitBuyOrderAsync(string symbol, int unitsToBuy, decimal triggerPrice);
    Task PlaceMarketBuyOrderAsync(string symbol, int unitsToBuy);
}
