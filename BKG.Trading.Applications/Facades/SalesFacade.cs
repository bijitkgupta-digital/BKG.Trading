
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Facades
{
    public class SalesFacade : ISalesFacade
    {
        private readonly IBroker _broker;

        public SalesFacade(IBroker broker)
        {
            _broker = broker ?? throw new ArgumentNullException(nameof(broker));
        }

        public Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public async Task<decimal?> GetSellTargetAsync(string accountId, Position position)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            ArgumentNullException.ThrowIfNull(position);

            var sellTargets = await _broker.GetActiveSellTargetsAsync(accountId);

            var sellTarget = sellTargets.FirstOrDefault(x => x.Position.Symbol.Equals(position.Symbol));

            return sellTarget?.TargetPrice;
        }

        public async Task<IReadOnlyCollection<SellTarget>> GetSellTargetsAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

            return await _broker.GetActiveSellTargetsAsync(accountId);
        }

        public async Task MarketSellAsync(string accountId, IReadOnlyCollection<Position> positions)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            ArgumentNullException.ThrowIfNull(positions);

            foreach (var position in positions)
            {
                ArgumentNullException.ThrowIfNull(position);

                await _broker.PlaceMarketSellOrderAsync(accountId, position);
            }
        }

        public async Task<int> SetSellTargetsAsync(string accountId, decimal targetPercentage = 1.57m)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetPercentage);

            var positions = await _broker.GetPositionsAsync(accountId);

            if (positions.Count == 0)
                return 0;

            var activeSellTargets =
                await _broker.GetActiveSellTargetsAsync(accountId);

            var existingSymbols = activeSellTargets.Select(x => x.Position.Symbol).ToHashSet();

            var createdCount = 0;

            foreach (var position in positions)
            {
                if (existingSymbols.Contains(position.Symbol))
                {
                    var existingTarget = activeSellTargets.First(x => x.Position.Symbol.Equals(position.Symbol));

                    position.SellTargetPrice = existingTarget.TargetPrice;

                    continue;
                }

                var targetPrice = CalculateSellTargetPrice(position, targetPercentage);

                await _broker.PlaceSellGttAsync(accountId, position, targetPrice);

                position.SellTargetPrice = targetPrice;

                createdCount++;
            }

            return createdCount;
        }

        public async Task SetSellTargetAsync(string accountId, Position position, decimal targetPercentage = 1.57m)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            ArgumentNullException.ThrowIfNull(position);

            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetPercentage);

            // Avoid creating a duplicate active GTT for the same symbol.
            var existingTarget = await GetSellTargetAsync(accountId, position);

            if (existingTarget.HasValue)
            {
                position.SellTargetPrice = existingTarget.Value;
                return;
            }

            var targetPrice = CalculateSellTargetPrice(position, targetPercentage);

            await _broker.PlaceSellGttAsync(accountId, position, targetPrice);

            position.SellTargetPrice = targetPrice;
        }

        private static decimal CalculateSellTargetPrice(Position position, decimal targetPercentage)
        {
            return position.AveragePrice * (1 + targetPercentage / 100m);
        }
    }
}
