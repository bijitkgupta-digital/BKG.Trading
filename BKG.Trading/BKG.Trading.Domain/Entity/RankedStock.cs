using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Domain.Entity
{
    public sealed class RankedSwingStock
    {
        public string Symbol { get; init; } = string.Empty;

        public decimal Score { get; init; }

        public decimal ChangePercent { get; init; }
    }
}
