using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.ValueObjects
{
    public sealed record SellSignal(Position Position, bool? ShouldSell, string Reason);
}
