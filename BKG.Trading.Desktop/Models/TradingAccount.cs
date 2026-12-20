namespace BKG.Trading.Desktop.Models;

public sealed record TradingAccount(string AccountId, string DisplayName, string ApiKey)
{
    public override string ToString() => DisplayName;
}