using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Rules.Sell;

public sealed class SellEligibilityRule : ISellEligibilityRule
{
    public bool IsEligible(SellPositionAnalysis analysis)
    {
        if (analysis.Position.Quantity <= 0
            || analysis.Position.AveragePrice <= 0
            || analysis.Position.LastPrice <= 0
            || analysis.TargetPrice <= 0
            || analysis.Candles.Count < 250)
        {
            return false;
        }

        return analysis.ProfitPercentage >= 1.57m
            || analysis.CMP < analysis.EMA20
            || analysis.EMA20 < analysis.EMA50
            || analysis.RSI > 70m;
    }
}
