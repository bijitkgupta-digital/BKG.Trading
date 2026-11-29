using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract
{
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
        Task<CompletedOrderExecution> PlaceMarketBuyOrderAndWaitForCompletionAsync(
            string symbol,
            int unitsToBuy,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            CancellationToken cancellationToken = default);
        Task<CompletedOrderExecution> PlaceLimitBuyOrderAndWaitForCompletionAsync(
            string symbol,
            int unitsToBuy,
            decimal triggerPrice,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            CancellationToken cancellationToken = default);
        Task<string> PlaceSingleSellGttAfterCompletionAsync(
            string buyOrderId,
            decimal sellLimitPrice,
            decimal? triggerPrice = null,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            CancellationToken cancellationToken = default);
    }
}
