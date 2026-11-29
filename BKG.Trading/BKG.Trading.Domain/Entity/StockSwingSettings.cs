namespace BKG.Trading.Domain.Entity;

public sealed class StockSwingSettings
{
    public decimal MinimumFundAllotment { get; set; }

    public void Validate()
    {
        if (MinimumFundAllotment <= 0)
        {
            throw new InvalidOperationException("Account MinimumFundAllotment must be greater than zero.");
        }
    }
}
