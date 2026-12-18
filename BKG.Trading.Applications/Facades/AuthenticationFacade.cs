using BKG.Trading.Applications.Contracts;

namespace BKG.Trading.Applications.Facades;

public sealed class AuthenticationFacade : IAuthenticationFacade
{
    private readonly IBrokerAuthentication _authenticator;

    public AuthenticationFacade(IBrokerAuthentication authentication)
    {
        _authenticator = authentication ?? throw new ArgumentNullException(nameof(authentication));
    }

    public Task LoginAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        return _authenticator.LoginAsync(accountId);
    }

    public Task LogoutAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        return _authenticator.LogoutAsync(accountId);
    }

    public Task<bool> IsLoggedInAsync(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        return _authenticator.IsLoggedInAsync(accountId);
    }
}
