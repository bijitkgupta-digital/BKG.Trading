namespace BKG.Trading.Domain.Entity;

public sealed class TradingSettings
{
    public const decimal MinimumSellMarkupPercentage = 1.57m;

    public int MaximumStockPoolSize { get; set; } = 20;
    public decimal MinimumSwingScore { get; set; } = 80m;
    public decimal MinimumEtfMargin { get; set; } = 100m;
    public decimal PreferredPositionSize { get; set; }
    public string BuyOrderType { get; set; } = "Market";
    public string PriceProvider { get; set; } = "Yahoo";
    public decimal SellTargetPercentage { get; set; } = 1.57m;
    public decimal SellPriceTickSize { get; set; } = 0.10m;
    public int BuyOrderPlacementDelayMilliseconds { get; set; } = 1_000;
    public int OrderCompletionTimeoutSeconds { get; set; } = 600;
    public int OrderStatusPollIntervalSeconds { get; set; } = 2;
    public decimal LimitOrderPriceBufferMultiplier { get; set; } = 1.0025m;
    public decimal LimitOrderTickSize { get; set; } = 0.10m;
    public bool KiteDebug { get; set; }
    public string? BrokerTokenCacheDirectory { get; set; }
    public string YahooChartEndpoint { get; set; } = "https://query1.finance.yahoo.com/v8/finance/chart";
    public string YahooExchangeSuffix { get; set; } = ".NS";
    public string YahooInterval { get; set; } = "1m";
    public string YahooRange { get; set; } = "1d";
    public FyersSettings Fyers { get; set; } = new();
    public TradingViewSettings TradingView { get; set; } = new();
    public IReadOnlyList<string> SwingStockList { get; init; } = [];

    public string GetBrokerTokenCacheDirectory()
    {
        if (string.IsNullOrWhiteSpace(BrokerTokenCacheDirectory))
        {
            return Path.GetFullPath(AppContext.BaseDirectory);
        }

        if (!Path.IsPathRooted(BrokerTokenCacheDirectory))
        {
            throw new InvalidOperationException("Trading:BrokerTokenCacheDirectory must be an absolute path when configured.");
        }

        return Path.GetFullPath(BrokerTokenCacheDirectory);
    }

    public void Validate()
    {
        if (MaximumStockPoolSize <= 0)
        {
            throw new InvalidOperationException("Trading:MaximumStockPoolSize must be greater than zero.");
        }

        if (MinimumEtfMargin < 0)
        {
            throw new InvalidOperationException("Trading:MinimumEtfMargin cannot be negative.");
        }

        if (PreferredPositionSize <= 0)
        {
            throw new InvalidOperationException("Trading:PreferredPositionSize must be greater than zero.");
        }

        if (!string.Equals(BuyOrderType, "Market", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(BuyOrderType, "Limit", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Trading:BuyOrderType must be either Market or Limit.");
        }

        if (!string.Equals(PriceProvider, "Yahoo", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(PriceProvider, "Fyers", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Trading:PriceProvider must be either Yahoo or Fyers.");
        }

        if (SellTargetPercentage < MinimumSellMarkupPercentage)
        {
            throw new InvalidOperationException($"Trading:SellTargetPercentage must be at least {MinimumSellMarkupPercentage:N2}%.");
        }

        if (SellPriceTickSize <= 0 || LimitOrderTickSize <= 0)
        {
            throw new InvalidOperationException("Trading price tick sizes must be greater than zero.");
        }

        if (BuyOrderPlacementDelayMilliseconds < 0
            || OrderCompletionTimeoutSeconds <= 0
            || OrderStatusPollIntervalSeconds <= 0)
        {
            throw new InvalidOperationException("Trading order delay and timeout settings must be valid positive values.");
        }

        if (LimitOrderPriceBufferMultiplier < 1)
        {
            throw new InvalidOperationException("Trading:LimitOrderPriceBufferMultiplier must be at least 1.");
        }

        if (string.IsNullOrWhiteSpace(YahooChartEndpoint)
            || string.IsNullOrWhiteSpace(YahooExchangeSuffix)
            || string.IsNullOrWhiteSpace(YahooInterval)
            || string.IsNullOrWhiteSpace(YahooRange))
        {
            throw new InvalidOperationException("Trading Yahoo quote settings cannot be empty.");
        }

        Fyers.Validate();
        TradingView.Validate();
    }
}

public sealed class TradingViewSettings
{
    public string ScannerEndpointUrl { get; set; } = "https://scanner.tradingview.com/india/scan";
    public string Exchange { get; set; } = "NSE";
    public decimal AtrPercentMinimum { get; set; } = 1.6m;
    public decimal AtrPercentMaximum { get; set; } = 3.8m;
    public decimal ChangePercentMinimum { get; set; } = -3.5m;
    public decimal ChangePercentMaximum { get; set; } = 1m;
    public decimal PriceAboveSma200PercentMinimum { get; set; } = 3m;
    public decimal PriceAboveSma200PercentMaximum { get; set; } = 20m;
    public decimal MarketCapMinimum { get; set; } = 200_000_000_000m;
    public decimal RsiMaximum { get; set; } = 70m;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ScannerEndpointUrl) || string.IsNullOrWhiteSpace(Exchange))
        {
            throw new InvalidOperationException("Trading:TradingView endpoint and exchange settings are required.");
        }

        if (AtrPercentMinimum > AtrPercentMaximum
            || ChangePercentMinimum > ChangePercentMaximum
            || PriceAboveSma200PercentMinimum > PriceAboveSma200PercentMaximum
            || MarketCapMinimum < 0
            || RsiMaximum <= 0)
        {
            throw new InvalidOperationException("Trading:TradingView filter ranges are invalid.");
        }
    }
}
