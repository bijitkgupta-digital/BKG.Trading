using BKG.Trading.Applications;
using BKG.Trading.Applications.Facades;
using BKG.Trading.Domain.Entities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;

namespace BKG.Trading.Desktop.ViewModels.SwingTrading;

public partial class PortfolioViewModel : ObservableObject
{
    private readonly IPortfolioFacade _portfolioFacade;
    private readonly ISalesFacade _salesFacade;
    private readonly ILogger<PortfolioViewModel> _logger;

    private Portfolio? _portfolio;
    private string? _accountId;
    private long _loadVersion;

    // ==========================================
    // OBSERVABLE PROPERTIES
    // ==========================================

    [ObservableProperty]
    private bool isLoading;
    [ObservableProperty]
    private bool areSellTargetsLoaded;
    [ObservableProperty]
    private string errorMessage = string.Empty;
    [ObservableProperty]
    private DateTime? lastRefreshed;
    [ObservableProperty]
    private ObservableCollection<Position> positions = [];


    // ==========================================
    // PORTFOLIO SUMMARY
    // ==========================================

    public decimal AvailableCash => _portfolio?.AvailableCash ?? 0m;
    public decimal InvestedAmount => _portfolio?.InvestedAmount ?? 0m;
    public decimal PresentValue => _portfolio?.PresentValue ?? 0m;
    public decimal ProfitAmount => _portfolio?.ProfitAmount ?? 0m;
    public int TotalHoldings => _portfolio?.Positions.Count ?? 0;
    public decimal ProfitPercentage => InvestedAmount > 0 ? ProfitAmount / InvestedAmount * 100m : 0m;
    public bool IsProfitable => ProfitAmount >= 0;
    public bool IsLoss => ProfitAmount < 0;
    public bool HasHoldings => TotalHoldings > 0;
    public bool HasNoHoldings => TotalHoldings == 0;


    // ==========================================
    // SELL TARGET SUMMARY
    // ==========================================

    public int PositionsWithSellTarget => AreSellTargetsLoaded ? Positions.Count(x => x.SellTargetPrice.HasValue) : 0;
    public int PositionsWithoutSellTarget => AreSellTargetsLoaded ? Positions.Count(x => !x.SellTargetPrice.HasValue) : 0;


    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public PortfolioViewModel(IPortfolioFacade portfolioFacade, ISalesFacade salesFacade, ILogger<PortfolioViewModel> logger)
    {
        _portfolioFacade = portfolioFacade;
        _salesFacade = salesFacade;
        _logger = logger;
    }


    // ==========================================
    // LOAD PORTFOLIO
    // ==========================================

    public async Task LoadAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        if (IsLoading)
            return;

        // Clear account-specific data before switching accounts.
        if (_accountId != accountId)
        {
            ClearPortfolioData();
        }

        _accountId = accountId;

        long loadVersion = ++_loadVersion;

        IsLoading = true;
        ErrorMessage = string.Empty;

        try
        {
            // ----------------------------------
            // 1. Retrieve portfolio
            // ----------------------------------

            Portfolio portfolio = await _portfolioFacade.GetPortfolioAsync(accountId);

            if (loadVersion != _loadVersion)
                return;

            // ----------------------------------
            // 2. Retrieve existing GTT targets
            // ----------------------------------

            var sellTargets = await _salesFacade.GetSellTargetsAsync(accountId);

            if (loadVersion != _loadVersion)
                return;

            if (sellTargets is null)
            {
                throw new InvalidOperationException("Broker returned no sell-target response.");
            }

            // ----------------------------------
            // 3. Reset target information
            // ----------------------------------

            foreach (Position position in portfolio.Positions)
            {
                position.SellTargetPrice = null;
            }

            // ----------------------------------
            // 4. Associate targets with positions
            // ----------------------------------

            foreach (var sellTarget in sellTargets)
            {
                Position? position = portfolio.Positions.FirstOrDefault(x => Equals(x.Symbol, sellTarget.Position.Symbol));

                if (position is null)
                {
                    // Target belongs to a position
                    // not found in this portfolio.
                    continue;
                }

                if (position.SellTargetPrice.HasValue)
                {
                    throw new InvalidOperationException($"Multiple sell targets found for {position.Symbol}.");
                }

                position.SellTargetPrice = sellTarget.TargetPrice;
            }

            // ----------------------------------
            // 5. Publish portfolio
            // ----------------------------------

            _portfolio = portfolio;

            Positions = new ObservableCollection<Position>(portfolio.Positions);

            AreSellTargetsLoaded = true;

            LastRefreshed = DateTime.Now;

            NotifyPortfolioChanged();

            _logger.LogInformation(
                "Portfolio loaded for account {AccountId}. " +
                "Holdings: {Holdings}, " +
                "Sell targets: {Targets}, " +
                "Missing targets: {Missing}",
                accountId,
                TotalHoldings,
                PositionsWithSellTarget,
                PositionsWithoutSellTarget);
        }
        catch (Exception ex)
        {
            if (loadVersion != _loadVersion)
                return;

            _logger.LogError(ex, "Failed to load portfolio and sell targets for account {AccountId}", accountId);
            ErrorMessage ="Unable to refresh portfolio and sell targets. " + ex.Message;

            // Preserve the last successfully loaded data,
            // including its target verification state.
        }
        finally
        {
            if (loadVersion == _loadVersion)
                IsLoading = false;
        }
    }


    // ==========================================
    // REFRESH COMMAND
    // ==========================================

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (string.IsNullOrWhiteSpace(_accountId))
            return;

        await LoadAsync(_accountId);
    }


    // ==========================================
    // CLEAR PORTFOLIO
    // ==========================================

    public void Clear()
    {
        // Invalidates any in-flight load.
        _loadVersion++;

        _accountId = null;

        ClearPortfolioData();

        ErrorMessage = string.Empty;

        IsLoading = false;
    }

    private void ClearPortfolioData()
    {
        _portfolio = null;

        Positions = [];

        AreSellTargetsLoaded = false;

        LastRefreshed = null;

        NotifyPortfolioChanged();
    }


    // ==========================================
    // NOTIFY UI
    // ==========================================

    private void NotifyPortfolioChanged()
    {
        OnPropertyChanged(nameof(AvailableCash));

        OnPropertyChanged(nameof(InvestedAmount));

        OnPropertyChanged(nameof(PresentValue));

        OnPropertyChanged(nameof(ProfitAmount));

        OnPropertyChanged(nameof(TotalHoldings));

        OnPropertyChanged(nameof(ProfitPercentage));

        OnPropertyChanged(nameof(IsProfitable));

        OnPropertyChanged(nameof(IsLoss));

        OnPropertyChanged(nameof(HasHoldings));

        OnPropertyChanged(nameof(HasNoHoldings));

        OnPropertyChanged(nameof(PositionsWithSellTarget));

        OnPropertyChanged(nameof(PositionsWithoutSellTarget));
    }
}