using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
namespace BKG.Trading.Domain.Services;

public interface ICandidateScoringService
{
    decimal CalculateScore(ScreeningCandidate candidate, BuyScreeningOptions options);
}
