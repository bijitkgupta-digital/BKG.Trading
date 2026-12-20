using BKG.Trading.Applications.Facades;
using BKG.Trading.Desktop.Models;
using BKG.Trading.Desktop.Services;
using BKG.Trading.Desktop.ViewModels.SwingTrading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Configuration;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace BKG.Trading.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IAuthenticationFacade _authenticationFacade;
    private readonly RequestTokenInput _requestTokenInput;
    private readonly PortfolioViewModel _portfolioViewModel;
    public PortfolioViewModel Portfolio => _portfolioViewModel;
    public ObservableCollection<TradingAccount> Accounts { get; } = [];

    [ObservableProperty]
    private TradingAccount? selectedAccount;

    [ObservableProperty]
    private string requestToken = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isAccountSelectionVisible = true;

    [ObservableProperty]
    private bool isBrokerLoginVisible;

    [ObservableProperty]
    private bool isWorkspaceVisible;

    [ObservableProperty]
    private string selectedPage = "SwingTrading";

    [ObservableProperty]
    private string pageTitle = "Swing Trading in Stock";

    public string AccountName => SelectedAccount?.DisplayName ?? string.Empty;

    public bool IsSwingTradingSelected => SelectedPage == "SwingTrading";

    public bool IsEtfAveragingSelected => SelectedPage == "EtfAveraging";

    public MainViewModel(IConfiguration configuration, IAuthenticationFacade authenticationFacade, RequestTokenInput requestTokenInput, PortfolioViewModel portfolioViewModel)
    {
        _authenticationFacade = authenticationFacade;
        _requestTokenInput = requestTokenInput;
        _portfolioViewModel = portfolioViewModel;
        LoadAccounts(configuration);
    }

    partial void OnSelectedAccountChanged(TradingAccount? value)
    {
        OnPropertyChanged(nameof(AccountName));
    }

    partial void OnSelectedPageChanged(string value)
    {
        OnPropertyChanged(nameof(IsSwingTradingSelected));
        OnPropertyChanged(nameof(IsEtfAveragingSelected));
    }

    private void LoadAccounts(IConfiguration configuration)
    {
        foreach (IConfigurationSection account in configuration.GetSection("Accounts").GetChildren())
        {
            string? displayName = account["DisplayName"];

            string? apiKey = account["ApiKey"];

            if (string.IsNullOrWhiteSpace(displayName))
                continue;

            Accounts.Add(new TradingAccount(account.Key, displayName, apiKey ?? string.Empty));
        }

        SelectedAccount = Accounts.FirstOrDefault();
    }

    [RelayCommand]
    private async Task ContinueWithAccountAsync()
    {
        if (SelectedAccount is null || IsBusy)
            return;

        ErrorMessage = string.Empty;

        IsBusy = true;

        try
        {
            bool isAuthenticated = await _authenticationFacade.IsLoggedInAsync(SelectedAccount.AccountId);

            if (isAuthenticated)
            {
                await OpenWorkspaceAsync();
            }
            else
            {
                IsAccountSelectionVisible = false;

                IsBrokerLoginVisible = true;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenBrokerLoginAsync()
    {
        if (SelectedAccount is null)
            return;

        if (string.IsNullOrWhiteSpace(SelectedAccount.ApiKey))
        {
            ErrorMessage = "Broker API key is not configured.";
            return;
        }

        try
        {
            ErrorMessage = string.Empty;

            string loginUrl = "https://kite.zerodha.com/connect/login" + "?v=3&api_key=" + Uri.EscapeDataString(SelectedAccount.ApiKey);

            await Task.Run(() => Process.Start(
                new ProcessStartInfo
                {
                    FileName = loginUrl,
                    UseShellExecute = true
                }));
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (SelectedAccount is null || IsBusy)
            return;

        if (string.IsNullOrWhiteSpace(RequestToken))
        {
            ErrorMessage = "Please enter the request token.";
            return;
        }

        IsBusy = true;

        ErrorMessage = string.Empty;

        try
        {
            string token = ExtractRequestToken(RequestToken);

            _requestTokenInput.SetToken(token);

            RequestToken = string.Empty;

            await _authenticationFacade.LoginAsync(SelectedAccount.AccountId);

            bool authenticated = await _authenticationFacade.IsLoggedInAsync(SelectedAccount.AccountId);

            if (!authenticated)
            {
                throw new InvalidOperationException("Broker authentication could not be verified.");
            }

            await OpenWorkspaceAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            _requestTokenInput.Clear();

            RequestToken = string.Empty;

            IsBusy = false;
        }
    }

    private static string ExtractRequestToken(string input)
    {
        string value = input.Trim();

        // Allow either a raw token or the complete redirect URL.

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
            return value;

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            throw new InvalidOperationException("Invalid broker redirect URL.");
        }

        string query = uri.Query.TrimStart('?');

        foreach (string parameter in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = parameter.Split('=', 2);

            if (parts.Length == 2 && parts[0].Equals("request_token", StringComparison.OrdinalIgnoreCase))
            {
                string token = Uri.UnescapeDataString(parts[1]);

                if (!string.IsNullOrWhiteSpace(token))
                    return token;
            }
        }

        throw new InvalidOperationException("Request token was not found in the redirect URL.");
    }

    [RelayCommand]
    private void ChangeAccount()
    {
        if (IsBusy)
            return;

        RequestToken = string.Empty;

        ErrorMessage = string.Empty;

        _requestTokenInput.Clear();

        IsBrokerLoginVisible = false;

        IsAccountSelectionVisible = true;
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        if (SelectedAccount is null || IsBusy)
            return;

        IsBusy = true;

        ErrorMessage = string.Empty;

        try
        {
            await _authenticationFacade.LogoutAsync(SelectedAccount.AccountId);

            _requestTokenInput.Clear();

            RequestToken = string.Empty;

            IsWorkspaceVisible = false;

            IsBrokerLoginVisible = false;

            IsAccountSelectionVisible = true;

            SelectedAccount = Accounts.FirstOrDefault();
            _portfolioViewModel.Clear();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ShowSwingTradingAsync()
    {
        SelectedPage = "SwingTrading";

        PageTitle = "Swing Trading in Stock";

        if (SelectedAccount is null)
            return;

        await _portfolioViewModel.LoadAsync(SelectedAccount.AccountId);
    }

    [RelayCommand]
    private void ShowEtfAveraging()
    {
        SelectedPage = "EtfAveraging";

        PageTitle = "ETF Averaging";
    }

    private async Task OpenWorkspaceAsync()
    {
        if (SelectedAccount is null)
            return;

        IsAccountSelectionVisible = false;

        IsBrokerLoginVisible = false;

        IsWorkspaceVisible = true;

        await ShowSwingTradingAsync();
    }
}