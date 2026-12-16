using BKG.Trading.Domain.Entity;
using FyersCSharpSDK;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using System.Globalization;

namespace BKG.Trading.Adapters;

public sealed class FyersClient
{
    private const string TokenFileName = "access_token.txt";

    private readonly string _tokenFilePath;
    private readonly FyersSettings _settings;
    private readonly ILogger<FyersClient>? _logger;
    private readonly string _appId;
    private readonly string _secretKey;
    private readonly string _redirectUri;
    private readonly Func<string, string?> _promptForInput;

    private string _accessToken = string.Empty;

    private FyersClient(
        string appId,
        string secretKey,
        string redirectUri,
        FyersSettings settings,
        Func<string, string?> promptForInput,
        ILogger<FyersClient>? logger,
        string tokenCacheDirectory)
    {
        _tokenFilePath = GetTokenFilePath(tokenCacheDirectory);
        _settings = settings;
        _logger = logger;
        _appId = appId;
        _secretKey = secretKey;
        _redirectUri = redirectUri;
        _promptForInput = promptForInput;
    }

    public static void ClearCachedAccessToken(string? tokenCacheDirectory = null)
    {
        string cacheDirectory = tokenCacheDirectory ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(cacheDirectory);
        File.Delete(Path.Combine(cacheDirectory, TokenFileName));
    }

    public static async Task<FyersClient> CreateAsync(
        string appId,
        string secretKey,
        string redirectUri,
        FyersSettings settings,
        Func<string, string?> promptForInput,
        ILogger<FyersClient>? logger = null,
        string? tokenCacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(promptForInput);
        settings.Validate();

        string cacheDirectory = string.IsNullOrWhiteSpace(tokenCacheDirectory)
            ? AppContext.BaseDirectory
            : tokenCacheDirectory;
        var client = new FyersClient(appId, secretKey, redirectUri, settings, promptForInput, logger, cacheDirectory);
        await client.AuthenticateAsync();
        return client;
    }

    private static string GetTokenFilePath(string tokenCacheDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenCacheDirectory);
        Directory.CreateDirectory(tokenCacheDirectory);
        return Path.Combine(tokenCacheDirectory, TokenFileName);
    }

    public async Task<IDictionary<string, decimal>> GetLtpsAsync(IEnumerable<string> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);

        var symbolList = symbols
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (symbolList.Count == 0)
        {
            return new Dictionary<string, decimal>(
                StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, decimal>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var batch in Batch(symbolList, _settings.MaximumSymbolsPerRequest))
        {
            List<StockModel> quotes =
                await FetchLTPBatchAsync(batch);

            foreach (var quote in quotes)
            {
                string symbol = NormalizeSymbol(quote.Symbol);
                if (decimal.TryParse(quote.TT, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal ltp))
                {
                    result[symbol] = ltp;
                }
            }
        }

        _logger?.LogInformation("FYERS LTP fetch completed. SymbolCount={SymbolCount}", result.Count);

        return result;
    }

    private async Task AuthenticateAsync()
    {
        _accessToken = await GetAccessTokenAsync();

        var fyers = FyersClass.Instance;

        fyers.ClientId = _appId;
        fyers.AccessToken = _accessToken;

        var profile = await fyers.GetProfile();

        if (profile?.Item1 == null)
        {
            throw new InvalidOperationException(
                $"Authentication validation failed: {profile?.Item2}");
        }

        _logger?.LogInformation("FYERS authentication successful for profile {ProfileName}", profile.Item1.Name);
    }

    private async Task<string> GetAccessTokenAsync()
    {
        if (File.Exists(_tokenFilePath))
        {
            var tokenDate = File.GetLastWriteTime(_tokenFilePath).Date;

            if (tokenDate == DateTime.Today)
            {
                string token = await File.ReadAllTextAsync(_tokenFilePath);

                if (!string.IsNullOrWhiteSpace(token))
                    return token.Trim();
            }
        }

        var fyers = FyersClass.Instance;

        fyers.GetGenerateCode(
            _appId,
            _secretKey,
            _redirectUri);

        string authCode = _promptForInput("Paste auth_code from redirected URL: ")?.Trim()
            ?? throw new InvalidOperationException(
                "Auth code cannot be empty.");

        string appHashId =
            Utility.GenerateAppHashID(
                _appId,
                _secretKey);

        JObject tokenResponse =
            await fyers.GenerateToken(
                _secretKey,
                _redirectUri,
                authCode,
                appHashId);

        string? accessToken =
            tokenResponse?["TOKEN"]?.ToString();

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException(
                $"Unable to retrieve access token. Response: {tokenResponse}");
        }

        await File.WriteAllTextAsync(
            _tokenFilePath,
            accessToken);

        return accessToken;
    }

    private async Task<List<StockModel>> FetchLTPBatchAsync(IEnumerable<string> symbols)
    {
        var fyersSymbols = symbols
            .Select(s => $"NSE:{s}-EQ")
            .ToList();

        var fyers = FyersClass.Instance;

        Tuple<List<StockModel>, JObject> response =
            await fyers.GetStockQuotesV2(fyersSymbols);

        await Task.Delay(_settings.ApiDelayMilliseconds);

        if (response?.Item1 == null)
        {
            throw new InvalidOperationException(
                $"FYERS quote request failed. {response?.Item2}");
        }

        return response.Item1;
    }

    private static string NormalizeSymbol(string fyersSymbol)
    {
        return fyersSymbol
            .Replace("NSE:", "", StringComparison.OrdinalIgnoreCase)
            .Replace("-EQ", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static IEnumerable<List<string>> Batch(List<string> source, int batchSize)
    {
        for (int i = 0; i < source.Count; i += batchSize)
        {
            yield return source
                .Skip(i)
                .Take(batchSize)
                .ToList();
        }
    }

    public async Task<decimal> GetLtpAsync(string symbol)
    {
        IDictionary<string, decimal> prices = await GetLtpsAsync(new[] { symbol });
        if (prices.TryGetValue(symbol, out decimal price))
        {
            return price;
        }

        throw new InvalidOperationException($"Fyers returned no quote for symbol '{symbol}'.");
    }
}