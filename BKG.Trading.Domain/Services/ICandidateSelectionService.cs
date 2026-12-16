using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

public interface ICandidateSelectionService
{
    IReadOnlyCollection<StockSymbol> SelectEligibleSymbols(StockUniverse universe, Portfolio portfolio);
}