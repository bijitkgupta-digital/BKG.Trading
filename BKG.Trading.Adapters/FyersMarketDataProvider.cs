using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Adapters;

public sealed class FyersMarketDataProvider : IMarketDataProvider
{
    private readonly FyersClient _fyersClient;
    private readonly IMarketDataProvider _historyProvider;

    public FyersMarketDataProvider(
        FyersClient fyersClient,
        IMarketDataProvider historyProvider)
    {
        _fyersClient = fyersClient;
        _historyProvider = historyProvider;
    }

    public Task<decimal> GetLtpAsync(string symbol)
    {
        return _fyersClient.GetLtpAsync(symbol);
    }

    public Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols)
    {
        return _fyersClient.GetLtpsAsync(symbols);
    }

    public Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300)
    {
        return _historyProvider.GetHistoryAsync(symbol, days);
    }
}
