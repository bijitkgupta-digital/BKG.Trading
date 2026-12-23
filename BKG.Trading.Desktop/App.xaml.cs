using BKG.Trading.Adapters;
using BKG.Trading.Applications;
using BKG.Trading.Applications.Configuration;
using BKG.Trading.Applications.Contracts;
using BKG.Trading.Applications.Facades;
using BKG.Trading.Desktop.Services;
using BKG.Trading.Desktop.ViewModels;
using BKG.Trading.Desktop.ViewModels.SwingTrading;
using BKG.Trading.Desktop.Views;
using KiteConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Windows;


namespace BKG.Trading.Desktop;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        try
        {// ==========================================
            // 1. CREATE APPLICATION HOST
            // ==========================================

            var builder = Host.CreateApplicationBuilder(
                new HostApplicationBuilderSettings
                {
                    ContentRootPath = AppContext.BaseDirectory
                });
            builder.Configuration
                .AddJsonFile("appsettings.StockUniverse.json", optional: false, reloadOnChange: true)
                .AddJsonFile("appsettings.Bijit_Kumar_Gupta.json", optional: false, reloadOnChange: true)
                .AddJsonFile("appsettings.Sayantani_Koley.json", optional: false, reloadOnChange: true);

            // ==========================================
            // 2. VALIDATE CONFIGURATION
            // ==========================================

            if (!builder.Configuration.GetSection("Accounts").Exists())
                throw new InvalidOperationException("Accounts configuration is missing.");


            // ==========================================
            // 3. CREATE REQUEST TOKEN INPUT
            // ==========================================

            var requestTokenInput = new RequestTokenInput();


            // ==========================================
            // 4. REGISTER ADAPTERS
            // ==========================================

            builder.Services.AddBrokerAuthentication(requestTokenInput.Read);
            builder.Services.AddBroker();
            builder.Services.AddMarketDataProvider(builder.Configuration);


            // ==========================================
            // 5. REGISTER APPLICATION SERVICES
            // ==========================================

            // Account-specific screening configuration
            builder.Services.AddScreeningConfiguration();

            // Existing application facades
            builder.Services.AddAuthenticationFacade();
            builder.Services.AddPortfolioFacade();
            builder.Services.AddSalesFacade();
            builder.Services.AddPurchaseFacade();


            // ==========================================
            // 6. REGISTER DESKTOP SERVICES
            // ==========================================

            builder.Services.AddSingleton(requestTokenInput);
            builder.Services.AddSingleton<IConfirmationService, ConfirmationService>();


            // ==========================================
            // 7. REGISTER VIEWMODELS
            // ==========================================

            builder.Services.AddSingleton<PortfolioViewModel>();
            builder.Services.AddSingleton<MainViewModel>();


            // ==========================================
            // 8. REGISTER WINDOWS
            // ==========================================

            builder.Services.AddSingleton<MainWindow>();


            // ==========================================
            // 9. BUILD APPLICATION HOST
            // ==========================================

            _host = builder.Build();


            // ==========================================
            // 10. VALIDATE REQUIRED DEPENDENCIES
            // ==========================================

            _ = _host.Services.GetRequiredService<IBrokerAuthentication>();
            _ = _host.Services.GetRequiredService<IBrokerSessionProvider<Kite>>();
            _ = _host.Services.GetRequiredService<IBroker>();
            _ = _host.Services.GetRequiredService<IAuthenticationFacade>();
            _ = _host.Services.GetRequiredService<IPortfolioFacade>();
            _ = _host.Services.GetRequiredService<AccountScreeningRules>();
            _ = _host.Services.GetRequiredService<IPurchaseFacade>();
            _ = _host.Services.GetRequiredService<ISalesFacade>();


            // ==========================================
            // 11. START APPLICATION HOST
            // ==========================================

            await _host.StartAsync();


            // ==========================================
            // 12. RESOLVE MAIN WINDOW
            // ==========================================

            var window = _host.Services.GetRequiredService<MainWindow>();

            MainWindow = window;


            // ==========================================
            // 13. DISPLAY APPLICATION
            // ==========================================

            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "Application Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private async void Application_Exit(object sender, ExitEventArgs e)
    {
        if (_host is null)
            return;

        try
        {
            await _host.StopAsync();
        }
        finally
        {
            _host.Dispose();
        }
    }
}