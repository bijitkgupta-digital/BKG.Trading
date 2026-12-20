using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Services;
using BKG.Trading.Domain.ValueObjects;
using Microsoft.Extensions.Configuration;

namespace BKG.Trading.Applications.Facades
{
    public class PurchaseFacade : IPurchaseFacade
    {
        private readonly IBroker _broker;
        private readonly IMarketDataProvider _marketDataProvider;
        private readonly ICandidateSelectionService _candidateSelectionService;
        private readonly ICandidateScoringService _candidateScoringService;
        private readonly ICapitalAllocationService _capitalAllocationService;
        private readonly IConfiguration _configuration;
        public PurchaseFacade(
            IBroker broker, 
            IMarketDataProvider marketDataProvider, 
            ICandidateSelectionService candidateSelectionService, 
            ICandidateScoringService candidateScoringService, 
            ICapitalAllocationService capitalAllocationService, 
            IConfiguration configuration)
        {
            _broker = broker ?? throw new ArgumentNullException(nameof(broker));
            _marketDataProvider = marketDataProvider ?? throw new ArgumentNullException(nameof(marketDataProvider));
            _candidateSelectionService = candidateSelectionService ?? throw new ArgumentNullException(nameof(candidateSelectionService));
            _candidateScoringService = candidateScoringService ?? throw new ArgumentNullException(nameof(candidateScoringService));
            _capitalAllocationService = capitalAllocationService ?? throw new ArgumentNullException(nameof(capitalAllocationService));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        public async Task<IReadOnlyCollection<AllocationResult>> GetPurchasePlanAsync(string accountId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

            // 1. Retrieve the existing Domain Portfolio.
            Portfolio portfolio = await _broker.GetPortfolioAsync(accountId) ?? throw new InvalidOperationException("Portfolio not found.");

            // 2. Load NSE500 symbols from configuration.
            var symbols = _configuration.GetSection("StockUniverse:NSE500").Get<string[]>() ?? throw new InvalidOperationException("NSE500 stock universe is not configured.");

            StockUniverse universe = new("NSE500", symbols.Select(symbol => new StockSymbol(symbol)));

            // 3. Exclude holdings and today's positions.
            var eligibleSymbols = _candidateSelectionService.SelectEligibleSymbols(universe, portfolio);
            if (eligibleSymbols.Count == 0)
                return [];

            // 4. Get configured minimum score.
            decimal minimumScore = _configuration.GetValue<decimal>("SwingTrading:MinimumPurchaseScore");
            if (minimumScore < 0 || minimumScore > 100)
                throw new InvalidOperationException("MinimumPurchaseScore must be between 0 and 100.");

            List<AllocationCandidate> allocationCandidates = [];

            // 5. Evaluate each eligible stock.
            foreach (StockSymbol symbol in eligibleSymbols)
            {
                var history = await _marketDataProvider.GetHistoryAsync(symbol.Value, 250);
                if (history.Count < 250)
                    continue;

                // Convert legacy adapter candles into
                // the new Domain Candle value objects.
                var candles = history.Select(c => new Candle(DateOnly.FromDateTime(c.Date), c.Open, c.High, c.Low, c.Close, c.Volume)).ToArray();

                // 6. Calculate indicators.
                ScreeningCandidate candidate = new ScreeningCandidate(symbol, candles);

                // 7. Calculate score.
                decimal score = _candidateScoringService.CalculateScore(candidate);

                // 8. Apply qualifying threshold.
                if (score < minimumScore)
                    continue;

                // 9. Prepare for capital allocation.
                allocationCandidates.Add(new AllocationCandidate(symbol, score, candidate.CurrentPrice));
            }

            if (allocationCandidates.Count == 0)
                return [];

            if (portfolio.AvailableCash <= 0)
                return [];

            // 10. Apply configured capital allocation policy.
            IReadOnlyCollection<AllocationResult> allocations = _capitalAllocationService.Allocate(portfolio, allocationCandidates);

            // 11. Return executable allocations.
            return allocations.Where(allocation => allocation.Quantity > 0).ToArray();
        }

        public async Task ExecutePurchasePlanAsync(string accountId, IReadOnlyCollection<AllocationResult> allocations)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
            ArgumentNullException.ThrowIfNull(allocations);

            foreach (AllocationResult allocation in allocations)
            {
                if (allocation is null || allocation.Quantity <= 0 || string.IsNullOrWhiteSpace(allocation.Symbol.Value))
                    continue;

                await _broker.PlaceMarketBuyOrderAsync(accountId, allocation.Symbol.Value.Trim().ToUpperInvariant(), allocation.Quantity);
            }
        }

    }
}
