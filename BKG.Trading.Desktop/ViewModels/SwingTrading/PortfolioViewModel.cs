using BKG.Trading.Applications.Facades;
using BKG.Trading.Desktop.Services;
using BKG.Trading.Desktop.Views.SwingTrading;
using BKG.Trading.Domain.Entities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.Windows;

namespace BKG.Trading.Desktop.ViewModels.SwingTrading;

public partial class PortfolioViewModel : ObservableObject
{
    private readonly IPortfolioFacade _portfolioFacade;
    private readonly ISalesFacade _salesFacade;
    private readonly IPurchaseFacade _purchaseFacade;
    private readonly ILogger<PortfolioViewModel> _logger;
    private readonly IConfirmationService _confirmationService;
    private Portfolio? _portfolio;
    private string? _accountId;
    private long _loadVersion;

    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool areSellTargetsLoaded;
    [ObservableProperty] private bool areEarlySellSignalsLoaded;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private DateTime? lastRefreshed;
    [ObservableProperty] private ObservableCollection<Position> positions = [];

    public decimal AvailableCash => _portfolio?.AvailableCash ?? 0m;
    public decimal InvestedAmount => _portfolio?.InvestedAmount ?? 0m;
    public decimal PresentValue => _portfolio?.PresentValue ?? 0m;
    public decimal ProfitAmount => _portfolio?.ProfitAmount ?? 0m;
    public int TotalHoldings => _portfolio?.Positions.Count ?? 0;
    public decimal ProfitPercentage => InvestedAmount > 0m ? ProfitAmount / InvestedAmount * 100m : 0m;
    public bool IsProfitable => ProfitAmount >= 0m;
    public bool IsLoss => ProfitAmount < 0m;
    public bool HasHoldings => TotalHoldings > 0;
    public bool HasNoHoldings => TotalHoldings == 0;

    public int PositionsWithSellTarget => AreSellTargetsLoaded ? Positions.Count(x => x.SellTargetPrice.HasValue) : 0;
    public int PositionsWithoutSellTarget => AreSellTargetsLoaded ? Positions.Count(x => !x.SellTargetPrice.HasValue) : 0;
    public bool HasMissingSellTargets => AreSellTargetsLoaded && PositionsWithoutSellTarget > 0;
    public bool CanManageSellTargets => !IsLoading && AreSellTargetsLoaded && !string.IsNullOrWhiteSpace(_accountId);
    public bool CanSetMissingSellTargets => CanManageSellTargets && HasMissingSellTargets;
    public bool CanOpenPurchaseOptions => !IsLoading && !string.IsNullOrWhiteSpace(_accountId);

    public int EarlySellCount => AreEarlySellSignalsLoaded ? Positions.Count(x => x.Recommendation == "Early Sell") : 0;
    public int HoldCount => AreEarlySellSignalsLoaded ? Positions.Count(x => x.Recommendation == "Hold") : 0;
    public int NotEvaluatedCount => Positions.Count(x => x.Recommendation == "Not Evaluated");
    public bool HasEarlySellSignals => EarlySellCount > 0;

    public PortfolioViewModel(
        IPortfolioFacade portfolioFacade,
        ISalesFacade salesFacade,
        IPurchaseFacade purchaseFacade,
        ILogger<PortfolioViewModel> logger,
        IConfirmationService confirmationService)
    {
        _portfolioFacade = portfolioFacade;
        _salesFacade = salesFacade;
        _purchaseFacade = purchaseFacade;
        _logger = logger;
        _confirmationService = confirmationService;
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanManageSellTargets));
        OnPropertyChanged(nameof(CanSetMissingSellTargets));
        OnPropertyChanged(nameof(CanOpenPurchaseOptions));
    }

    partial void OnAreSellTargetsLoadedChanged(bool value) => NotifySellTargetChanged();
    partial void OnAreEarlySellSignalsLoadedChanged(bool value) => NotifyRecommendationChanged();

    public async Task LoadAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (IsLoading) return;

        if (_accountId != accountId)
        {
            _loadVersion++;
            ClearPortfolioData();
        }

        _accountId = accountId;
        long version = ++_loadVersion;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await LoadPortfolioCoreAsync(accountId, version);
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;
            _logger.LogError(ex, "Failed to load portfolio for {AccountId}", accountId);
            ErrorMessage = "Unable to refresh portfolio and sell targets. " + ex.Message;
        }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
        }
    }

    private async Task LoadPortfolioCoreAsync(string accountId, long version)
    {
        Portfolio portfolio = await _portfolioFacade.GetPortfolioAsync(accountId);
        if (version != _loadVersion) return;

        var sellTargets = await _salesFacade.GetSellTargetsAsync(accountId);
        if (version != _loadVersion) return;
        if (sellTargets is null)
            throw new InvalidOperationException("Broker returned no sell-target response.");

        foreach (Position position in portfolio.Positions)
        {
            position.SellTargetPrice = null;
            position.Recommendation = "Not Evaluated";
            position.RecommendationReason = null;
        }

        foreach (var target in sellTargets)
        {
            Position? position = portfolio.Positions.FirstOrDefault(x => Equals(x.Symbol, target.Position.Symbol));
            if (position is null) continue;
            if (position.SellTargetPrice.HasValue)
                throw new InvalidOperationException($"Multiple sell targets found for {position.Symbol}.");
            position.SellTargetPrice = target.TargetPrice;
        }
        if (version != _loadVersion) return;

        bool signalsLoaded = false;
        string signalError = string.Empty;
        try
        {
            // Reuse the portfolio already loaded above; no second broker positions request.
            var signals = await _salesFacade.GetEarlySellSignalsAsync(accountId, portfolio.Positions);
            if (version != _loadVersion) return;
            if (signals is null) throw new InvalidOperationException("Early-sell signal response was null.");

            foreach (var signal in signals)
            {
                Position? position = portfolio.Positions.FirstOrDefault(x => Equals(x.Symbol, signal.Position.Symbol));
                if (position is null) continue;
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
            if (version != _loadVersion) return;
            _logger.LogError(ex, "Failed to retrieve early-sell signals for {AccountId}", accountId);
            signalError = "Portfolio loaded, but early-sell recommendations could not be evaluated. " + ex.Message;
            foreach (Position position in portfolio.Positions)
            {
                position.Recommendation = "Not Evaluated";
                position.RecommendationReason = null;
            }
        }
        if (version != _loadVersion) return;

        _portfolio = portfolio;
        Positions = new ObservableCollection<Position>(portfolio.Positions);
        AreSellTargetsLoaded = true;
        AreEarlySellSignalsLoaded = signalsLoaded;
        LastRefreshed = DateTime.Now;
        ErrorMessage = signalError;
        NotifyPortfolioChanged();
        _logger.LogInformation(
            "Portfolio loaded for {AccountId}. Holdings={Holdings}, GTT Targets={Targets}, Missing GTT={Missing}, Hold={Hold}, Early Sell={EarlySell}, Not Evaluated={NotEvaluated}",
            accountId, TotalHoldings, PositionsWithSellTarget, PositionsWithoutSellTarget,
            HoldCount, EarlySellCount, NotEvaluatedCount);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!string.IsNullOrWhiteSpace(_accountId)) await LoadAsync(_accountId);
    }

    [RelayCommand]
    private async Task PurchaseOptionsAsync()
    {
        if (!CanOpenPurchaseOptions) return;
        string accountId = _accountId!;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var plan = await _purchaseFacade.GetPurchasePlanAsync(accountId);
            if (_accountId != accountId) return;
            if (plan is null) throw new InvalidOperationException("Purchase plan response was null.");

            var eligible = plan.Where(x => x is not null && x.Quantity > 0).ToArray();
            //if (eligible.Length == 0)
            //{
            //    _confirmationService.Confirm("Purchase Options", "No eligible purchase allocations are available.");
            //    return;
            //}

            var dialog = new PurchaseOptionsDialog(eligible, AvailableCash);
            if (Application.Current?.MainWindow is Window owner && owner != dialog)
                dialog.Owner = owner;
            if (dialog.ShowDialog() != true) return;

            var selected = dialog.SelectedAllocations;
            if (selected.Count == 0) return;
            decimal estimated = selected.Sum(x => x.ActualInvestment);
            string details = string.Join(Environment.NewLine,
                selected.Select(x => $"{x.Candidate.Symbol.Value}: {x.Quantity} × ₹{x.Candidate.CurrentPrice:N2} = ₹{x.ActualInvestment:N2}"));
            bool confirmed = _confirmationService.Confirm(
                "Confirm Market Purchase",
                $"Account: {accountId}\n\n{details}\n\nEstimated investment: ₹{estimated:N2}\n\n" +
                "Submit MARKET BUY orders for these allocations? Prices may change.");
            if (!confirmed || _accountId != accountId) return;

            await _purchaseFacade.ExecutePurchasePlanAsync(accountId, selected);
            _logger.LogInformation("Purchase plan submitted for {AccountId}, {Count} allocations", accountId, selected.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Purchase options failed for {AccountId}", accountId);
            if (_accountId == accountId)
                ErrorMessage = "Purchase operation failed or its execution status is uncertain. Check broker orders before retrying. " + ex.Message;
        }
        finally
        {
            if (_accountId == accountId) IsLoading = false;
        }

        // Refresh after the dialog/operation; an order may be pending or partially filled.
        if (_accountId == accountId)
        {
            string operationError = ErrorMessage;
            await LoadAsync(accountId);
            if (!string.IsNullOrWhiteSpace(operationError) && _accountId == accountId)
                ErrorMessage = string.IsNullOrWhiteSpace(ErrorMessage)
                    ? operationError : operationError + Environment.NewLine + ErrorMessage;
        }
    }

    [RelayCommand]
    private async Task SetSellTargetAsync(Position? position)
    {
        if (position is null || !CanManageSellTargets || position.SellTargetPrice.HasValue || !Positions.Contains(position)) return;
        string accountId = _accountId!;
        bool confirmed = _confirmationService.Confirm(
            "Set GTT Sell Target",
            $"Stock: {position.Symbol}\nQuantity: {position.Quantity}\nAverage Price: ₹{position.AveragePrice:N2}\n" +
            $"Current Price: ₹{position.CurrentPrice:N2}\n\nCreate the default GTT sell target for this position?");
        if (!confirmed || !CanManageSellTargets || _accountId != accountId ||
            !Positions.Contains(position) || position.SellTargetPrice.HasValue) return;

        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await _salesFacade.SetSellTargetAsync(accountId, position);
            _logger.LogInformation("Sell-target creation completed for {Symbol}", position.Symbol);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set sell target for {Symbol}", position.Symbol);
            ErrorMessage = $"Unable to set sell target for {position.Symbol}. " + ex.Message;
        }
        finally { if (_accountId == accountId) IsLoading = false; }
        await RefreshAfterOperationAsync(accountId);
    }

    [RelayCommand]
    private async Task SetMissingSellTargetsAsync()
    {
        if (!CanSetMissingSellTargets) return;
        string accountId = _accountId!;
        int missingCount = PositionsWithoutSellTarget;
        bool confirmed = _confirmationService.Confirm(
            "Set Missing GTT Sell Targets",
            $"Found {missingCount} holdings without GTT sell targets.\n\nCreate the default GTT sell targets for all missing positions?");
        if (!confirmed || !CanSetMissingSellTargets || _accountId != accountId) return;

        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await _salesFacade.SetSellTargetsAsync(accountId, Positions.ToArray());
            _logger.LogInformation("Missing sell-target operation completed for {AccountId}", accountId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set missing sell targets for {AccountId}", accountId);
            ErrorMessage = "Unable to complete missing sell-target creation. " + ex.Message;
        }
        finally { if (_accountId == accountId) IsLoading = false; }
        await RefreshAfterOperationAsync(accountId);
    }

    [RelayCommand]
    private async Task EarlySellAsync(Position? position)
    {
        if (position is null || IsLoading || string.IsNullOrWhiteSpace(_accountId) ||
            position.Recommendation != "Early Sell" || position.Quantity <= 0 || !Positions.Contains(position)) return;
        string accountId = _accountId!;
        bool confirmed = _confirmationService.Confirm(
            "Confirm Early Sell",
            $"Stock: {position.Symbol}\nQuantity: {position.Quantity}\nAverage Price: ₹{position.AveragePrice:N2}\n" +
            $"Current Price: ₹{position.CurrentPrice:N2}\n\nReason: {position.RecommendationReason}\n\n" +
            "Place a MARKET SELL order for this position?");
        if (!confirmed || IsLoading || _accountId != accountId || !Positions.Contains(position) ||
            position.Recommendation != "Early Sell" || position.Quantity <= 0) return;

        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await _salesFacade.MarketSellAsync(accountId, [position]);
            _logger.LogInformation("Early sell market order submitted. Account={AccountId}, Symbol={Symbol}, Quantity={Quantity}",
                accountId, position.Symbol, position.Quantity);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Early sell market order failed for {Symbol}", position.Symbol);
            ErrorMessage = $"Market sell order for {position.Symbol} failed or has uncertain status. Check broker orders before retrying. " + ex.Message;
        }
        finally { if (_accountId == accountId) IsLoading = false; }
        await RefreshAfterOperationAsync(accountId);
    }

    [RelayCommand]
    private void DismissError()
    {
        ErrorMessage = string.Empty;
    }

    private async Task RefreshAfterOperationAsync(string accountId)
    {
        if (_accountId != accountId) return;
        string operationError = ErrorMessage;
        await LoadAsync(accountId);
        if (!string.IsNullOrWhiteSpace(operationError) && _accountId == accountId)
            ErrorMessage = string.IsNullOrWhiteSpace(ErrorMessage)
                ? operationError : operationError + Environment.NewLine + ErrorMessage;
    }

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
