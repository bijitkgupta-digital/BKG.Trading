using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace BKG.Trading.Adapters
{
    public class YahooClient : ILTPProvider, IScreener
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
            string yahooSymbol = ConvertToYahooSymbol(symbol);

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

        private string ConvertToYahooSymbol(string symbol)
        {
            return $"{symbol}{_settings.YahooExchangeSuffix}";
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

        public async Task<IEnumerable<string>> GetSwingStockListAsync()
        {
            var rankedStocks = new List<RankedSwingStock>();

            foreach (var symbol in _settings.SwingStockList)
            {
                var candles = await GetHistoryAsync(symbol);

                if (candles.Count < 250)
                    continue;

                var closes = candles.Select(x => x.Close).ToList();

                var ema20 = CalculateEma(closes, 20);

                var ema50 = CalculateEma(closes, 50);

                var ema200 = CalculateEma(closes, 200);

                var cmp = closes[^1];

                var rsi = CalculateRsi(closes);

                var volumeRatio = VolumeRatio(candles);

                var breakoutDistance = DistanceFrom20DayHigh(candles);

                var valid = cmp > ema200 && ema20 > ema50 && ema50 > ema200 && rsi > 55 && rsi < 70 && volumeRatio > 1.5m && breakoutDistance < 3m;

                if (!valid)
                    continue;

                rankedStocks.Add(new RankedSwingStock
                {
                    Symbol = symbol,
                    Score = CalculateScore(cmp, ema20, ema50, ema200, rsi, volumeRatio, breakoutDistance),
                    ChangePercent = ChangePercent(candles)
                });
            }

            return rankedStocks.OrderByDescending(x => x.Score).Take(_settings.MaximumStockPoolSize).Select(x => x.Symbol);
        }

        private async Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300)
        {
            var url = $"{_settings.YahooChartEndpoint.TrimEnd('/')}/{ConvertToYahooSymbol(symbol)}?range={days}d&interval=1d";

            using var response = await _httpClient.GetAsync(url);

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(json);

            var result = doc.RootElement.GetProperty("chart").GetProperty("result")[0];

            var timestamps = result.GetProperty("timestamp");

            var quote = result.GetProperty("indicators").GetProperty("quote")[0];

            var opens = quote.GetProperty("open");
            var highs = quote.GetProperty("high");
            var lows = quote.GetProperty("low");
            var closes = quote.GetProperty("close");
            var volumes = quote.GetProperty("volume");

            var candles = new List<Candle>();

            for (int i = 0; i < timestamps.GetArrayLength(); i++)
            {
                if (closes[i].ValueKind == JsonValueKind.Null)
                    continue;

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

            return candles;
        }

        private static decimal CalculateEma(IReadOnlyList<decimal> closes, int period)
        {
            var multiplier = 2m / (period + 1);

            decimal ema = closes.Take(period).Average();

            for (int i = period; i < closes.Count; i++)
            {
                ema = ((closes[i] - ema) * multiplier) + ema;
            }

            return ema;
        }

        private static decimal CalculateRsi(IReadOnlyList<decimal> closes, int period = 14)
        {
            decimal gain = 0;
            decimal loss = 0;

            for (int i = closes.Count - period; i < closes.Count; i++)
            {
                var diff = closes[i] - closes[i - 1];

                if (diff > 0)
                    gain += diff;
                else
                    loss += Math.Abs(diff);
            }

            if (loss == 0)
                return 100;

            var rs = (gain / period) / (loss / period);

            return 100 - (100 / (1 + rs));
        }

        private static decimal VolumeRatio(IReadOnlyList<Candle> candles)
        {
            var currentVolume = candles[^1].Volume;

            var avgVolume = candles.TakeLast(20).Average(x => x.Volume);

            return currentVolume / (decimal)avgVolume;
        }

        private static decimal DistanceFrom20DayHigh(IReadOnlyList<Candle> candles)
        {
            var currentPrice = candles[^1].Close;
            var high20 = candles.SkipLast(1).TakeLast(20).Max(x => x.High);
            return ((high20 - currentPrice) / high20) * 100;
        }

        private static decimal ChangePercent(IReadOnlyList<Candle> candles)
        {
            var today = candles[^1].Close;
            var yesterday = candles[^2].Close;
            return ((today - yesterday) / yesterday) * 100;
        }

        private static decimal CalculateScore(decimal cmp, decimal ema20, decimal ema50, decimal ema200, decimal rsi, decimal volumeRatio, decimal breakoutDistance)
        {
            decimal score = 0;

            // ==============================
            // EMA Strength (25)
            // ==============================

            var distanceAbove200 = ((cmp - ema200) / ema200) * 100m;

            if (distanceAbove200 >= 20m)
            {
                score += 25;
            }
            else if (distanceAbove200 >= 15m)
            {
                score += 20;
            }
            else if (distanceAbove200 >= 10m)
            {
                score += 15;
            }
            else if (distanceAbove200 >= 5m)
            {
                score += 10;
            }

            // ==============================
            // RSI (20)
            // ==============================

            if (rsi >= 60m && rsi <= 65m)
            {
                score += 20;
            }
            else if (rsi >= 55m && rsi < 60m)
            {
                score += 15;
            }
            else if (rsi > 65m && rsi <= 70m)
            {
                score += 10;
            }

            // ==============================
            // Volume Expansion (30)
            // ==============================

            if (volumeRatio >= 3m)
            {
                score += 30;
            }
            else if (volumeRatio >= 2m)
            {
                score += 25;
            }
            else if (volumeRatio >= 1.5m)
            {
                score += 20;
            }

            // ==============================
            // Distance From 20 Day High (25)
            // ==============================

            if (breakoutDistance <= 0.5m)
            {
                score += 25;
            }
            else if (breakoutDistance <= 1m)
            {
                score += 20;
            }
            else if (breakoutDistance <= 2m)
            {
                score += 15;
            }
            else if (breakoutDistance <= 3m)
            {
                score += 10;
            }

            return Math.Round(score, 2);
        }
    }
}
