using BKG.Trading.Applications.Contracts;
using KiteConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Globalization;

namespace BKG.Trading.Adapters.Authentication;

public sealed class KiteBrokerAuthentication : IBrokerAuthentication, IBrokerSessionProvider<Kite>
{
    private readonly ILogger<KiteBrokerAuthentication> _logger;
    private readonly Func<string, string?> _promptForInput;
    private readonly IReadOnlyDictionary<string, AccountConfiguration> _accounts;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _accountLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _tokenCacheDirectory;

    public KiteBrokerAuthentication(IConfiguration configuration, ILogger<KiteBrokerAuthentication> logger, Func<string, string?> promptForInput)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _promptForInput = promptForInput ?? throw new ArgumentNullException(nameof(promptForInput));

        string? tokenCacheDirectory = configuration["BrokerAuthentication:TokenCacheDirectory"];
        // Compatibility with the existing trading adapter.
        if (string.IsNullOrWhiteSpace(tokenCacheDirectory))
            tokenCacheDirectory = configuration["Trading:BrokerTokenCacheDirectory"];
        if (string.IsNullOrWhiteSpace(tokenCacheDirectory))
            tokenCacheDirectory = AppContext.BaseDirectory;
        if (!Path.IsPathRooted(tokenCacheDirectory))
            throw new InvalidOperationException("The broker token cache directory must be an absolute path.");
        _tokenCacheDirectory = Path.GetFullPath(tokenCacheDirectory);

        _accounts = configuration.GetSection("Accounts")
        .GetChildren()
        .ToDictionary(
            section => section.Key,
            section => new AccountConfiguration(
                section["ApiKey"]?.Trim() is { Length: > 0 } apiKey
                    ? apiKey
                    : throw new InvalidOperationException($"Configuration '{section.Path}:ApiKey' is required."),
                section["ApiSecret"]?.Trim() is { Length: > 0 } apiSecret
                    ? apiSecret
                    : throw new InvalidOperationException($"Configuration '{section.Path}:ApiSecret' is required."),
                section["TokenFilePrefix"]?.Trim() is { Length: > 0 } prefix
                    ? prefix
                    : throw new InvalidOperationException($"Configuration '{section.Path}:TokenFilePrefix' is required."),
                configuration["BrokerAuthentication:TokenFile:DateFormat"] ?? "ddMMyyyy",
                configuration["BrokerAuthentication:TokenFile:Suffix"] ?? "_kitetoken",
                configuration["BrokerAuthentication:TokenFile:Extension"] ?? ".txt"),
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task LoginAsync(string accountId)
    {
        var account = _accounts[accountId];
        var accountLock = GetAccountLock(accountId);

        await accountLock.WaitAsync();

        try
        {
            string tokenPath = Path.Combine(_tokenCacheDirectory, account.TokenFileName);

            var kite = new Kite(account.ApiKey);

            if (await TryReuseCachedSessionAsync(kite, tokenPath, accountId))
                return;

            await PerformInteractiveLoginAsync(kite, account, tokenPath, accountId);
        }
        finally
        {
            accountLock.Release();
        }
    }
    private async Task<bool> TryReuseCachedSessionAsync(Kite kite, string tokenPath, string accountId)
    {
        string? cachedToken = await ReadCachedTokenAsync(tokenPath);
        if (cachedToken is null)
            return false;

        kite.SetAccessToken(cachedToken);

        if (await IsSessionValidAsync(kite))
        {
            _logger.LogInformation("Existing broker session reused. Account={AccountId}", accountId);
            return true;
        }

        File.Delete(tokenPath);

        return false;
    }
    private async Task PerformInteractiveLoginAsync(Kite kite, AccountConfiguration account, string tokenPath, string accountId)
    {
        _logger.LogInformation("Interactive broker login required. Account={AccountId}", accountId);

        string loginUrl = kite.GetLoginURL();

        string? requestToken = _promptForInput(
            $"Open this URL in your browser:{Environment.NewLine}" +
            $"{loginUrl}{Environment.NewLine}" +
            "Paste the request_token from the redirect URL:");

        if (string.IsNullOrWhiteSpace(requestToken))
            throw new InvalidOperationException("A request token is required for broker login.");

        var user = await Task.Run(() => kite.GenerateSession(requestToken.Trim(), account.ApiSecret));

        string accessToken = user.AccessToken;

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("Broker did not return an access token.");
        }

        kite.SetAccessToken(accessToken);

        if (!await IsSessionValidAsync(kite))
        {
            throw new InvalidOperationException("Broker authentication succeeded, but session validation failed.");
        }

        Directory.CreateDirectory(_tokenCacheDirectory);
        await File.WriteAllTextAsync(tokenPath, accessToken);

        _logger.LogInformation("Broker authentication completed. Account={AccountId}", accountId);
    }

    public async Task LogoutAsync(string accountId)
    {
        var account = _accounts[accountId];
        var accountLock = GetAccountLock(accountId);

        await accountLock.WaitAsync();

        try
        {
            string tokenPath = Path.Combine(_tokenCacheDirectory, account.TokenFileName);
            if (File.Exists(tokenPath))
            {
                string accessToken = (await File.ReadAllTextAsync(tokenPath)).Trim();

                if (!string.IsNullOrWhiteSpace(accessToken))
                {
                    var kite = new Kite(account.ApiKey);
                    await Task.Run(() => kite.InvalidateAccessToken(accessToken));
                }
            }

            if (Directory.Exists(_tokenCacheDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(_tokenCacheDirectory, account.TokenFilePattern))
                {
                    File.Delete(file);
                }
            }

            _logger.LogInformation("Broker session invalidated and token cache cleared. Account={AccountId}", accountId);
        }
        finally
        {
            accountLock.Release();
        }
    }

    public async Task<bool> IsLoggedInAsync(string accountId)
    {
        var account = _accounts[accountId];
        var accountLock = GetAccountLock(accountId);

        await accountLock.WaitAsync();

        try
        {
            string? accessToken = await ReadCachedTokenAsync(Path.Combine(_tokenCacheDirectory, account.TokenFileName));

            if (accessToken is null)
                return false;

            var kite = new Kite(account.ApiKey);

            kite.SetAccessToken(accessToken);

            return await IsSessionValidAsync(kite);
        }
        finally
        {
            accountLock.Release();
        }
    }

    private static async Task<string?> ReadCachedTokenAsync(string tokenPath)
    {
        if (!File.Exists(tokenPath))
            return null;

        if (File.GetLastWriteTime(tokenPath).Date != DateTime.Today)
            return null;

        string token = (await File.ReadAllTextAsync(tokenPath)).Trim();

        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    private static async Task<bool> IsSessionValidAsync(Kite kite)
    {
        try
        {
            await Task.Run(() => kite.GetProfile());

            return true;
        }
        catch (TokenException)
        {
            return false;
        }
    }

    private SemaphoreSlim GetAccountLock(string accountId)
    {
        return _accountLocks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
    }

    public async Task<Kite> GetActiveSessionAsync(string accountId)
    {
        var account = _accounts[accountId];
        var accountLock = GetAccountLock(accountId);

        await accountLock.WaitAsync();

        try
        {
            string tokenPath = Path.Combine(_tokenCacheDirectory, account.TokenFileName);

            string? accessToken = await ReadCachedTokenAsync(tokenPath);

            if (accessToken is null)
            {
                throw new InvalidOperationException($"Account '{accountId}' is not logged in. Please login first.");
            }

            var kite = new Kite(account.ApiKey);
            kite.SetAccessToken(accessToken);

            if (!await IsSessionValidAsync(kite))
            {
                File.Delete(tokenPath);

                throw new InvalidOperationException($"Broker session for account '{accountId}' is invalid or expired. Please login again.");
            }

            return kite;
        }
        finally
        {
            accountLock.Release();
        }
    }

    private sealed record AccountConfiguration(string ApiKey, string ApiSecret, string TokenFilePrefix, string DateFormat, string TokenFileSuffix, string TokenFileExtension)
    {
        public string TokenFileName => $"{TokenFilePrefix}_{DateTime.Today.ToString(DateFormat, CultureInfo.InvariantCulture)}{TokenFileSuffix}{TokenFileExtension}";

        public string TokenFilePattern => $"{TokenFilePrefix}_*{TokenFileSuffix}{TokenFileExtension}";
    }
}