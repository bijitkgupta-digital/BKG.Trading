namespace BKG.Trading.Console.Commands;

public enum TradingCommand
{
    EtfAveragePurchase,
    StockSwingPurchase,
    StockSwingSetSellTarget
}

public sealed record TradingCommandOptions(
    TradingCommand Command,
    string AccountId,
    decimal? SellTargetPercentage);
