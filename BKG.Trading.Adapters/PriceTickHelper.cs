namespace BKG.Trading.Adapters;

internal static class PriceTickHelper
{
    public static decimal RoundUpToTick(decimal price, decimal tickSize)
    {
        if (price <= 0)
            throw new ArgumentOutOfRangeException(nameof(price));

        if (tickSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(tickSize));

        return decimal.Ceiling(price / tickSize) * tickSize;
    }

    public static decimal RoundDownToTick(decimal price, decimal tickSize)
    {
        if (price <= 0)
            throw new ArgumentOutOfRangeException(nameof(price));

        if (tickSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(tickSize));

        return decimal.Floor(price / tickSize) * tickSize;
    }
}