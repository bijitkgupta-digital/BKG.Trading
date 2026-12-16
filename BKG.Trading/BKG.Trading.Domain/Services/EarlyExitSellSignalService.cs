using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;
using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Domain.Services
{
    public sealed class EarlyExitSellSignalService : ISellSignalService
    {
        public SellSignal Evaluate(Position position, ScreeningCandidate candidate)
        {
            ArgumentNullException.ThrowIfNull(position);
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(candidate.Indicators);

            if (candidate.Indicators.DMA20 < candidate.Indicators.DMA50)
            {
                return new SellSignal(position, true, "DMA20 crossed below DMA50");
            }

            if (candidate.Indicators.RS < 60)
            {
                return new SellSignal(position, true, "Relative strength deteriorating");
            }

            return new SellSignal(position, false, "Continue holding");
        }
    }
}
