using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface IMarketDataProvider
{
    Task<decimal> GetLtpAsync(string symbol);

    Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols);

    Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300);
}
