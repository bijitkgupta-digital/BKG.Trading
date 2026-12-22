using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class Position
{
    public StockSymbol Symbol { get; }
    public int Quantity { get; }
    public decimal AveragePrice { get; }
    public decimal CurrentPrice { get; private set; }
    public decimal InvestedAmount => Quantity * AveragePrice;
    public decimal PresentValue => Quantity * CurrentPrice;
    public decimal GrowthPercentage => InvestedAmount == 0 ? 0 : 100m *(PresentValue - InvestedAmount) / InvestedAmount;
    public bool IsInLoss => ProfitAmount < 0;
    public bool IsInProfit => ProfitAmount > 0;
    public decimal ProfitAmount => PresentValue - InvestedAmount;
    public decimal ProfitPercent => InvestedAmount == 0 ? 0 : (ProfitAmount / InvestedAmount) * 100;
    public decimal? SellTargetPrice { get; set; }
    public decimal? UpwardMovementNeeded => SellTargetPrice.HasValue && CurrentPrice > 0 ? 100m * (SellTargetPrice.Value - CurrentPrice) / CurrentPrice : null;
    public string Recommendation { get; set; } = "Not Evaluated";
    public string? RecommendationReason { get; set; }

    public Position(StockSymbol symbol, int quantity, decimal averagePrice, decimal currentPrice)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        ArgumentOutOfRangeException.ThrowIfNegative(averagePrice);
        ArgumentOutOfRangeException.ThrowIfNegative(currentPrice);

        Symbol = symbol;
        Quantity = quantity;
        AveragePrice = averagePrice;
        CurrentPrice = currentPrice;
    }

    public void UpdateCurrentPrice(decimal currentPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currentPrice);

        CurrentPrice = currentPrice;
    }
}