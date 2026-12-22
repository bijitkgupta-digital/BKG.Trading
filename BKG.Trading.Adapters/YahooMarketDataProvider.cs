using BKG.Trading.Applications.Contracts;
using Domain = BKG.Trading.Domain;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace BKG.Trading.Adapters;

public sealed class YahooMarketDataProvider : IMarketDataProvider
{
    private readonly HttpClient _httpClient;
    private readonly YahooMarketDataOptions _options;
    private readonly ILogger<YahooMarketDataProvider> _logger;

    public YahooMarketDataProvider(HttpClient httpClient, YahooMarketDataOptions options, ILogger<YahooMarketDataProvider> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
    }

    public async Task<decimal> GetLtpAsync(string symbol)
    {
        string yahooSymbol = ConvertToYahooSymbol(symbol);
        string url =
            $"{_options.ChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}" +
            $"?interval={Uri.EscapeDataString(_options.QuoteInterval)}&range={Uri.EscapeDataString(_options.QuoteRange)}";
        string json = await _httpClient.GetStringAsync(url);

        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement
            .GetProperty("chart")
            .GetProperty("result")[0]
            .GetProperty("meta")
            .GetProperty("regularMarketPrice")
            .GetDecimal();
    }

    public async Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);

        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (string symbol in symbols.Distinct())
        {
            result[symbol] = await GetLtpAsync(symbol);
        }

        _logger.LogInformation("Yahoo LTP fetch completed. SymbolCount={SymbolCount}", result.Count);
        return result;
    }

    public async Task<IReadOnlyList<Domain.ValueObjects.Candle>> GetHistoryAsync(string symbol, int days = 300)
    {
        try
        {
            string yahooSymbol = string.Equals(symbol, "^NSEI", StringComparison.Ordinal) ? symbol : ConvertToYahooSymbol(symbol);
            string url = $"{_options.ChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}?range={days}d&interval=1d";
            using HttpResponseMessage response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync();

            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement result = document.RootElement.GetProperty("chart").GetProperty("result")[0];
            JsonElement timestamps = result.GetProperty("timestamp");
            JsonElement quote = result.GetProperty("indicators").GetProperty("quote")[0];
            JsonElement opens = quote.GetProperty("open");
            JsonElement highs = quote.GetProperty("high");
            JsonElement lows = quote.GetProperty("low");
            JsonElement closes = quote.GetProperty("close");
            JsonElement volumes = quote.GetProperty("volume");
            var candles = new List<Domain.ValueObjects.Candle>();

            for (int i = 0; i < timestamps.GetArrayLength(); i++)
            {
                if (closes[i].ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                candles.Add(new Domain.ValueObjects.Candle
                (
                    DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(timestamps[i].GetInt64()).UtcDateTime),
                    opens[i].GetDecimal(),
                    highs[i].GetDecimal(),
                    lows[i].GetDecimal(),
                    closes[i].GetDecimal(),
                    volumes[i].GetInt64()
                ));
            }

            return candles;
        }
        catch
        {
            _logger.LogWarning("Yahoo historical data retrieval failed for - {symbol}", symbol);
            return [];
        }
    }

    private string ConvertToYahooSymbol(string symbol)
    {
        return $"{symbol}{_options.ExchangeSuffix}";
    }
}
