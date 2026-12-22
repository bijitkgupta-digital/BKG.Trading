using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Contracts;

public interface IMarketDataProvider
{
    Task<decimal> GetLtpAsync(string symbol);
    Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols);
    Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300);
}
