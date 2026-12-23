
using BKG.Trading.Applications.Configuration;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Services;
using BKG.Trading.Domain.ValueObjects;

namespace BKG.Trading.Applications.Facades
{
    public class SalesFacade : ISalesFacade
    {
        private readonly IBroker _broker;
        private readonly ISellSignalService _sellSignalService;
        private readonly IMarketDataProvider _marketDataProvider;
        private readonly AccountScreeningRules _accountScreeningRules;

        public SalesFacade(IBroker broker, ISellSignalService sellSignalService, IMarketDataProvider marketDataProvider, AccountScreeningRules accountScreeningRules)
        {
            _broker = broker ?? throw new ArgumentNullException(nameof(broker));
            _sellSignalService = sellSignalService ?? throw new ArgumentNullException(nameof(sellSignalService));
            _marketDataProvider = marketDataProvider ?? throw new ArgumentNullException(nameof(marketDataProvider));
            _accountScreeningRules = accountScreeningRules ?? throw new ArgumentNullException(nameof(accountScreeningRules));
        }

        public async Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            var sellRules = _accountScreeningRules.GetSell(accountId);

            int minimumRequiredCandles =
                _accountScreeningRules.MinimumRequiredCandles;
            var positions = await _broker.GetPositionsAsync(accountId);

            var signals = await Task.WhenAll(positions.Select(async p =>
                {
                    try
                    {
                        var history = await _marketDataProvider.GetHistoryAsync(p.Symbol.Value, 250);
                        var candidate = new ScreeningCandidate(p.Symbol, history, minimumRequiredCandles);
                        return _sellSignalService.Evaluate(p, candidate, sellRules);
                    }
                    catch (Exception ex)
                    {
                        return new SellSignal(p, null, $"Not evaluated: {ex.Message}");
                    }
                }));

            return signals;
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

            var activeSellTargets = await _broker.GetActiveSellTargetsAsync(accountId);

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

        public async Task<IReadOnlyCollection<SellSignal>> GetEarlySellSignalsAsync(string accountId, IReadOnlyCollection<Position> positions)
        {
            ArgumentNullException.ThrowIfNull(positions);

            var sellRules = _accountScreeningRules.GetSell(accountId);

            int minimumRequiredCandles =
                _accountScreeningRules.MinimumRequiredCandles;
            var signals = await Task.WhenAll(
                positions.Select(async position =>
                {
                    try
                    {
                        var history = await _marketDataProvider.GetHistoryAsync(position.Symbol.Value, 250);
                        var candidate = new ScreeningCandidate(position.Symbol, history, minimumRequiredCandles);
                        return _sellSignalService.Evaluate(position, candidate, sellRules);
                    }
                    catch (Exception ex)
                    {
                        return new SellSignal(position, null, $"Not evaluated: {ex.Message}");
                    }
                }));

            return signals;
        }

        public async Task<int> SetSellTargetsAsync(string accountId, IReadOnlyCollection<Position> positions, decimal targetPercentage = 1.57m)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            ArgumentNullException.ThrowIfNull(positions);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetPercentage);

            if (positions.Count == 0)
                return 0;

            var activeSellTargets = await _broker.GetActiveSellTargetsAsync(accountId);

            var existingSymbols = activeSellTargets.Select(x => x.Position.Symbol).ToHashSet();

            int createdCount = 0;

            foreach (var position in positions)
            {
                ArgumentNullException.ThrowIfNull(position);

                if (existingSymbols.Contains(position.Symbol))
                {
                    var existingTarget = activeSellTargets.First(x => x.Position.Symbol.Equals(position.Symbol));
                    position.SellTargetPrice = existingTarget.TargetPrice;

                    continue;
                }

                decimal targetPrice = CalculateSellTargetPrice(position, targetPercentage);

                await _broker.PlaceSellGttAsync(accountId, position, targetPrice);

                position.SellTargetPrice = targetPrice;

                createdCount++;
            }

            return createdCount;
        }
    }
}
