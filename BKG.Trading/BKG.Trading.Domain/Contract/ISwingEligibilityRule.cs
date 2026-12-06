using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface ISwingEligibilityRule
{
    bool IsEligible(StockAnalysis analysis);
}
