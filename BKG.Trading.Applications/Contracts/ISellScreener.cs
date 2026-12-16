using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Applications.Contracts;

public interface ISellScreener
{
    Task<SellScreenerResult> GetSellStockListAsync(decimal percentage);
}
