namespace BKG.Trading.Applications.Contracts
{
    public interface IBrokerSessionProvider<TSession>
    {
        Task<TSession> GetActiveSessionAsync(string accountId);
    }
}
