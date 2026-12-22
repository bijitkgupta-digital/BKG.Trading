using BKG.Trading.Applications;
using BKG.Trading.Applications.Facades;
using BKG.Trading.Desktop.Services;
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
    private readonly IConfirmationService _confirmationService;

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
    private bool areEarlySellSignalsLoaded;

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
    public bool HasMissingSellTargets => AreSellTargetsLoaded && PositionsWithoutSellTarget > 0;
    public bool CanManageSellTargets => !IsLoading && AreSellTargetsLoaded && !string.IsNullOrWhiteSpace(_accountId);
    public bool CanSetMissingSellTargets => CanManageSellTargets && HasMissingSellTargets;

    // ==========================================
    // EARLY SELL SIGNAL SUMMARY
    // ==========================================

    public int EarlySellCount => AreEarlySellSignalsLoaded ? Positions.Count(x => x.Recommendation == "Early Sell") : 0;
    public int HoldCount => AreEarlySellSignalsLoaded ? Positions.Count(x => x.Recommendation == "Hold") : 0;
    public int NotEvaluatedCount => Positions.Count(x => x.Recommendation == "Not Evaluated");
    public bool HasEarlySellSignals => EarlySellCount > 0;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public PortfolioViewModel(IPortfolioFacade portfolioFacade, ISalesFacade salesFacade, ILogger<PortfolioViewModel> logger, IConfirmationService confirmationService)
    {
        _portfolioFacade = portfolioFacade;
        _salesFacade = salesFacade;
        _logger = logger;
        _confirmationService = confirmationService;
    }

    // ==========================================
    // PROPERTY CHANGE NOTIFICATIONS
    // ==========================================

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanManageSellTargets));
        OnPropertyChanged(nameof(CanSetMissingSellTargets));
    }

    partial void OnAreSellTargetsLoadedChanged(bool value)
    {
        NotifySellTargetChanged();
    }

    partial void OnAreEarlySellSignalsLoadedChanged(bool value)
    {
        NotifyRecommendationChanged();
    }

    // ==========================================
    // LOAD PORTFOLIO
    // ==========================================

    public async Task LoadAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        if (IsLoading)
            return;

        if (_accountId != accountId)
        {
            _loadVersion++;
            ClearPortfolioData();
        }

        _accountId = accountId;

        long loadVersion = ++_loadVersion;

        IsLoading = true;
        ErrorMessage = string.Empty;

        try
        {
            await LoadPortfolioCoreAsync(
                accountId,
                loadVersion);
        }
        catch (Exception ex)
        {
            if (loadVersion != _loadVersion)
                return;

            _logger.LogError(
                ex,
                "Failed to load portfolio for {AccountId}",
                accountId);

            ErrorMessage =
                "Unable to refresh portfolio and sell targets. " +
                ex.Message;
        }
        finally
        {
            if (loadVersion == _loadVersion)
                IsLoading = false;
        }
    }

    // ==========================================
    // INTERNAL PORTFOLIO LOADING
    // ==========================================

    private async Task LoadPortfolioCoreAsync(string accountId, long loadVersion)
    {
        // ------------------------------------------
        // 1. Retrieve portfolio
        // ------------------------------------------

        Portfolio portfolio = await _portfolioFacade.GetPortfolioAsync(accountId);

        if (loadVersion != _loadVersion)
            return;

        // ------------------------------------------
        // 2. Retrieve existing GTT sell targets
        // ------------------------------------------

        var sellTargets = await _salesFacade.GetSellTargetsAsync(accountId);

        if (loadVersion != _loadVersion)
            return;

        if (sellTargets is null)
        {
            throw new InvalidOperationException("Broker returned no sell-target response.");
        }

        // ------------------------------------------
        // 3. Reset position information
        // ------------------------------------------

        foreach (Position position in portfolio.Positions)
        {
            position.SellTargetPrice = null;
            position.Recommendation = "Not Evaluated";
            position.RecommendationReason = null;
        }

        // ------------------------------------------
        // 4. Associate targets with positions
        // ------------------------------------------

        foreach (var sellTarget in sellTargets)
        {
            Position? position = portfolio.Positions.FirstOrDefault(x => Equals(x.Symbol, sellTarget.Position.Symbol));

            if (position is null)
                continue;

            if (position.SellTargetPrice.HasValue)
            {
                throw new InvalidOperationException($"Multiple sell targets found for {position.Symbol}.");
            }

            position.SellTargetPrice = sellTarget.TargetPrice;
        }

        if (loadVersion != _loadVersion)
            return;

        // ------------------------------------------
        // 5. Retrieve early-sell signals
        // ------------------------------------------

        bool signalsLoaded = false;
        string signalError = string.Empty;

        try
        {
            var earlySellSignals = await _salesFacade.GetEarlySellSignalsAsync(portfolio.Positions);

            if (loadVersion != _loadVersion)
                return;

            if (earlySellSignals is null)
            {
                throw new InvalidOperationException( "Early-sell signal response was null.");
            }

            // --------------------------------------
            // 6. Initialize recommendations
            // --------------------------------------

            foreach (Position position in portfolio.Positions)
            {
                position.Recommendation = "Not Evaluated";
                position.RecommendationReason = null;
            }

            // --------------------------------------
            // 7. Associate early-sell signals
            // --------------------------------------

            foreach (var signal in earlySellSignals)
            {
                Position? position = portfolio.Positions.FirstOrDefault(x => Equals(x.Symbol, signal.Position.Symbol));

                if (position is null)
                    continue;

                position.Recommendation = signal.ShouldSell switch
                {
                    true => "Early Sell",
                    false => "Hold",
                    null => "Not Evaluated"
                };

                position.RecommendationReason = signal.Reason;
            }

            signalsLoaded = true;
        }
        catch (Exception ex)
        {
            if (loadVersion != _loadVersion)
                return;

            _logger.LogError(ex, "Failed to retrieve early-sell signals for {AccountId}", accountId);

            signalError = "Portfolio loaded, but early-sell recommendations " + "could not be evaluated. " + ex.Message;

            foreach (Position position in portfolio.Positions)
            {
                position.Recommendation = "Not Evaluated";
                position.RecommendationReason = null;
            }
        }

        if (loadVersion != _loadVersion)
            return;

        // ------------------------------------------
        // 8. Publish portfolio snapshot
        // ------------------------------------------

        _portfolio = portfolio;

        Positions = new ObservableCollection<Position>(portfolio.Positions);

        AreSellTargetsLoaded = true;
        AreEarlySellSignalsLoaded = signalsLoaded;

        LastRefreshed = DateTime.Now;
        ErrorMessage = signalError;

        NotifyPortfolioChanged();

        // ------------------------------------------
        // 9. Logging
        // ------------------------------------------

        _logger.LogInformation(
            "Portfolio loaded for {AccountId}. " +
            "Holdings: {Holdings}, " +
            "GTT Targets: {Targets}, " +
            "Missing GTT: {Missing}, " +
            "Hold: {Hold}, " +
            "Early Sell: {EarlySell}, " +
            "Not Evaluated: {NotEvaluated}",
            accountId,
            TotalHoldings,
            PositionsWithSellTarget,
            PositionsWithoutSellTarget,
            HoldCount,
            EarlySellCount,
            NotEvaluatedCount);
    }

    // ==========================================
    // REFRESH
    // ==========================================

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (string.IsNullOrWhiteSpace(_accountId))
            return;

        await LoadAsync(_accountId);
    }

    // ==========================================
    // SET INDIVIDUAL SELL TARGET
    // ==========================================

    [RelayCommand]
    private async Task SetSellTargetAsync(Position? position)
    {
        if (position is null ||
            !CanManageSellTargets ||
            position.SellTargetPrice.HasValue ||
            !Positions.Contains(position))
        {
            return;
        }

        string accountId = _accountId!;

        bool confirmed = _confirmationService.Confirm(
            "Set GTT Sell Target",
            $"Stock: {position.Symbol}\n" +
            $"Quantity: {position.Quantity}\n" +
            $"Average Price: ₹{position.AveragePrice:N2}\n" +
            $"Current Price: ₹{position.CurrentPrice:N2}\n\n" +
            "Create the default GTT sell target for this position?");

        if (!confirmed)
            return;

        if (!CanManageSellTargets ||
            _accountId != accountId ||
            !Positions.Contains(position) ||
            position.SellTargetPrice.HasValue)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = string.Empty;

        bool shouldRefresh = false;

        try
        {
            await _salesFacade.SetSellTargetAsync(
                accountId,
                position);

            shouldRefresh = true;

            _logger.LogInformation(
                "Sell-target creation completed for {Symbol}",
                position.Symbol);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to set sell target for {Symbol}",
                position.Symbol);

            ErrorMessage =
                $"Unable to set sell target for {position.Symbol}. " +
                ex.Message;

            shouldRefresh = true;
        }
        finally
        {
            if (_accountId == accountId)
                IsLoading = false;
        }

        if (shouldRefresh && _accountId == accountId)
        {
            string operationError = ErrorMessage;

            await LoadAsync(accountId);

            if (!string.IsNullOrWhiteSpace(operationError) &&
                _accountId == accountId)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(ErrorMessage)
                    ? operationError
                    : operationError +
                      Environment.NewLine +
                      ErrorMessage;
            }
        }
    }

    // ==========================================
    // SET ALL MISSING SELL TARGETS
    // ==========================================

    [RelayCommand]
    private async Task SetMissingSellTargetsAsync()
    {
        if (!CanSetMissingSellTargets)
            return;

        string accountId = _accountId!;

        int missingCount = PositionsWithoutSellTarget;

        bool confirmed = _confirmationService.Confirm(
            "Set Missing GTT Sell Targets",
            $"Found {missingCount} holdings without GTT sell targets.\n\n" +
            "Create the default GTT sell targets for " +
            "all missing positions?");

        if (!confirmed)
            return;

        if (!CanSetMissingSellTargets ||
            _accountId != accountId)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = string.Empty;

        bool shouldRefresh = false;

        try
        {
            await _salesFacade.SetSellTargetsAsync(accountId, Positions.ToArray());

            shouldRefresh = true;

            _logger.LogInformation("Missing sell-target operation completed for {AccountId}", accountId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set missing sell targets for {AccountId}", accountId);

            ErrorMessage = "Unable to complete missing sell-target creation. " + ex.Message;

            // Some targets might have been set before failure.
            shouldRefresh = true;
        }
        finally
        {
            if (_accountId == accountId)
                IsLoading = false;
        }

        if (shouldRefresh && _accountId == accountId)
        {
            string operationError = ErrorMessage;

            await LoadAsync(accountId);

            if (!string.IsNullOrWhiteSpace(operationError) &&
                _accountId == accountId)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(ErrorMessage)
                    ? operationError
                    : operationError +
                      Environment.NewLine +
                      ErrorMessage;
            }
        }
    }

    // ==========================================
    // EARLY SELL - MARKET ORDER
    // ==========================================

    [RelayCommand]
    private async Task EarlySellAsync(Position? position)
    {
        // ------------------------------------------
        // 1. Validate selected position
        // ------------------------------------------

        if (position is null ||
            IsLoading ||
            string.IsNullOrWhiteSpace(_accountId) ||
            position.Recommendation != "Early Sell" ||
            position.Quantity <= 0 ||
            !Positions.Contains(position))
        {
            return;
        }

        string accountId = _accountId;

        // ------------------------------------------
        // 2. Confirm market sell
        // ------------------------------------------

        bool confirmed = _confirmationService.Confirm(
            "Confirm Early Sell",
            $"Stock: {position.Symbol}\n" +
            $"Quantity: {position.Quantity}\n" +
            $"Average Price: ₹{position.AveragePrice:N2}\n" +
            $"Current Price: ₹{position.CurrentPrice:N2}\n\n" +
            $"Reason: {position.RecommendationReason}\n\n" +
            "Place a MARKET SELL order for this position?");

        if (!confirmed)
            return;

        // ------------------------------------------
        // 3. Revalidate before submission
        // ------------------------------------------

        if (IsLoading || _accountId != accountId || !Positions.Contains(position) || position.Recommendation != "Early Sell" || position.Quantity <= 0)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = string.Empty;

        bool shouldRefresh = false;

        try
        {
            // --------------------------------------
            // 4. Submit market sell order
            // --------------------------------------

            await _salesFacade.MarketSellAsync(accountId, [position]);

            shouldRefresh = true;

            _logger.LogInformation(
                "Early sell market order submitted. " + "Account={AccountId}, " + "Symbol={Symbol}, " + "Quantity={Quantity}, ",
                accountId,
                position.Symbol,
                position.Quantity);
        }
        catch (Exception ex)
        {
            // --------------------------------------
            // 5. Handle order submission failure
            // --------------------------------------

            _logger.LogError(ex, "Early sell market order failed for {Symbol}", position.Symbol);

            ErrorMessage = $"Unable to place market sell order for {position.Symbol}. " + ex.Message;

            // Broker state may have changed even
            // if the submission returned an error.
            shouldRefresh = true;
        }
        finally
        {
            if (_accountId == accountId)
                IsLoading = false;
        }

        // ------------------------------------------
        // 6. Refresh portfolio
        // ------------------------------------------

        if (shouldRefresh && _accountId == accountId)
        {
            string operationError = ErrorMessage;

            await LoadAsync(accountId);

            if (!string.IsNullOrWhiteSpace(operationError) &&
                _accountId == accountId)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(ErrorMessage)
                    ? operationError
                    : operationError +
                      Environment.NewLine +
                      ErrorMessage;
            }
        }
    }

    // ==========================================
    // CLEAR PORTFOLIO
    // ==========================================

    public void Clear()
    {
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
        AreEarlySellSignalsLoaded = false;

        LastRefreshed = null;

        NotifyPortfolioChanged();
    }

    // ==========================================
    // NOTIFY PORTFOLIO CHANGES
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

        NotifySellTargetChanged();
        NotifyRecommendationChanged();
    }

    private void NotifySellTargetChanged()
    {
        OnPropertyChanged(nameof(PositionsWithSellTarget));
        OnPropertyChanged(nameof(PositionsWithoutSellTarget));
        OnPropertyChanged(nameof(HasMissingSellTargets));
        OnPropertyChanged(nameof(CanManageSellTargets));
        OnPropertyChanged(nameof(CanSetMissingSellTargets));
    }

    private void NotifyRecommendationChanged()
    {
        OnPropertyChanged(nameof(EarlySellCount));
        OnPropertyChanged(nameof(HoldCount));
        OnPropertyChanged(nameof(NotEvaluatedCount));
        OnPropertyChanged(nameof(HasEarlySellSignals));
    }
}