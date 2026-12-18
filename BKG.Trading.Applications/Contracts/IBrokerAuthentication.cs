namespace BKG.Trading.Applications.Contracts;

public interface IBrokerAuthentication
{
    Task LoginAsync(string accountId);
    Task LogoutAsync(string accountId);
    Task<bool> IsLoggedInAsync(string accountId);
}