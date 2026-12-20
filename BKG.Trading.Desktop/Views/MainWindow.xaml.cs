using System.ComponentModel;
using System.Windows;

using BKG.Trading.Applications.Facades;
using BKG.Trading.Desktop.ViewModels;

using Microsoft.Extensions.Logging;

namespace BKG.Trading.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly IAuthenticationFacade _authenticationFacade;
    private readonly ILogger<MainWindow> _logger;

    private bool _allowClose;
    private bool _isClosing;

    public MainWindow(MainViewModel viewModel, IAuthenticationFacade authenticationFacade, ILogger<MainWindow> logger)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _authenticationFacade = authenticationFacade;
        _logger = logger;

        DataContext = viewModel;
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
            return;

        // Temporarily prevent closing while logout executes.
        e.Cancel = true;

        if (_isClosing)
            return;

        _isClosing = true;

        try
        {
            // Logout only when the trading workspace is active.
            if (_viewModel.IsWorkspaceVisible && _viewModel.SelectedAccount is not null)
            {
                string accountId = _viewModel.SelectedAccount.AccountId;

                await _authenticationFacade.LogoutAsync(accountId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to logout during application shutdown.");

            MessageBox.Show(
                "Unable to complete broker logout. " +
                "The application will now close.",
                "Logout Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _allowClose = true;

            Close();
        }
    }
}