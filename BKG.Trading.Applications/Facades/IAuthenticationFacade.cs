using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public interface IAuthenticationFacade
    {
        Task LoginAsync(string accountId);
        Task LogoutAsync(string accountId);
        Task<bool> IsLoggedInAsync(string accountId);
    }
}
