using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Services;

public sealed class ExistingHoldingExclusionCandidateSelectionService : ICandidateSelectionService
{
    public IReadOnlyCollection<StockSymbol> SelectEligibleSymbols(StockUniverse universe, Portfolio portfolio)
    {
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(portfolio);

        var existingSymbols = portfolio.Positions.Select(p => p.Symbol).ToHashSet();

        return universe.Symbols.Where(symbol => !existingSymbols.Contains(symbol)).ToList();
    }
}