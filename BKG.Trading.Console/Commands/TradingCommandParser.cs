using BKG.Trading.Domain.Entity;
using System.Globalization;

namespace BKG.Trading.Console.Commands;

public sealed class TradingCommandParser
{
    public bool TryParse(string[] args, out TradingCommandOptions? options)
    {
        options = null;
        if (args.Length < 3)
        {
            return false;
        }

        TradingCommand? command = $"{args[0].ToLowerInvariant()} {args[1].ToLowerInvariant()}" switch
        {
            "stockswing purchase" => TradingCommand.StockSwingPurchase,
            "stockswing set-sell-target" => TradingCommand.StockSwingSetSellTarget,
            "etfaverage purchase" => TradingCommand.EtfAveragePurchase,
            _ => null
        };

        if (!command.HasValue)
        {
            return false;
        }

        string accountId = string.Empty;
        decimal? sellTargetPercentage = null;
        bool hasAccount = false;
        bool hasPercentage = false;

        for (int index = 2; index < args.Length; index++)
        {
            switch (args[index].ToLowerInvariant())
            {
                case "--account":
                    if (hasAccount || index + 1 >= args.Length || !IsValidAccountId(args[index + 1]))
                    {
                        return false;
                    }

                    accountId = args[++index];
                    hasAccount = true;
                    break;

                case "--percentage":
                    if (command != TradingCommand.StockSwingSetSellTarget
                        || hasPercentage
                        || index + 1 >= args.Length)
                    {
                        return false;
                    }

                    string value = args[++index];
                    hasPercentage = true;
                    if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedPercentage)
                        || parsedPercentage < TradingSettings.MinimumSellMarkupPercentage)
                    {
                        return false;
                    }

                    sellTargetPercentage = parsedPercentage;
                    break;

                default:
                    return false;
            }
        }

        if (!hasAccount)
        {
            return false;
        }

        options = new TradingCommandOptions(command.Value, accountId, sellTargetPercentage);
        return true;
    }

    private static bool IsValidAccountId(string accountId)
    {
        return !string.IsNullOrWhiteSpace(accountId)
            && accountId.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');
    }
}
