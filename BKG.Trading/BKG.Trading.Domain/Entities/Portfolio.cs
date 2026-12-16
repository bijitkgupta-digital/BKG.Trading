namespace BKG.Trading.Domain.Entities;

public sealed class Portfolio
{
    private readonly List<Position> _positions = [];

    public decimal AvailableCash { get; private set; }

    public IReadOnlyCollection<Position> Positions => _positions.AsReadOnly();

    public decimal InvestedAmount => _positions.Sum(x => x.InvestedAmount);

    public decimal PresentValue => _positions.Sum(x => x.PresentValue);

    public decimal ProfitAmount => PresentValue - InvestedAmount;

    public Portfolio(decimal availableCash)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableCash);

        AvailableCash = availableCash;
    }

    public void UpdateAvailableCash(decimal availableCash)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableCash);

        AvailableCash = availableCash;
    }

    public void ReplacePositions(IEnumerable<Position> positions)
    {
        if (positions == null)
            throw new ArgumentNullException(nameof(positions));

        _positions.Clear();

        _positions.AddRange(positions);
    }
}