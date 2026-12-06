using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface IScreener
{
    Task<SwingScreenerResult> GetSwingStockListAsync();
}
