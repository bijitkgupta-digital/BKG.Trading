using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Applications.Contracts;

public interface ITradingApplicationFacade
{
    Task AuthenticateAsync(string accountId, Func<string, string?> promptForInput);
    void ClearCachedAccessTokens(string accountId);
    Task<decimal> GetAvailableMarginAsync(string? accountId = null);
    Task<IReadOnlyCollection<string>> GetStockHoldingsAsync(string? accountId = null);
    Task<IReadOnlyCollection<string>> GetETFHoldingsAsync(string? accountId = null);
    Task<IReadOnlyCollection<PositionedStock>> GetPositionsAsync(string? accountId = null);
    Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync(string? accountId = null);
    Task<HoldingsReview> GetHoldingsReviewAsync(string? accountId = null);
    Task<IReadOnlyList<ETF>> GetETFsAsync(string? accountId = null);
    Task<IDictionary<string, decimal>> GetQuotesAsync(IEnumerable<string> symbols, string? accountId = null);
    Task<StockPurchasePlan> GetStockPurchasePlanAsync(string? accountId = null);
    Task<StockPurchaseResult> PurchaseStockAsync(IReadOnlyCollection<StockPurchaseOption> options, string? accountId = null);
    Task<SellScreenerResult> GetSellRankingAsync(decimal percentage, string? accountId = null);
    Task<SellTargetScreeningResult> GetSellableStocksAsync(decimal percentage, string? accountId = null);
    Task<IReadOnlyCollection<SellTargetOption>> GetSellTargetOptionsAsync(decimal percentage, string? accountId = null);
    Task<IReadOnlyCollection<SellTargetPlacement>> SetSellTargetsAsync(IReadOnlyCollection<SellTargetOption> options, decimal percentage, string? accountId = null);
    Task<ETFPurchaseResult> PurchaseETFAsync(string? accountId = null);
}
