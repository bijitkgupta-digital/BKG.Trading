using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface ISellEligibilityRule
{
    bool IsEligible(SellPositionAnalysis analysis);
}
