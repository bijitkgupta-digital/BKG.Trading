namespace BKG.Trading.Domain.Entity;

public sealed class KiteAccountSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    public decimal MinimumFundAllotment { get; set; }

    public void Validate(string accountId)
    {
        if (string.IsNullOrWhiteSpace(ApiKey) || string.IsNullOrWhiteSpace(ApiSecret))
        {
            throw new InvalidOperationException($"Kite credentials are not configured for account '{accountId}'.");
        }

        if (MinimumFundAllotment <= 0)
        {
            throw new InvalidOperationException($"MinimumFundAllotment must be greater than zero for account '{accountId}'.");
        }
    }
}
