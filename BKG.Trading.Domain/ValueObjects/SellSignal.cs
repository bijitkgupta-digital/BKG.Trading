using BKG.Trading.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Domain.ValueObjects
{
    public sealed record SellSignal(Position Position, bool ShouldSell, string Reason);
}
