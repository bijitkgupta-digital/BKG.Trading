using BKG.Trading.Domain.Entities;

namespace BKG.Trading.Domain.ValueObjects
{
    public sealed record SellTarget
    (
        Position Position,
        decimal TargetPrice
    );
}