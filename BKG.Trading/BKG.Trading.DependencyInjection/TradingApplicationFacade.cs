using BKG.Trading.Applications.Contracts;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BKG.Trading.DependencyInjection;

public sealed class TradingApplicationFacade : ITradingApplicationFacade
{
    private readonly TradingServiceFactory _serviceFactory;
    private readonly IConfiguration _configuration;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TradingSettings _settings;
    private readonly Func<string, string?>? _promptForInput;

    public TradingApplicationFacade(
        TradingServiceFactory serviceFactory,
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TradingSettings settings,
        Func<string, string?>? promptForInput = null)
    {
        _serviceFactory = serviceFactory;
        _configuration = configuration;
        _loggerFactory = loggerFactory;
        _settings = settings;
        _promptForInput = promptForInput;
    }

    public async Task AuthenticateAsync(string accountId, Func<string, string?> promptForInput)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(promptForInput);

        IServiceProvider services = await _serviceFactory.BuildAsync(
            _configuration,
            _loggerFactory,
            _settings,
            accountId,
            promptForInput);

        if (services is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    public void ClearCachedAccessTokens(string accountId)
    {
        _serviceFactory.ClearCachedAccessTokens(_configuration, _settings, accountId);
    }

    public async Task<decimal> GetAvailableMarginAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<IBroker>().GetAvailableMarginAsync());
    }

    public async Task<IReadOnlyCollection<string>> GetStockHoldingsAsync(string? accountId = null)
    {
        return await RunAsync(accountId, async services =>
            (await services.GetRequiredService<IBroker>().GetExistingStockHoldings()).ToArray());
    }

    public async Task<IReadOnlyCollection<string>> GetETFHoldingsAsync(string? accountId = null)
    {
        return await RunAsync(accountId, async services =>
            (await services.GetRequiredService<IBroker>().GetExistingETFHoldings()).ToArray());
    }

    public async Task<IReadOnlyCollection<PositionedStock>> GetPositionsAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<IBroker>().GetPositionedStocksAsync());
    }

    public async Task<IReadOnlyCollection<ActiveSellTarget>> GetActiveSellTargetsAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<IBroker>().GetActiveSellTargetsAsync());
    }

    public async Task<HoldingsReview> GetHoldingsReviewAsync(string? accountId = null)
    {
        return await RunAsync(accountId, async services =>
        {
            IBroker broker = services.GetRequiredService<IBroker>();
            IReadOnlyCollection<string> stockHoldings = (await broker.GetExistingStockHoldings()).ToArray();
            IReadOnlyCollection<string> etfHoldings = (await broker.GetExistingETFHoldings()).ToArray();
            IReadOnlyCollection<PositionedStock> positions = await broker.GetPositionedStocksAsync();
            IReadOnlyCollection<ActiveSellTarget> activeSellTargets = await broker.GetActiveSellTargetsAsync();
            return new HoldingsReview(stockHoldings, etfHoldings, positions, activeSellTargets);
        });
    }

    public async Task<IReadOnlyList<ETF>> GetETFsAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<ITradingRepository>().LoadETFMasterAsync());
    }

    public async Task<IDictionary<string, decimal>> GetQuotesAsync(IEnumerable<string> symbols, string? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        return await RunAsync(accountId, services =>
            services.GetRequiredService<IMarketDataProvider>().GetLtpsAsync(symbols));
    }

    public async Task<StockPurchasePlan> GetStockPurchasePlanAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<StockSwingService>().GetPurchasePlanAsync());
    }

    public async Task<StockPurchaseResult> PurchaseStockAsync(
        IReadOnlyCollection<StockPurchaseOption> options,
        string? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return await RunAsync(accountId, services =>
            services.GetRequiredService<StockSwingService>().PurchaseAsync(options));
    }

    public async Task<SellScreenerResult> GetSellRankingAsync(
        decimal percentage,
        string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<ISellScreener>().GetSellStockListAsync(percentage));
    }

    public async Task<SellTargetScreeningResult> GetSellableStocksAsync(
        decimal percentage,
        string? accountId = null)
    {
        return await RunAsync(accountId, async services =>
        {
            SellScreenerResult screening = await services.GetRequiredService<ISellScreener>()
                .GetSellStockListAsync(percentage);
            IReadOnlyCollection<SellTargetOption> proposedTargets = await services
                .GetRequiredService<StockSwingService>()
                .GetSellTargetOptionsAsync(percentage);
            HashSet<string> sellableSymbols = screening.Symbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            SellTargetOption[] sellTargets = proposedTargets
                .Where(option => sellableSymbols.Contains(option.Position.Symbol))
                .ToArray();

            return new SellTargetScreeningResult(screening, sellTargets);
        });
    }

    public async Task<IReadOnlyCollection<SellTargetOption>> GetSellTargetOptionsAsync(
        decimal percentage,
        string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<StockSwingService>().GetSellTargetOptionsAsync(percentage));
    }

    public async Task<IReadOnlyCollection<SellTargetPlacement>> SetSellTargetsAsync(
        IReadOnlyCollection<SellTargetOption> options,
        decimal percentage,
        string? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return await RunAsync(accountId, services =>
            services.GetRequiredService<StockSwingService>().SetSellTargetAsync(options, percentage));
    }

    public async Task<ETFPurchaseResult> PurchaseETFAsync(string? accountId = null)
    {
        return await RunAsync(accountId, services =>
            services.GetRequiredService<ETFAverageService>().PurchaseAsync());
    }

    private async Task<T> RunAsync<T>(
        string? accountId,
        Func<IServiceProvider, Task<T>> operation)
    {
        string resolvedAccountId = ResolveAccountId(accountId);
        IServiceProvider services = await _serviceFactory.BuildAsync(
            _configuration,
            _loggerFactory,
            _settings,
            resolvedAccountId,
            _promptForInput ?? (_ => throw new BrokerAuthenticationRequiredException()));

        try
        {
            return await operation(services);
        }
        finally
        {
            if (services is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    private string ResolveAccountId(string? accountId)
    {
        IConfigurationSection[] accounts = _configuration.GetSection("Accounts").GetChildren().ToArray();
        if (accounts.Length == 0)
        {
            throw new InvalidOperationException("Configure at least one account under Accounts.");
        }

        if (string.IsNullOrWhiteSpace(accountId))
        {
            return accounts[0].Key;
        }

        IConfigurationSection? account = accounts.FirstOrDefault(item =>
            string.Equals(item.Key, accountId, StringComparison.OrdinalIgnoreCase));

        if (account is null)
        {
            throw new InvalidOperationException($"Account '{accountId}' is not configured.");
        }

        return account.Key;
    }
}

public sealed class BrokerAuthenticationRequiredException : Exception
{
}
