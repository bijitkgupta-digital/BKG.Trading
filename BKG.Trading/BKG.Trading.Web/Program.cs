using BKG.Trading.Adapters;
using BKG.Trading.Applications.StockSwing;
using BKG.Trading.DependencyInjection;
using BKG.Trading.Domain.Entity;
using BKG.Trading.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
string sourceSettingsPath = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "BKG.Trading.Console", "appsettings.json"));
string publishedSettingsPath = Path.Combine(builder.Environment.ContentRootPath, "trading-appsettings.json");
builder.Configuration.AddJsonFile(File.Exists(sourceSettingsPath) ? sourceSettingsPath : publishedSettingsPath, optional: false, reloadOnChange: true);
builder.Services.AddDistributedMemoryCache();
builder.Services.AddMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = "BKG.Trading.Web.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.IdleTimeout = TimeSpan.FromHours(4);
});
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

TradingSettings settings = builder.Configuration.GetSection("Trading").Get<TradingSettings>() ?? new();
settings.Validate();
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<TradingServiceFactory>();

WebApplication app = builder.Build();
app.Urls.Add("http://127.0.0.1:5080");
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self'; script-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    await next();
});
app.UseStaticFiles();
app.UseSession();

var formRoutes = app.MapGroup("");
formRoutes.AddEndpointFilter(async (invocation, next) =>
{
    try
    {
        IAntiforgery antiforgery = invocation.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        await antiforgery.ValidateRequestAsync(invocation.HttpContext);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest("The form token is invalid or expired. Reload the page and try again.");
    }

    return await next(invocation);
});

app.MapGet("/", async (HttpContext context, IConfiguration configuration, IMemoryCache cache, IAntiforgery antiforgery, string? logoutWarning) =>
{
    await context.Session.LoadAsync();
    TradingWebSession session = GetSession(context, cache);
    if (string.Equals(logoutWarning, "token-cache", StringComparison.Ordinal))
    {
        session.Notice = "You are logged out, but the broker token cache could not be removed. Check the application logs before logging in again.";
    }

    AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
    string[] accounts = configuration.GetSection("Accounts").GetChildren()
        .Select(account => account.Key)
        .OrderBy(account => account, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    return Results.Content(RenderPage(session, accounts, settings, tokens.RequestToken ?? string.Empty), "text/html; charset=utf-8");
});

formRoutes.MapPost("/login", async (HttpContext context, IConfiguration configuration, ILogger<Program> logger, TradingServiceFactory factory, IMemoryCache cache, ILoggerFactory loggerFactory) =>
{
    await context.Session.LoadAsync();
    TradingWebSession session = GetSession(context, cache);
    IFormCollection form = await context.Request.ReadFormAsync();
    string accountId = form["accountId"].ToString().Trim();
    IConfigurationSection? account = configuration.GetSection("Accounts").GetChildren()
        .FirstOrDefault(item => string.Equals(item.Key, accountId, StringComparison.OrdinalIgnoreCase));

    if (account is null)
    {
        session.Error = "Choose an account from the configured account list.";
        return Results.Redirect("/");
    }

    if (session.GetServiceProvider() is not null || session.IsLoggingIn)
    {
        session.Error = "Log out of the current account before starting another login.";
        return Results.Redirect("/");
    }

    session.AccountId = account.Key;
    session.Error = null;
    session.Notice = null;
    session.IsLoggingIn = true;
    logger.LogInformation("Web login started. Account={AccountId}", account.Key);

    _ = Task.Run(async () =>
    {
        try
        {
            IServiceProvider provider = await factory.BuildAsync(
                configuration,
                loggerFactory,
                settings,
                account.Key,
                session.RequestInput);
            session.SetServiceProvider(provider);
            logger.LogInformation("Web login completed. Account={AccountId}", account.Key);
        }
        catch (Exception exception)
        {
            if (!session.IsLoggedOut)
            {
                session.IsLoggingIn = false;
                session.Error = exception.Message;
                logger.LogError(exception, "Web login failed. Account={AccountId}", account.Key);
            }
        }
    });

    return Results.Redirect("/");
});

formRoutes.MapPost("/login/input", async (HttpContext context, IMemoryCache cache) =>
{
    await context.Session.LoadAsync();
    TradingWebSession session = GetSession(context, cache);
    IFormCollection form = await context.Request.ReadFormAsync();
    string input = form["input"].ToString().Trim();

    if (input.Length == 0 || input.Length > 4096 || !session.SubmitInput(input))
    {
        session.Error = "No login input is waiting. Restart login and submit the requested code promptly.";
    }
    else
    {
        session.Error = null;
        session.Notice = "Login code submitted. Waiting for broker authentication...";
    }

    return Results.Redirect("/");
});

formRoutes.MapPost("/action", async (HttpContext context, IMemoryCache cache, ILogger<Program> logger) =>
{
    await context.Session.LoadAsync();
    TradingWebSession session = GetSession(context, cache);
    IFormCollection form = await context.Request.ReadFormAsync();
    string action = form["action"].ToString();
    IServiceProvider? provider = session.GetServiceProvider();
    if (provider is null)
    {
        session.Error = "Log in to an account before running a trading action.";
        return Results.Redirect("/");
    }

    await session.OperationLock.WaitAsync();
    try
    {
        session.Error = null;
        switch (action)
        {
            case "EtfPurchase":
            {
                session.StockPurchasePlan = null;
                session.StockPreviewExpiresAt = null;
                session.SellTargetOptions = null;
                session.SellPreviewExpiresAt = null;
                logger.LogInformation("Web ETF purchase requested. Account={AccountId}", session.AccountId);
                ETFPurchaseResult result = await provider.GetRequiredService<ETFAverageService>().PurchaseAsync();
                session.Notice = result.Purchases.Count == 0
                    ? "ETF purchase scan completed. No orders were placed."
                    : "ETF purchase completed: " + string.Join("; ", result.Purchases.Select(purchase => $"{purchase.Symbol} - {purchase.UnitsPurchased} units at {purchase.Ltp:N2}"));
                break;
            }
            case "StockPreview":
            {
                session.IsProgressPanelVisible = false;
                session.StockPurchasePlan = null;
                session.StockPreviewExpiresAt = null;
                session.SellTargetOptions = null;
                session.SellPreviewExpiresAt = null;
                logger.LogInformation("Web stock swing preview requested. Account={AccountId}", session.AccountId);
                session.StockPurchasePlan = await provider.GetRequiredService<StockSwingService>().GetPurchasePlanAsync();
                if (session.StockPurchasePlan.Options.Count > 0)
                {
                    session.StockPreviewExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
                }

                session.Notice = session.StockPurchasePlan.Options.Count == 0
                    ? session.StockPurchasePlan.NoPurchaseReason ?? "No eligible stock purchases are available."
                    : "Review the stock order preview below before confirming.";
                break;
            }
            case "StockBuyOne":
            {
                StockPurchasePlan plan = session.StockPurchasePlan
                    ?? throw new InvalidOperationException("The stock purchase preview expired. Run the scan again.");
                if (session.StockPreviewExpiresAt is null || session.StockPreviewExpiresAt <= DateTimeOffset.UtcNow)
                {
                    session.StockPurchasePlan = null;
                    session.StockPreviewExpiresAt = null;
                    throw new InvalidOperationException("The stock purchase preview expired. Run the scan again.");
                }

                string requestedSymbol = form["symbol"].ToString();
                StockPurchaseOption option = plan.Options.FirstOrDefault(candidate =>
                    string.Equals(candidate.Symbol, requestedSymbol, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("The selected symbol is not in the current purchase preview.");
                session.StockPurchasePlan = new StockPurchasePlan(plan.AvailableMargin, plan.Options
                    .Where(candidate => !string.Equals(candidate.Symbol, option.Symbol, StringComparison.OrdinalIgnoreCase))
                    .ToArray())
                {
                    RankedStocks = plan.RankedStocks,
                    NoPurchaseReason = plan.NoPurchaseReason
                };
                StockPurchaseResult singleResult = await provider.GetRequiredService<StockSwingService>()
                    .PurchaseAsync(new[] { option });
                session.Notice = singleResult.Purchases.Count == 0
                    ? $"No order was placed for {option.Symbol}."
                    : $"Buy order placed: {option.Symbol} - {option.UnitsToPurchase} units at {option.Ltp:N2}.";
                logger.LogInformation("Web individual stock purchase completed. Account={AccountId}, Symbol={Symbol}, OrderCount={OrderCount}", session.AccountId, option.Symbol, singleResult.Purchases.Count);
                break;
            }
            case "StockConfirm":
            {
                StockPurchasePlan plan = session.StockPurchasePlan
                    ?? throw new InvalidOperationException("The stock purchase preview expired. Run the scan again.");
                if (session.StockPreviewExpiresAt is null || session.StockPreviewExpiresAt <= DateTimeOffset.UtcNow)
                {
                    session.StockPurchasePlan = null;
                    session.StockPreviewExpiresAt = null;
                    throw new InvalidOperationException("The stock purchase preview expired. Run the scan again.");
                }

                session.StockPurchasePlan = null;
                session.StockPreviewExpiresAt = null;
                if (plan.Options.Count == 0)
                {
                    throw new InvalidOperationException("There are no stock purchase options to confirm.");
                }

                StockPurchaseResult result = await provider.GetRequiredService<StockSwingService>().PurchaseAsync(plan.Options);
                session.Notice = result.Purchases.Count == 0
                    ? "No stock orders were placed."
                    : "Stock purchase completed: " + string.Join("; ", result.Purchases.Select(purchase => $"{purchase.Symbol} - {purchase.UnitsPurchased} units at {purchase.Ltp:N2}"));
                logger.LogInformation("Web stock purchase completed. Account={AccountId}, OrderCount={OrderCount}", session.AccountId, result.Purchases.Count);
                break;
            }
            case "ProgressToggle":
                session.IsProgressPanelVisible = !session.IsProgressPanelVisible;
                session.Notice = null;
                break;
            case "SellPreview":
            {
                session.IsProgressPanelVisible = false;
                session.StockPurchasePlan = null;
                session.StockPreviewExpiresAt = null;
                session.SellTargetOptions = null;
                session.SellPreviewExpiresAt = null;
                if (!decimal.TryParse(form["percentage"], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal percentage)
                    || percentage < TradingSettings.MinimumSellMarkupPercentage)
                {
                    throw new InvalidOperationException($"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%.");
                }

                session.SellTargetPercentage = percentage;
                session.SellTargetOptions = await provider.GetRequiredService<StockSwingService>().GetSellTargetOptionsAsync(percentage);
                if (session.SellTargetOptions.Count > 0)
                {
                    session.SellPreviewExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
                }

                session.Notice = session.SellTargetOptions.Count == 0
                    ? "No new sell orders are available."
                    : "Review the sell target preview below before confirming.";
                logger.LogInformation("Web sell target preview created. Account={AccountId}, Percentage={Percentage}, OrderCount={OrderCount}", session.AccountId, percentage, session.SellTargetOptions.Count);
                break;
            }
            case "SellConfirm":
            {
                IReadOnlyCollection<SellTargetOption> options = session.SellTargetOptions
                    ?? throw new InvalidOperationException("The sell target preview expired. Run the preview again.");
                if (session.SellPreviewExpiresAt is null || session.SellPreviewExpiresAt <= DateTimeOffset.UtcNow)
                {
                    session.SellTargetOptions = null;
                    session.SellPreviewExpiresAt = null;
                    throw new InvalidOperationException("The sell target preview expired. Run the preview again.");
                }

                session.SellTargetOptions = null;
                session.SellPreviewExpiresAt = null;
                if (options.Count == 0)
                {
                    throw new InvalidOperationException("There are no sell targets to confirm.");
                }

                IReadOnlyCollection<SellTargetPlacement> placements = await provider.GetRequiredService<StockSwingService>()
                    .SetSellTargetAsync(options, session.SellTargetPercentage);
                session.Notice = placements.Count == 0
                    ? "No sell orders were placed."
                    : "Sell target orders placed: " + string.Join("; ", placements.Select(placement => $"{placement.Symbol} - {placement.Quantity:N0} units at {placement.SellTargetPrice:N2} ({placement.OrderId})"));
                logger.LogInformation("Web sell targets placed. Account={AccountId}, OrderCount={OrderCount}", session.AccountId, placements.Count);
                break;
            }
            case "CancelPreview":
                session.StockPurchasePlan = null;
                session.StockPreviewExpiresAt = null;
                session.SellTargetOptions = null;
                session.SellPreviewExpiresAt = null;
                session.Notice = "Order preview cancelled. No orders were placed.";
                break;
            default:
                throw new InvalidOperationException("Unknown trading action.");
        }
    }
    catch (Exception exception)
    {
        session.Error = exception.Message;
        logger.LogError(exception, "Web trading action failed. Account={AccountId}, Action={Action}", session.AccountId, action);
    }
    finally
    {
        session.OperationLock.Release();
    }

    return Results.Redirect("/");
});

formRoutes.MapPost("/logout", async (HttpContext context, IMemoryCache cache, ILogger<Program> logger, TradingSettings settings) =>
{
    await context.Session.LoadAsync();
    TradingWebSession session = GetSession(context, cache);
    await session.OperationLock.WaitAsync();
    bool tokenCacheRemovalFailed = false;
    try
    {
        string? accountId = session.AccountId;
        logger.LogInformation("Web account logged out. Account={AccountId}", accountId);
        session.Logout();
        cache.Remove(context.Session.Id);

        try
        {
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                KiteConnectClient.ClearCachedAccessToken(accountId);
            }

            if (string.Equals(settings.PriceProvider, "Fyers", StringComparison.OrdinalIgnoreCase))
            {
                FyersClient.ClearCachedAccessToken();
            }
        }
        catch (IOException exception)
        {
            tokenCacheRemovalFailed = true;
            logger.LogError(exception, "Unable to remove broker token cache during logout. Account={AccountId}", accountId);
        }
        catch (UnauthorizedAccessException exception)
        {
            tokenCacheRemovalFailed = true;
            logger.LogError(exception, "Access denied removing broker token cache during logout. Account={AccountId}", accountId);
        }
        finally
        {
            context.Session.Clear();
            await context.Session.CommitAsync();
            context.Response.Cookies.Delete("BKG.Trading.Web.Session", new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Strict,
                Secure = context.Request.IsHttps,
                Path = "/"
            });
        }
    }
    finally
    {
        session.OperationLock.Release();
    }

    return Results.Redirect(tokenCacheRemovalFailed ? "/?logoutWarning=token-cache" : "/");
});

app.Run();

static TradingWebSession GetSession(HttpContext context, IMemoryCache cache)
{
    context.Session.SetString("TradingWebSession", "active");
    return cache.GetOrCreate(context.Session.Id, entry =>
    {
        entry.SlidingExpiration = TimeSpan.FromHours(4);
        entry.RegisterPostEvictionCallback((_, value, _, _) => (value as TradingWebSession)?.Dispose());
        return new TradingWebSession();
    })!;
}

static string RenderPage(TradingWebSession session, IReadOnlyCollection<string> accounts, TradingSettings settings, string requestToken)
{
    StringBuilder html = new();
    html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>BKG Trading</title>");
    if (session.IsLoggingIn && session.GetLoginPrompt() is null)
    {
        html.Append("<meta http-equiv=\"refresh\" content=\"3\">");
    }

    html.Append("<link rel=\"stylesheet\" href=\"/site.css?v=3\"><script src=\"/site.js\" defer></script></head><body><main class=\"wrap\"><header class=\"page-header\"><h1>BKG Trading</h1><p class=\"muted\">Trading Console functionality in a local web interface.</p></header>");

    if (!string.IsNullOrWhiteSpace(session.Error))
    {
        html.Append("<div class=\"notice error\">").Append(Encode(session.Error)).Append("</div>");
    }
    else if (!string.IsNullOrWhiteSpace(session.Notice))
    {
        html.Append("<div class=\"notice\">").Append(Encode(session.Notice)).Append("</div>");
    }

    IServiceProvider? provider = session.GetServiceProvider();
    if (provider is not null)
    {
        html.Append("<section class=\"card account-bar\"><div><h2>Account: ").Append(Encode(session.AccountId ?? string.Empty)).Append("</h2><p class=\"muted\">Broker session is active.</p></div><form method=\"post\" action=\"/logout\">");
        AppendToken(html, requestToken);
        html.Append("<button class=\"secondary\" type=\"submit\">Log out</button></form></section>");
        html.Append("<section class=\"card\"><h2>Trading actions</h2><p class=\"muted\">Choose an action. Buy and sell orders are reviewed before they are placed.</p><div class=\"actions-grid\"><form class=\"action-card\" method=\"post\" action=\"/action\" data-confirm=\"This runs the ETF purchase strategy and may place market orders. Continue?\">");
        AppendToken(html, requestToken);
        html.Append("<h3>ETF average purchase</h3><p>Evaluate configured ETF levels and place eligible purchases.</p><button name=\"action\" value=\"EtfPurchase\" type=\"submit\">Run ETF purchase</button></form><form class=\"action-card\" method=\"post\" action=\"/action\" data-loading-message=\"Fetching market data and preparing the stock preview...\">");
        AppendToken(html, requestToken);
        html.Append("<h3>Stock swing buys</h3><p>Scan and review ranked stocks before confirming any buy orders.</p><input type=\"hidden\" name=\"action\" value=\"StockPreview\"><button type=\"submit\">Scan stock buys</button><div class=\"loading-status\" data-loading-status role=\"status\" aria-live=\"polite\" hidden><span class=\"loading-spinner\" aria-hidden=\"true\"></span><span data-loading-text></span></div></form><form class=\"action-card\" method=\"post\" action=\"/action\"><div><h3>Sell targets</h3><p>Review target prices for eligible positions.</p></div><div><label for=\"percentage\">Sell target markup (%)</label><input id=\"percentage\" name=\"percentage\" type=\"number\" min=\"").Append(TradingSettings.MinimumSellMarkupPercentage.ToString(CultureInfo.InvariantCulture)).Append("\" step=\"0.01\" value=\"").Append(settings.SellTargetPercentage.ToString(CultureInfo.InvariantCulture)).Append("\"></div>");
        AppendToken(html, requestToken);
        html.Append("<button name=\"action\" value=\"SellPreview\" type=\"submit\">Preview sell targets</button></form><form class=\"action-card progress-action\" method=\"post\" action=\"/action\">");
        AppendToken(html, requestToken);
        html.Append("<h3>Progress &amp; Charts</h3><p>View trading progress and charts.</p><input type=\"hidden\" name=\"action\" value=\"ProgressToggle\"><button class=\"secondary\" type=\"submit\">").Append(session.IsProgressPanelVisible ? "Hide progress panel" : "View progress &amp; charts").Append("</button></form></div></section>");
        if (session.IsProgressPanelVisible)
        {
            html.Append("<section class=\"card progress-panel\"><div><h2>Progress &amp; Charts</h2><p class=\"muted\">Progress and chart details will be added here once the requirements are defined.</p></div><div class=\"progress-placeholder\" role=\"status\">Chart panel placeholder</div></section>");
        }

        AppendStockPreview(html, session, requestToken);
        AppendSellPreview(html, session, requestToken);
    }
    else if (session.IsLoggingIn)
    {
        string? prompt = session.GetLoginPrompt();
        html.Append("<section class=\"card login-card\"><div class=\"login-heading\"><span class=\"login-status-dot\" aria-hidden=\"true\"></span><div><h2>Connect to ").Append(Encode(session.AccountId ?? string.Empty)).Append("</h2><p class=\"muted\">Complete broker authentication to continue.</p></div></div>");
        if (prompt is null)
        {
            html.Append("<div class=\"login-waiting\"><span class=\"loading-spinner\" aria-hidden=\"true\"></span><span role=\"status\">Preparing broker login...</span></div>");
        }
        else
        {
            string? loginUrl = prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(value => Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps);
            bool requiresAuthCode = prompt.Contains("auth_code", StringComparison.OrdinalIgnoreCase);
            html.Append("<p class=\"login-instructions\">Sign in with your broker. After approval, copy the ").Append(requiresAuthCode ? "authorization code" : "request token").Append(" from the redirected page and paste it here.</p>");
            if (loginUrl is not null)
            {
                html.Append("<a class=\"button-link broker-login-link\" href=\"").Append(Encode(loginUrl)).Append("\" target=\"_blank\" rel=\"noopener noreferrer\">Open broker login page<span aria-hidden=\"true\">&rarr;</span></a>");
            }

            html.Append("<form class=\"broker-token-form\" method=\"post\" action=\"/login/input\">");
            AppendToken(html, requestToken);
            html.Append("<label for=\"input\">").Append(requiresAuthCode ? "Authorization code" : "Request token").Append("</label><div class=\"login-input-row\"><input id=\"input\" name=\"input\" type=\"text\" autocomplete=\"off\" placeholder=\"").Append(requiresAuthCode ? "Paste the authorization code" : "Paste the request token").Append("\" required maxlength=\"4096\"><button type=\"submit\">Continue</button></div><p class=\"muted login-footnote\">Your code is sent only to this local trading app.</p></form>");
        }

        html.Append("</section>");
    }
    else
    {
        html.Append("<section class=\"card login-card\"><h2>Choose account</h2><p class=\"muted login-instructions\">Select the trading account to connect.</p>");
        if (accounts.Count == 0)
        {
            html.Append("<p class=\"notice error\">No accounts are configured.</p>");
        }
        else
        {
            html.Append("<form class=\"row\" method=\"post\" action=\"/login\">");
            AppendToken(html, requestToken);
            html.Append("<div><label for=\"accountId\">Available account</label><select id=\"accountId\" name=\"accountId\" required>");
            foreach (string account in accounts)
            {
                html.Append("<option value=\"").Append(Encode(account)).Append("\"").Append(string.Equals(session.AccountId, account, StringComparison.OrdinalIgnoreCase) ? " selected" : string.Empty).Append(">").Append(Encode(account)).Append("</option>");
            }

            html.Append("</select></div><button type=\"submit\">Login</button></form>");
        }

        html.Append("<p class=\"muted login-footnote\">This app is available only on this computer.</p></section>");
    }

    html.Append("</main></body></html>");
    return html.ToString();
}

static void AppendStockPreview(StringBuilder html, TradingWebSession session, string requestToken)
{
    StockPurchasePlan? plan = session.StockPurchasePlan;
    if (plan is null)
    {
        return;
    }

    html.Append("<section class=\"card\"><h2>Stock buy preview</h2>");
    if (plan.RankedStocks.Count > 0)
    {
        html.Append("<h3>Swing stock ranking breakdown</h3><div class=\"table-scroll\"><table><thead><tr><th>Symbol</th><th>Total</th><th>Fresh</th><th>Pullback</th><th>Rel. strength</th><th>EMA20</th><th>Volume</th><th>Breakout</th><th>Trend</th><th>Momentum</th><th>RSI</th><th>EMA200</th></tr></thead><tbody>");
        foreach (RankedSwingStock stock in plan.RankedStocks)
        {
            html.Append("<tr><td>").Append(Encode(stock.Symbol)).Append("</td><td>").Append(stock.Score.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.TrendFreshnessScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.IntradayPullbackScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.RelativeStrengthScore.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.Ema20DistanceScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.VolumeScore.ToString("N1", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.BreakoutScore.ToString("N1", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.TrendStrengthScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.MomentumScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.RsiScore.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(stock.Ema200Score.ToString("N0", CultureInfo.InvariantCulture)).Append("</td></tr>");
        }

        html.Append("</tbody></table></div>");
    }

    if (plan.Options.Count == 0)
    {
        html.Append("<p>").Append(Encode(plan.NoPurchaseReason ?? "No eligible stocks were found.")).Append("</p>");
    }
    else
    {
        html.Append("<p>Available capital: ").Append(plan.AvailableMargin.ToString("N2", CultureInfo.InvariantCulture)).Append("</p><div class=\"table-scroll\"><table><thead><tr><th>Symbol</th><th>Price</th><th>Units</th><th>Capital allocation</th><th>Action</th></tr></thead><tbody>");
        foreach (StockPurchaseOption option in plan.Options)
        {
            html.Append("<tr><td>").Append(Encode(option.Symbol)).Append("</td><td>").Append(option.Ltp.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td>").Append(option.UnitsToPurchase).Append("</td><td>").Append(option.CapitalAllocation.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td><form method=\"post\" action=\"/action\" data-confirm=\"Place a buy order for ").Append(Encode(option.Symbol)).Append("?\">");
            AppendToken(html, requestToken);
            html.Append("<input type=\"hidden\" name=\"action\" value=\"StockBuyOne\"><input type=\"hidden\" name=\"symbol\" value=\"").Append(Encode(option.Symbol)).Append("\"><button class=\"buy-button\" type=\"submit\">BUY</button></form></td></tr>");
        }

        html.Append("</tbody></table></div><p><strong>Total: ").Append(plan.Options.Sum(option => option.CapitalAllocation).ToString("N2", CultureInfo.InvariantCulture)).Append("</strong></p><div class=\"actions\"><form method=\"post\" action=\"/action\" data-confirm=\"Place buy orders for all remaining stocks in this preview?\">");
        AppendToken(html, requestToken);
        html.Append("<input type=\"hidden\" name=\"action\" value=\"StockConfirm\"><button type=\"submit\">Buy All</button></form>");
        AppendCancelButton(html, requestToken);
        html.Append("</div>");
    }

    html.Append("</section>");
}

static void AppendSellPreview(StringBuilder html, TradingWebSession session, string requestToken)
{
    IReadOnlyCollection<SellTargetOption>? options = session.SellTargetOptions;
    if (options is null)
    {
        return;
    }

    html.Append("<section class=\"card\"><h2>Sell target preview (").Append(session.SellTargetPercentage.ToString("N2", CultureInfo.InvariantCulture)).Append("%)</h2>");
    if (options.Count == 0)
    {
        html.Append("<p>No new sell orders are available.</p>");
    }
    else
    {
        html.Append("<div class=\"table-scroll\"><table><thead><tr><th>Symbol</th><th>Units</th><th>Average price</th><th>Current price</th><th>Target price</th><th>Order type</th></tr></thead><tbody>");
        foreach (SellTargetOption option in options)
        {
            PositionedStock position = option.Position;
            html.Append("<tr><td>").Append(Encode(position.Symbol)).Append("</td><td>").Append(position.Quantity.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(position.AveragePrice.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td>").Append(position.LastPrice.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td>").Append(option.SellTargetPrice.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td>").Append(Encode(option.OrderType)).Append("</td></tr>");
        }

        html.Append("</tbody></table></div><div class=\"actions\"><form method=\"post\" action=\"/action\" data-confirm=\"Place these sell orders?\">");
        AppendToken(html, requestToken);
        html.Append("<button name=\"action\" value=\"SellConfirm\" type=\"submit\">Confirm sell orders</button></form>" );
        AppendCancelButton(html, requestToken);
        html.Append("</div>");
    }

    html.Append("</section>");
}

static void AppendCancelButton(StringBuilder html, string requestToken)
{
    html.Append("<form method=\"post\" action=\"/action\">");
    AppendToken(html, requestToken);
    html.Append("<button class=\"secondary\" name=\"action\" value=\"CancelPreview\" type=\"submit\">Cancel preview</button></form>");
}

static void AppendToken(StringBuilder html, string requestToken)
{
    html.Append("<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\">");
}

static string Encode(string value)
{
    return WebUtility.HtmlEncode(value);
}
