using BKG.Trading.Applications.Configuration;
using BKG.Trading.Applications.Facades;
using BKG.Trading.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BKG.Trading.Applications;

public static class FacadeRegistration
{
    public static IServiceCollection AddAuthenticationFacade(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTransient<
            IAuthenticationFacade,
            AuthenticationFacade>();

        return services;
    }

    public static IServiceCollection AddPortfolioFacade(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTransient<
            IPortfolioFacade,
            PortfolioFacade>();

        return services;
    }

    public static IServiceCollection AddPurchaseFacade(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTransient<
            ICapitalAllocationService,
            EqualSplitCapitalAllocationService>();

        services.AddTransient<
            ICandidateSelectionService,
            ExistingHoldingExclusionCandidateSelectionService>();

        services.AddTransient<
            ICandidateScoringService,
            SwingTradingCandidateScoringService>();

        services.AddTransient<
            IPurchaseFacade,
            PurchaseFacade>();

        return services;
    }

    public static IServiceCollection AddSalesFacade(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTransient<
            ISellSignalService,
            EarlyExitSellSignalService>();

        services.AddTransient<
            ISalesFacade,
            SalesFacade>();

        return services;
    }

    // ==========================================
    // NEW: ACCOUNT-SPECIFIC SCREENING RULES
    // ==========================================

    public static IServiceCollection AddScreeningConfiguration(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<AccountScreeningRules>();

        return services;
    }
}