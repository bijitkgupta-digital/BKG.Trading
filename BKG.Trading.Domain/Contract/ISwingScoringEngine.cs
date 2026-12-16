using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Domain.Contract;

public interface ISwingScoringEngine
{
    RankedSwingStock CalculateScore(
        string symbol,
        StockAnalysis analysis,
        IReadOnlyList<decimal> benchmarkCloses);
}
