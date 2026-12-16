using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Domain.Entities;

public sealed class StockUniverse
{
    private readonly List<StockSymbol> _symbols = [];
    public string Name { get; }
    public IReadOnlyCollection<StockSymbol> Symbols => _symbols.AsReadOnly();
    public int StockCount => _symbols.Count;

    public StockUniverse(string name, IEnumerable<StockSymbol> symbols)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Universe name cannot be empty.", nameof(name));
        ArgumentNullException.ThrowIfNull(symbols);
        Name = name;
        _symbols.AddRange(symbols.Distinct().OrderBy(x => x.Value));
    }
}