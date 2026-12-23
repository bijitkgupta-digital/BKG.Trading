using BKG.Trading.Applications.Configuration;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entities;
using BKG.Trading.Domain.Services;
using BKG.Trading.Domain.ValueObjects;
using Microsoft.Extensions.Configuration;

namespace BKG.Trading.Applications.Facades;

public class PurchaseFacade : IPurchaseFacade
{
    private const int HistoryCalendarDays = 400;
    private const int MinimumHistoryCandles = 250;
    private const int MaximumConcurrentHistoryRequests = 8;

    private readonly IBroker _broker;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly ICandidateSelectionService _candidateSelectionService;
    private readonly ICandidateScoringService _candidateScoringService;
    private readonly ICapitalAllocationService _capitalAllocationService;
    private readonly IConfiguration _configuration;
    private readonly AccountScreeningRules _accountScreeningRules;

    public PurchaseFacade(
        IBroker broker,
        IMarketDataProvider marketDataProvider,
        ICandidateSelectionService candidateSelectionService,
        ICandidateScoringService candidateScoringService,
        ICapitalAllocationService capitalAllocationService,
        IConfiguration configuration,
        AccountScreeningRules accountScreeningRules)
    {
        _broker = broker ?? throw new ArgumentNullException(nameof(broker));
        _marketDataProvider = marketDataProvider ?? throw new ArgumentNullException(nameof(marketDataProvider));
        _candidateSelectionService = candidateSelectionService ?? throw new ArgumentNullException(nameof(candidateSelectionService));
        _candidateScoringService = candidateScoringService ?? throw new ArgumentNullException(nameof(candidateScoringService));
        _capitalAllocationService = capitalAllocationService ?? throw new ArgumentNullException(nameof(capitalAllocationService));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _accountScreeningRules = accountScreeningRules ?? throw new ArgumentNullException(nameof(accountScreeningRules));
    }

    public async Task<IReadOnlyCollection<AllocationResult>> GetPurchasePlanAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        var buyRules = _accountScreeningRules.GetBuy(accountId);

        int minimumRequiredCandles = _accountScreeningRules.MinimumRequiredCandles;

        decimal minimumScore = buyRules.MinimumPurchaseScore;

        Portfolio portfolio = await _broker.GetPortfolioAsync(accountId) ?? throw new InvalidOperationException("Portfolio not found.");

        if (portfolio.AvailableCash <= 0m)
            return [];

        decimal maximumPositionSize = GetMaximumPositionSize(accountId);

        string[] symbols = _configuration.GetSection("StockUniverse:NSE500").Get<string[]>() ?? throw new InvalidOperationException("NSE500 stock universe is not configured.");

        // Ignore blank entries and the index heading, if present in the configuration.
        var validSymbols = symbols
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Where(s => !string.Equals(s, "NIFTY 500", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(s => new StockSymbol(s))
            .ToArray();

        StockUniverse universe = new("NSE500", validSymbols);
        var eligibleSymbols = _candidateSelectionService.SelectEligibleSymbols(universe, portfolio);
        if (eligibleSymbols.Count == 0)
            return [];

        if (minimumScore < 0m || minimumScore > 100m)
            throw new InvalidOperationException("MinimumPurchaseScore must be between 0 and 100.");

        using var gate = new SemaphoreSlim(MaximumConcurrentHistoryRequests);
        var evaluated = await Task.WhenAll(eligibleSymbols.Select(async symbol =>
        {
            await gate.WaitAsync();
            try
            {
                var history = await _marketDataProvider.GetHistoryAsync(symbol.Value, HistoryCalendarDays);
                if (history.Count < MinimumHistoryCandles)
                    return null;

                ScreeningCandidate candidate = new(symbol, history, minimumRequiredCandles);
                decimal score = _candidateScoringService.CalculateScore(candidate, buyRules);
                if (score < minimumScore || candidate.CurrentPrice <= 0m)
                    return null;

                return new AllocationCandidate(symbol, score, candidate.CurrentPrice);
            }
            catch (Exception)
            {
                // A failed symbol does not prevent screening the remaining universe.
                // Add ILogger<PurchaseFacade> here if per-symbol diagnostics are required.
                return null;
            }
            finally
            {
                gate.Release();
            }
        }));

        var candidates = evaluated.Where(x => x is not null).Select(x => x!).ToArray();

        if (candidates.Length == 0)
            return [];

        // Preserve the existing equal-split allocation policy.
        return _capitalAllocationService.Allocate(portfolio, candidates, maximumPositionSize);
    }

    public async Task ExecutePurchasePlanAsync(string accountId, IReadOnlyCollection<AllocationResult> allocations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(allocations);

        decimal maximumPositionSize = GetMaximumPositionSize(accountId);
        var valid = allocations.Where(a => a is not null && a.Quantity > 0 && !string.IsNullOrWhiteSpace(a.Candidate.Symbol.Value)).ToArray();

        if (valid.Length == 0)
            return;

        if (valid.Any(a => a.AllocationAmount > maximumPositionSize || a.ActualInvestment > maximumPositionSize))
            throw new InvalidOperationException($"A purchase allocation exceeds the configured maximum position size of {maximumPositionSize:N2}.");

        // Validate against a fresh broker cash balance before submitting orders.
        decimal availableCash = await _broker.GetAvailableMarginAsync(accountId);
        decimal estimatedInvestment = valid.Sum(a => a.ActualInvestment);
        if (estimatedInvestment > availableCash)
            throw new InvalidOperationException($"Estimated investment ({estimatedInvestment:N2}) exceeds available cash ({availableCash:N2}).");

        // Reject duplicate symbols in a submitted purchase batch.
        if (valid.Select(a => a.Candidate.Symbol.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != valid.Length)
            throw new InvalidOperationException("Duplicate symbols were found in the purchase allocations.");

        foreach (AllocationResult allocation in valid)
        {
            await _broker.PlaceMarketBuyOrderAsync(accountId, allocation.Candidate.Symbol.Value.Trim().ToUpperInvariant(), allocation.Quantity);
        }
    }

    private decimal GetMaximumPositionSize(string accountId)
    {
        decimal maximum = _configuration.GetValue<decimal>($"Accounts:{accountId}:MaximumPositionSize");
        if (maximum <= 0m)
            throw new InvalidOperationException(
                $"Accounts:{accountId}:MaximumPositionSize must be configured and greater than zero.");
        return maximum;
    }
}
