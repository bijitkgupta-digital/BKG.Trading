using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Domain.Entity
{
    public sealed class Candle
    {
        public DateTime Date { get; init; }

        public decimal Open { get; init; }

        public decimal High { get; init; }

        public decimal Low { get; init; }

        public decimal Close { get; init; }

        public long Volume { get; init; }
    }
}
