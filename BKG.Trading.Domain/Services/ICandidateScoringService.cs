using BKG.Trading.Domain.Entities;
namespace BKG.Trading.Domain.Services;

public interface ICandidateScoringService
{
    decimal CalculateScore(ScreeningCandidate candidate);
}
