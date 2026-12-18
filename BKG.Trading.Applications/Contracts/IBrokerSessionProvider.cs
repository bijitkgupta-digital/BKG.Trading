using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Contracts
{
    public interface IBrokerSessionProvider<TSession>
    {
        Task<TSession> GetActiveSessionAsync(string accountId);
    }
}
