namespace BKG.Trading.Adapters;

public sealed class YahooMarketDataOptions
{
    public string ChartEndpoint { get; set; } = "https://query1.finance.yahoo.com/v8/finance/chart";
    public string ExchangeSuffix { get; set; } = ".NS";
    public string QuoteInterval { get; set; } = "1m";
    public string QuoteRange { get; set; } = "1d";
}