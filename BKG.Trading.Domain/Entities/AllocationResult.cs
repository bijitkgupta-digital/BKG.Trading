using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class AllocationResult
{
    public StockSymbol Symbol { get; }
    public decimal AllocationAmount { get; }
    public decimal CurrentPrice { get; }
    public int Quantity => CurrentPrice <= 0 ? 0 : (int)Math.Floor(AllocationAmount / CurrentPrice);
    public decimal ActualInvestment => Quantity * CurrentPrice;
    public decimal UnusedAmount => AllocationAmount - ActualInvestment;

    public AllocationResult(StockSymbol symbol, decimal allocationAmount, decimal currentPrice)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(allocationAmount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currentPrice);

        Symbol = symbol;
        AllocationAmount = allocationAmount;
        CurrentPrice = currentPrice;
    }
}