namespace BKG.Trading.Domain.Entity;

public sealed class FyersSettings
{
    public int MaximumSymbolsPerRequest { get; set; } = 50;
    public int ApiDelayMilliseconds { get; set; } = 1_000;

    public void Validate()
    {
        if (MaximumSymbolsPerRequest <= 0 || ApiDelayMilliseconds < 0)
        {
            throw new InvalidOperationException("Fyers request batch and delay settings are invalid.");
        }
    }
}
