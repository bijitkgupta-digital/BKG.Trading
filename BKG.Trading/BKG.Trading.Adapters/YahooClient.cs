using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace BKG.Trading.Adapters
{
    public class YahooClient : ILTPProvider
    {
        private readonly HttpClient _httpClient;
        private readonly TradingSettings _settings;
        private readonly ILogger<YahooClient> _logger;

        public YahooClient(HttpClient httpClient, TradingSettings settings, ILogger<YahooClient> logger)
        {
            _httpClient = httpClient;
            _settings = settings;
            _logger = logger;
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        }
        public async Task<decimal> FetchLTPAsync(string symbol)
        {
            string yahooSymbol = $"{symbol}{_settings.YahooExchangeSuffix}";

            string url =
                $"{_settings.YahooChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}" +
                $"?interval={Uri.EscapeDataString(_settings.YahooInterval)}&range={Uri.EscapeDataString(_settings.YahooRange)}";

            string json = await _httpClient.GetStringAsync(url);

            using JsonDocument doc = JsonDocument.Parse(json);

            return doc.RootElement
                      .GetProperty("chart")
                      .GetProperty("result")[0]
                      .GetProperty("meta")
                      .GetProperty("regularMarketPrice")
                      .GetDecimal();
        }
        public async Task<IDictionary<string, decimal>> FetchLTPAsync(IEnumerable<string> symbols)
        {
            ArgumentNullException.ThrowIfNull(symbols);

            var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            foreach (var symbol in symbols.Distinct())
            {
                result[symbol] = await FetchLTPAsync(symbol);
            }

            _logger?.LogInformation("Yahoo LTP fetch completed. SymbolCount={SymbolCount}", result.Count);

            return result;
        }
    }
}
