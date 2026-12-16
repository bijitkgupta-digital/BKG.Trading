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
    public decimal ProfitAmount => PresentValue - InvestedAmount;
    public decimal ProfitPercent => InvestedAmount == 0 ? 0 : (ProfitAmount / InvestedAmount) * 100;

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
        if (currentPrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(currentPrice));

        CurrentPrice = currentPrice;
    }
}