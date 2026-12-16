using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace BKG.Trading.Adapters;

public sealed class YahooMarketDataProvider : IMarketDataProvider
{
    private readonly HttpClient _httpClient;
    private readonly TradingSettings _settings;
    private readonly ILogger<YahooMarketDataProvider> _logger;

    public YahooMarketDataProvider(
        HttpClient httpClient,
        TradingSettings settings,
        ILogger<YahooMarketDataProvider> logger)
    {
        _httpClient = httpClient;
        _settings = settings;
        _logger = logger;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
    }

    public async Task<decimal> GetLtpAsync(string symbol)
    {
        string yahooSymbol = ConvertToYahooSymbol(symbol);
        string url =
            $"{_settings.YahooChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}" +
            $"?interval={Uri.EscapeDataString(_settings.YahooInterval)}&range={Uri.EscapeDataString(_settings.YahooRange)}";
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

    public async Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300)
    {
        try
        {
            string yahooSymbol = string.Equals(symbol, "^NSEI", StringComparison.Ordinal)
                ? symbol
                : ConvertToYahooSymbol(symbol);
            string url = $"{_settings.YahooChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}?range={days}d&interval=1d";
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
            var candles = new List<Candle>();

            for (int i = 0; i < timestamps.GetArrayLength(); i++)
            {
                if (closes[i].ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                candles.Add(new Candle
                {
                    Date = DateTimeOffset.FromUnixTimeSeconds(timestamps[i].GetInt64()).DateTime,
                    Open = opens[i].GetDecimal(),
                    High = highs[i].GetDecimal(),
                    Low = lows[i].GetDecimal(),
                    Close = closes[i].GetDecimal(),
                    Volume = volumes[i].GetInt64()
                });
            }

            await Task.Delay(_settings.BuyOrderPlacementDelayMilliseconds);
            return candles;
        }
        catch
        {
            _logger.LogInformation("Yahoo LTP fetch failed for Symbol - {symbol}", symbol);
            await Task.Delay(3 * _settings.BuyOrderPlacementDelayMilliseconds);
            return [];
        }
    }

    private string ConvertToYahooSymbol(string symbol)
    {
        return $"{symbol}{_settings.YahooExchangeSuffix}";
    }
}
