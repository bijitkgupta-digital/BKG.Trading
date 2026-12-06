using BKG.Trading.Domain.Contract;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Rules.Swing;

public sealed class SwingEligibilityRule : ISwingEligibilityRule
{
    public bool IsEligible(StockAnalysis analysis)
    {
        return analysis.CMP > analysis.EMA200
            && analysis.EMA20 > analysis.EMA50
            && analysis.EMA50 > analysis.EMA200
            && analysis.RSI > 55m
            && analysis.RSI < 70m
            && analysis.VolumeRatio > 1.5m
            && analysis.BreakoutDistance < 3m;
    }
}
