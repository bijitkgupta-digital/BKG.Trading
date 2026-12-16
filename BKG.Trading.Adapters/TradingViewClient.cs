using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using System.Text.Json;

namespace BKG.Trading.Adapters;

public sealed class TradingViewClient : IPurchaseScreener
{
    private readonly HttpClient _httpClient;
    private readonly TradingSettings _settings;
    private readonly ILogger<TradingViewClient> _logger;
    private readonly TradingViewEligibilityRule _eligibilityRule;

    public TradingViewClient(
        HttpClient httpClient,
        TradingSettings settings,
        ILogger<TradingViewClient> logger,
        TradingViewEligibilityRule eligibilityRule)
    {
        _httpClient = httpClient;
        _settings = settings;
        _logger = logger;
        _eligibilityRule = eligibilityRule;
    }

    public async Task<SwingScreenerResult> GetBuyStockListAsync()
    {
        var payload = BuildSwingStocksV2Payload();

        var response = await _httpClient.PostAsJsonAsync(_settings.TradingView.ScannerEndpointUrl, payload);

        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync();

        IDictionary<string, decimal> stocks = TopRankedStocks(json);
        _logger?.LogInformation("TradingView screener completed. SelectedCount={SelectedCount}", stocks.Count);

        string[] selectedSymbols = stocks
            .OrderByDescending(x => x.Value)
            .Take(_settings.MaximumStockPoolSize)
            .Select(x => x.Key)
            .ToArray();

        string? noSelectionReason = selectedSymbols.Length == 0
            ? "No stock matched the configured TradingView filters."
            : null;

        return new SwingScreenerResult(selectedSymbols, Array.Empty<RankedSwingStock>(), noSelectionReason);
    }    

    private IDictionary<string, decimal> TopRankedStocks(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        JsonElement data = document.RootElement.GetProperty("data");

        List<TradingViewStock> stocks = new();

        foreach (JsonElement row in data.EnumerateArray())
        {
            string tradingViewSymbol = row.GetProperty("s").GetString() ?? string.Empty;

            string symbol =
                tradingViewSymbol.Contains(':')
                    ? tradingViewSymbol.Split(':')[1]
                    : tradingViewSymbol;

            JsonElement values = row.GetProperty("d");

            stocks.Add(new TradingViewStock
            {
                Symbol = symbol,

                ChangePercent = GetDecimalOrNull(values, 1),
                ClosePrice = GetDecimalOrNull(values, 2),
                Atr = GetDecimalOrNull(values, 3),
                Rsi = GetDecimalOrNull(values, 4),
                Sma20 = GetDecimalOrNull(values, 5),
                Sma50 = GetDecimalOrNull(values, 6),
                Sma100 = GetDecimalOrNull(values, 7),
                Sma200 = GetDecimalOrNull(values, 8)
            });
        }

        IEnumerable<TradingViewStock> filteredStocks = stocks.Where(_eligibilityRule.IsEligible);

        return filteredStocks.ToDictionary(
            x => x.Symbol,
            x => x.ChangePercent ?? 0m,
            StringComparer.OrdinalIgnoreCase);
    }
    private static decimal? GetDecimalOrNull(JsonElement values, int index)
    {
        if (values.GetArrayLength() <= index)
            return null;

        JsonElement value = values[index];

        if (value.ValueKind == JsonValueKind.Null)
            return null;

        if (value.ValueKind == JsonValueKind.Number)
            return value.GetDecimal();

        return decimal.TryParse(value.ToString(), out decimal parsed) ? parsed : null;
    }
    private object BuildSwingStocksV2Payload()
    {
        return new
        {
            symbols = new
            {
                query = new { types = Array.Empty<string>() },
                tickers = Array.Empty<string>()
            },
            columns = new[]
            {
                "name",
                "change",
                "close",
                "ATR",
                "RSI",
                "SMA20",
                "SMA50",
                "SMA100",
                "SMA200"
            },
            filter = new object[]
            {
                // NSE only
                new
                {
                    left = "exchange",
                    operation = "equal",
                    right = _settings.TradingView.Exchange
                },
                // Market Cap > 200B INR
                new
                {
                    left = "market_cap_basic",
                    operation = "greater",
                    right = _settings.TradingView.MarketCapMinimum
                }
            }
        };
    }
}
