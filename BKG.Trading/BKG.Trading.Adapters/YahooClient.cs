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
            // Fetch benchmark history once so parallel stock evaluations reuse the same data.
            // TODO: Replace this Yahoo ^NSEI history fetch with configured benchmark history when a provider is introduced.
            IReadOnlyList<Candle> niftyCandles = await GetHistoryAsync("^NSEI", useYahooSymbol: true);
            IReadOnlyList<decimal> niftyCloses = niftyCandles.Select(candle => candle.Close).ToList();
            RankedSwingStock?[] rankedStocks = await Task.WhenAll(_settings.SwingStockList.Select(symbol => GetRankedSwingStockAsync(symbol, niftyCloses)));

            RankedSwingStock[] selectedStocks = rankedStocks
                .OfType<RankedSwingStock>()
                .OrderByDescending(stock => stock.Score)
                .Take(_settings.MaximumStockPoolSize)
                .ToArray();

            if (selectedStocks.Length > 0)
            {
                Console.WriteLine();
                Console.WriteLine("SWING STOCK RANKING BREAKDOWN");
                Console.WriteLine(new string('-', 142));
                Console.WriteLine(
                    $"{"SYMBOL",-16} {"TOTAL",7} {"FRESH",7} {"PULLBACK",9} {"REL STR",8} {"EMA20",7} {"VOLUME",7} {"BREAKOUT",9} {"TREND",7} {"MOMENTUM",9} {"RSI",6} {"EMA200",7}");
                Console.WriteLine(new string('-', 142));

                foreach (RankedSwingStock stock in selectedStocks)
                {
                    Console.WriteLine(
                        $"{stock.Symbol,-16} {stock.Score,7:N0} {stock.TrendFreshnessScore,7:N0} {stock.IntradayPullbackScore,9:N0} {stock.RelativeStrengthScore,8:N2} {stock.Ema20DistanceScore,7:N0} {stock.VolumeScore,7:N1} {stock.BreakoutScore,9:N1} {stock.TrendStrengthScore,7:N0} {stock.MomentumScore,9:N0} {stock.RsiScore,6:N0} {stock.Ema200Score,7:N0}");
                }

                Console.WriteLine(new string('-', 142));
            }

            _logger.LogInformation("Swing stock ranking completed. SelectedStockCount={SelectedStockCount}", selectedStocks.Length);

            return selectedStocks.Select(stock => stock.Symbol);
        }

        private async Task<RankedSwingStock?> GetRankedSwingStockAsync(string symbol, IReadOnlyList<decimal> niftyCloses)
        {
            IReadOnlyList<Candle> candles = await GetHistoryAsync(symbol);

            if (candles.Count < 250)
                return null;

            List<decimal> closes = candles.Select(candle => candle.Close).ToList();
            decimal ema20 = CalculateEma(closes, 20);
            decimal ema50 = CalculateEma(closes, 50);
            decimal ema200 = CalculateEma(closes, 200);
            decimal cmp = closes[^1];
            decimal rsi = CalculateRsi(closes);
            decimal volumeRatio = VolumeRatio(candles);
            decimal breakoutDistance = DistanceFrom20DayHigh(candles);

            // Keep the existing screening filters unchanged; scores only affect ranking after eligibility.
            bool valid = cmp > ema200
                && ema20 > ema50
                && ema50 > ema200
                && rsi > 55m
                && rsi < 70m
                && volumeRatio > 1.5m
                && breakoutDistance < 3m;

            if (!valid)
                return null;

            // Yahoo's latest daily candle represents the current session when evaluated intraday.
            decimal dayHigh = candles[^1].High;
            var score = CalculateScore(
                cmp,
                ema20,
                ema50,
                ema200,
                rsi,
                volumeRatio,
                breakoutDistance,
                dayHigh,
                closes,
                niftyCloses);

            return new RankedSwingStock
            {
                Symbol = symbol,
                Score = score.TotalScore,
                TrendFreshnessScore = score.TrendFreshnessScore,
                IntradayPullbackScore = score.IntradayPullbackScore,
                MomentumScore = score.MomentumScore,
                Ema20DistanceScore = score.Ema20DistanceScore,
                TrendStrengthScore = score.TrendStrengthScore,
                RelativeStrengthScore = score.RelativeStrengthScore,
                VolumeScore = score.VolumeScore,
                BreakoutScore = score.BreakoutScore,
                RsiScore = score.RsiScore,
                Ema200Score = score.Ema200Score
            };
        }

        private async Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, int days = 300, bool useYahooSymbol = false)
        {
            try
            {
                string yahooSymbol = useYahooSymbol ? symbol : ConvertToYahooSymbol(symbol);
                var url = $"{_settings.YahooChartEndpoint.TrimEnd('/')}/{Uri.EscapeDataString(yahooSymbol)}?range={days}d&interval=1d";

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
                await Task.Delay(_settings.BuyOrderPlacementDelayMilliseconds);
                return candles;
            }
            catch
            {
                _logger?.LogInformation("Yahoo LTP fetch failed for Symbol - {symbol}", symbol);
                await Task.Delay(3 * _settings.BuyOrderPlacementDelayMilliseconds);
                return [];
            }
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
            decimal currentVolume = candles[^1].Volume;
            decimal averageVolume = candles.TakeLast(20).Sum(candle => (decimal)candle.Volume) / 20m;

            return averageVolume > 0 ? currentVolume / averageVolume : 0m;
        }

        private static decimal DistanceFrom20DayHigh(IReadOnlyList<Candle> candles)
        {
            var currentPrice = candles[^1].Close;
            var high20 = candles.SkipLast(1).TakeLast(20).Max(x => x.High);
            return ((high20 - currentPrice) / high20) * 100;
        }

        private static (
            decimal TrendFreshnessScore,
            decimal IntradayPullbackScore,
            decimal RelativeStrengthScore,
            decimal Ema20DistanceScore,
            decimal VolumeScore,
            decimal BreakoutScore,
            decimal TrendStrengthScore,
            decimal MomentumScore,
            decimal RsiScore,
            decimal Ema200Score,
            decimal TotalScore) CalculateScore(
                decimal cmp,
                decimal ema20,
                decimal ema50,
                decimal ema200,
                decimal rsi,
                decimal volumeRatio,
                decimal breakoutDistance,
                decimal dayHigh,
                IReadOnlyList<decimal> stockCloses,
                IReadOnlyList<decimal> niftyCloses)
        {
            decimal trendFreshnessScore = CalculateTrendFreshnessScore(stockCloses);
            decimal intradayPullbackScore = CalculateIntradayPullbackScore(cmp, dayHigh);
            decimal relativeStrengthScore = CalculateRelativeStrengthScore(stockCloses, niftyCloses);
            decimal ema20DistanceScore = CalculateEma20DistanceScore(cmp, ema20);
            decimal volumeScore = CalculateVolumeScore(volumeRatio);
            decimal breakoutScore = CalculateBreakoutScore(breakoutDistance);
            decimal trendStrengthScore = CalculateTrendStrengthScore(ema20, ema50, ema200);
            decimal momentumScore = CalculateMomentumScore(stockCloses);

            // Retain these legacy diagnostic components, but omit them from the new 110-point ranking total.
            decimal rsiScore = CalculateRsiScore(rsi);
            decimal ema200Score = CalculateEma200Score(cmp, ema200);
            decimal totalScore = trendFreshnessScore
                + intradayPullbackScore
                + relativeStrengthScore
                + ema20DistanceScore
                + volumeScore
                + breakoutScore
                + trendStrengthScore
                + momentumScore;

            return (
                trendFreshnessScore,
                intradayPullbackScore,
                relativeStrengthScore,
                ema20DistanceScore,
                volumeScore,
                breakoutScore,
                trendStrengthScore,
                momentumScore,
                rsiScore,
                ema200Score,
                totalScore);
        }

        private static decimal CalculateTrendFreshnessScore(IReadOnlyList<decimal> closes)
        {
            const int lookbackTradingDays = 5;
            if (closes.Count <= lookbackTradingDays + 20)
                return 0m;

            decimal ema20Today = CalculateEma(closes, 20);
            List<decimal> closesFiveDaysAgo = closes.Take(closes.Count - lookbackTradingDays).ToList();
            decimal ema20FiveDaysAgo = CalculateEma(closesFiveDaysAgo, 20);
            decimal ema50Today = CalculateEma(closes, 50);
            decimal ema50FiveDaysAgo = CalculateEma(closesFiveDaysAgo, 50);

            if (ema20FiveDaysAgo <= 0m || ema50Today <= 0m || ema50FiveDaysAgo <= 0m)
                return 0m;

            // Freshness requires both an accelerating EMA20 and an expanding EMA20/EMA50 spread.
            decimal ema20Acceleration = ((ema20Today - ema20FiveDaysAgo) / ema20FiveDaysAgo) * 100m;
            decimal spreadToday = ((ema20Today - ema50Today) / ema50Today) * 100m;
            decimal spreadFiveDaysAgo = ((ema20FiveDaysAgo - ema50FiveDaysAgo) / ema50FiveDaysAgo) * 100m;
            decimal spreadExpansion = spreadToday - spreadFiveDaysAgo;

            if (ema20Acceleration <= 0m)
                return 0m;

            // Award up to 20 points when the EMA spread has recently started expanding.
            if (spreadExpansion >= 3m) return 20m;
            if (spreadExpansion >= 2m) return 15m;
            if (spreadExpansion >= 1m) return 10m;
            if (spreadExpansion >= 0.5m) return 5m;

            return 0m;
        }

        private static decimal CalculateIntradayPullbackScore(decimal currentPrice, decimal dayHigh)
        {
            if (dayHigh <= 0m || currentPrice <= 0m)
                return 0m;

            decimal pullbackPercent = ((dayHigh - currentPrice) / dayHigh) * 100m;

            // Favor a measured pullback from the session high, avoiding negligible dips and deep weakness.
            if (pullbackPercent >= 1.5m && pullbackPercent < 3m) return 20m;
            if (pullbackPercent >= 0.5m && pullbackPercent < 1.5m) return 15m;
            if (pullbackPercent >= 3m && pullbackPercent <= 4m) return 10m;

            return 0m;
        }

        private static decimal CalculateEma20DistanceScore(decimal cmp, decimal ema20)
        {
            if (ema20 <= 0m)
                return 0m;

            decimal distanceAboveEma20 = ((cmp - ema20) / ema20) * 100m;

            // Favor entries near EMA20; larger extensions receive progressively fewer points.
            if (distanceAboveEma20 >= 0m && distanceAboveEma20 < 2m) return 15m;
            if (distanceAboveEma20 >= 2m && distanceAboveEma20 < 4m) return 10m;
            if (distanceAboveEma20 >= 4m && distanceAboveEma20 <= 6m) return 5m;

            return 0m;
        }

        private static decimal CalculateMomentumScore(IReadOnlyList<decimal> closes)
        {
            if (closes.Count < 6 || closes[^6] <= 0m)
                return 0m;

            decimal fiveDayReturn = ((closes[^1] - closes[^6]) / closes[^6]) * 100m;

            // Reward positive recent momentum but reduce the score for moves above 10% and exclude moves above 15%.
            if (fiveDayReturn >= 5m && fiveDayReturn < 10m) return 10m;
            if (fiveDayReturn >= 2m && fiveDayReturn < 5m) return 5m;
            if (fiveDayReturn >= 10m && fiveDayReturn <= 15m) return 5m;

            return 0m;
        }

        private static decimal CalculateTrendStrengthScore(decimal ema20, decimal ema50, decimal ema200)
        {
            if (ema50 <= 0m || ema200 <= 0m)
                return 0m;

            // Keep EMA alignment strength as a supporting signal capped at 10 points, below freshness in priority.
            decimal trendStrength1 = ((ema20 - ema50) / ema50) * 100m;
            decimal trendStrength2 = ((ema50 - ema200) / ema200) * 100m;

            return ScoreEmaSpread(trendStrength1, 8m, 5m, 3m, 1m)
                + ScoreEmaSpread(trendStrength2, 15m, 10m, 5m, 2m);
        }

        private static decimal ScoreEmaSpread(
            decimal spread,
            decimal highestThreshold,
            decimal secondThreshold,
            decimal thirdThreshold,
            decimal lowestThreshold)
        {
            if (spread >= highestThreshold) return 5m;
            if (spread >= secondThreshold) return 4m;
            if (spread >= thirdThreshold) return 3m;
            if (spread >= lowestThreshold) return 2m;

            return 0m;
        }

        private static decimal CalculateRelativeStrengthScore(
            IReadOnlyList<decimal> stockCloses,
            IReadOnlyList<decimal> niftyCloses)
        {
            // Missing or short Nifty history earns no relative-strength points.
            if (stockCloses.Count < 21 || niftyCloses.Count < 21)
                return 0m;

            decimal stockClose20DaysAgo = stockCloses[^21];
            decimal niftyClose20DaysAgo = niftyCloses[^21];
            if (stockClose20DaysAgo <= 0m || niftyClose20DaysAgo <= 0m)
                return 0m;

            decimal stockReturn20 = ((stockCloses[^1] - stockClose20DaysAgo) / stockClose20DaysAgo) * 100m;
            decimal niftyReturn20 = ((niftyCloses[^1] - niftyClose20DaysAgo) / niftyClose20DaysAgo) * 100m;
            decimal relativeStrength = stockReturn20 - niftyReturn20;

            // Scale the previous relative-strength tiers proportionally to this component's 15-point maximum.
            if (relativeStrength >= 10m) return 15m;
            if (relativeStrength >= 7m) return 11.25m;
            if (relativeStrength >= 5m) return 7.5m;
            if (relativeStrength >= 2m) return 3.75m;

            return 0m;
        }

        private static decimal CalculateVolumeScore(decimal volumeRatio)
        {
            // Volume expansion remains a confirmation signal, scaled to 10 points in the new ranking.
            if (volumeRatio >= 3m) return 10m;
            if (volumeRatio >= 2m) return 7.5m;
            if (volumeRatio >= 1.5m) return 5m;

            return 0m;
        }

        private static decimal CalculateBreakoutScore(decimal breakoutDistance)
        {
            // Preserve breakout proximity ranking while scaling it to the new 10-point allocation.
            if (breakoutDistance <= 0.5m) return 10m;
            if (breakoutDistance <= 1m) return 7.5m;
            if (breakoutDistance <= 2m) return 5m;
            if (breakoutDistance <= 3m) return 2.5m;

            return 0m;
        }

        private static decimal CalculateRsiScore(decimal rsi)
        {
            // Retained for diagnostics; RSI remains an eligibility filter, not a component of the new total.
            if (rsi >= 60m && rsi <= 65m) return 10m;
            if (rsi >= 55m && rsi < 60m) return 8m;
            if (rsi > 65m && rsi <= 70m) return 6m;

            return 0m;
        }

        private static decimal CalculateEma200Score(decimal cmp, decimal ema200)
        {
            if (ema200 <= 0m)
                return 0m;

            // Retained for diagnostics; EMA200 remains an eligibility check, not a component of the new total.
            decimal distanceAbove200 = ((cmp - ema200) / ema200) * 100m;
            if (distanceAbove200 >= 5m && distanceAbove200 < 15m) return 10m;
            if (distanceAbove200 >= 15m && distanceAbove200 < 25m) return 7m;
            if (distanceAbove200 >= 25m && distanceAbove200 <= 35m) return 3m;

            return 0m;
        }
    }
}
