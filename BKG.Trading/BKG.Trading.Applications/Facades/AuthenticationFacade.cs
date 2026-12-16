using System;
using System.Collections.Generic;
using System.Text;

namespace BKG.Trading.Applications.Facades
{
    public class AuthenticationFacade : IAuthenticationFacade
    {
        public Task<bool> IsLoggedInAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task LoginAsync(string accountId)
        {
            throw new NotImplementedException();
        }

        public Task LogoutAsync(string accountId)
        {
            throw new NotImplementedException();
        }
    }
}
