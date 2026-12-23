using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
namespace BKG.Trading.Domain.Services;

public interface ISellSignalService
{
    SellSignal Evaluate(Position position, ScreeningCandidate candidate, SellScreeningOptions options);
}
