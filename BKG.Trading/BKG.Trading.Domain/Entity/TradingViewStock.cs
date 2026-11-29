namespace BKG.Trading.Domain.Entity;

public sealed record TradingViewStock
{
    public required string Symbol { get; init; }
    public decimal? ChangePercent { get; init; }
    public decimal? ClosePrice { get; init; }
    public decimal? Atr { get; init; }
    public decimal? Rsi { get; init; }
    public decimal? Sma20 { get; init; }
    public decimal? Sma50 { get; init; }
    public decimal? Sma100 { get; init; }
    public decimal? Sma200 { get; init; }
}

