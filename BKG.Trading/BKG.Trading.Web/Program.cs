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

public class Program
{
    public static async Task Main(string[] args)
    {
        WebApplicationOptions applicationOptions = new()
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        };
        var builder = WebApplication.CreateBuilder(applicationOptions);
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
            Dictionary<string, string> accounts = configuration.GetSection("Accounts").GetChildren()
                .ToDictionary(account => account.Key, account => account["DisplayName"] ?? account.Key, StringComparer.OrdinalIgnoreCase);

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

            long loginAttemptId = session.StartLogin(account.Key);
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
                    session.SetServiceProvider(provider, loginAttemptId);
                    logger.LogInformation("Web login completed. Account={AccountId}", account.Key);
                }
                catch (Exception exception)
                {
                    if (session.IsCurrentLogin(loginAttemptId))
                    {
                        session.IsLoggingIn = false;
                        session.Error = exception.Message;
                        logger.LogError(exception, "Web login failed. Account={AccountId}", account.Key);
                    }
                }
            });

            return Results.Redirect("/");
        });

        formRoutes.MapPost("/login/change-account", async (HttpContext context, IMemoryCache cache, ILogger<Program> logger) =>
        {
            await context.Session.LoadAsync();
            TradingWebSession session = GetSession(context, cache);
            string? accountId = session.AccountId;
            session.ChangeAccount();
            logger.LogInformation("Broker login cancelled to change account. PreviousAccount={AccountId}", accountId);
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
                            session.StockCapitalUsed = 0;
                            session.CompletedStockSymbols.Clear();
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
                            StockPurchaseResult singleResult = await provider.GetRequiredService<StockSwingService>()
                        .PurchaseAsync(new[] { option });
                            if (singleResult.Purchases.Count > 0)
                            {
                                session.StockCapitalUsed += option.CapitalAllocation;
                                session.CompletedStockSymbols.Add(option.Symbol);
                                session.StockPurchasePlan = new StockPurchasePlan(plan.AvailableMargin, plan.Options
                            .Where(candidate => !string.Equals(candidate.Symbol, option.Symbol, StringComparison.OrdinalIgnoreCase))
                            .ToArray())
                                {
                                    RankedStocks = plan.RankedStocks,
                                    PurchasePreviews = plan.PurchasePreviews,
                                    ExistingHoldingSymbols = plan.ExistingHoldingSymbols,
                                    NoPurchaseReason = plan.NoPurchaseReason
                                };
                            }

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
                            session.StockCapitalUsed += result.Purchases.Sum(purchase =>
                        plan.Options.FirstOrDefault(option => string.Equals(option.Symbol, purchase.Symbol, StringComparison.OrdinalIgnoreCase))?.CapitalAllocation ?? 0m);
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
                        session.StockCapitalUsed = 0;
                        session.CompletedStockSymbols.Clear();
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

        formRoutes.MapPost("/logout", async (HttpContext context, IConfiguration configuration, IMemoryCache cache, ILogger<Program> logger, TradingSettings settings) =>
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
                        IConfigurationSection account = configuration.GetSection("Accounts").GetSection(accountId);
                        string tokenFilePrefix = account["TokenFilePrefix"] ?? accountId;
                        KiteConnectClient.ClearCachedAccessToken(tokenFilePrefix);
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
    }

    private static TradingWebSession GetSession(HttpContext context, IMemoryCache cache)
    {
        context.Session.SetString("TradingWebSession", "active");
        return cache.GetOrCreate(context.Session.Id, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromHours(4);
            entry.RegisterPostEvictionCallback((_, value, _, _) => (value as TradingWebSession)?.Dispose());
            return new TradingWebSession();
        })!;
    }

    private static string RenderPage(TradingWebSession session, IReadOnlyDictionary<string, string> accounts, TradingSettings settings, string requestToken)
    {
        StringBuilder html = new();
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>BKG Trading</title>");
        if (session.IsLoggingIn && session.GetLoginPrompt() is null)
        {
            html.Append("<meta http-equiv=\"refresh\" content=\"3\">");
        }

        html.Append("<link rel=\"stylesheet\" href=\"/site.css?v=9\"><script src=\"/site.js\" defer></script></head><body><nav class=\"top-nav\"><div class=\"top-nav-inner\"><div class=\"brand-block\"><a class=\"brand\" href=\"/\">BKG Trading</a><span class=\"tagline\">Trading Console functionality in a local web interface.</span></div>");
        if (session.AccountId is not null)
        {
            html.Append("<div class=\"nav-account\">Account: ").Append(Encode(session.AccountId is not null && accounts.TryGetValue(session.AccountId, out string? navAccountName) ? navAccountName : session.AccountId)).Append("</div>");
        }

        if (session.GetServiceProvider() is not null)
        {
            html.Append("<form method=\"post\" action=\"/logout\">");
            AppendToken(html, requestToken);
            html.Append("<button class=\"secondary\" type=\"submit\">Log out</button></form>");
        }

        html.Append("</div></nav><main class=\"wrap\">");

        if (!string.IsNullOrWhiteSpace(session.Error))
        {
            html.Append("<div class=\"notice error\">").Append(Encode(session.Error)).Append("</div>");
        }
        else if (!string.IsNullOrWhiteSpace(session.Notice))
        {
            html.Append("<div class=\"notice\">").Append(Encode(session.Notice)).Append("</div>");
        }

        IServiceProvider? provider = session.GetServiceProvider();
        string activeAccountName = session.AccountId is not null && accounts.TryGetValue(session.AccountId, out string? configuredName)
            ? configuredName
            : session.AccountId ?? string.Empty;
        if (provider is not null)
        {
            html.Append("<section class=\"card\"><h2>Trading actions</h2><p class=\"muted\">Choose an action. Buy and sell orders are reviewed before they are placed.</p><div class=\"actions-grid\"><form class=\"action-card disabled-action-card\" aria-disabled=\"true\" method=\"post\" action=\"/action\" data-confirm=\"This runs the ETF purchase strategy and may place market orders. Continue?\">");
            AppendToken(html, requestToken);
            html.Append("<h3>ETF average purchase</h3><p>Evaluate configured ETF levels and place eligible purchases.</p><button name=\"action\" value=\"EtfPurchase\" type=\"submit\" disabled>Run ETF purchase</button></form><form class=\"action-card\" method=\"post\" action=\"/action\" data-loading-message=\"Fetching market data and preparing the stock preview...\">");
            AppendToken(html, requestToken);
            html.Append("<h3>Stock swing buys</h3><p>Scan and review ranked stocks before confirming any buy orders.</p><input type=\"hidden\" name=\"action\" value=\"StockPreview\"><button type=\"submit\">Scan stock buys</button><div class=\"loading-status\" data-loading-status role=\"status\" aria-live=\"polite\" hidden><span class=\"loading-spinner\" aria-hidden=\"true\"></span><span data-loading-text></span></div></form><form class=\"action-card\" method=\"post\" action=\"/action\"><div><h3>Sell targets</h3><p>Review target prices for eligible positions.</p></div><div><label for=\"percentage\">Sell target markup (%)</label><input id=\"percentage\" name=\"percentage\" type=\"number\" min=\"").Append(TradingSettings.MinimumSellMarkupPercentage.ToString(CultureInfo.InvariantCulture)).Append("\" step=\"0.01\" value=\"").Append(settings.SellTargetPercentage.ToString(CultureInfo.InvariantCulture)).Append("\"></div>");
            AppendToken(html, requestToken);
            html.Append("<button name=\"action\" value=\"SellPreview\" type=\"submit\">Preview sell targets</button></form><form class=\"action-card progress-action disabled-action-card\" aria-disabled=\"true\" method=\"post\" action=\"/action\">");
            AppendToken(html, requestToken);
            html.Append("<h3>Progress &amp; Charts</h3><p>View trading progress and charts.</p><input type=\"hidden\" name=\"action\" value=\"ProgressToggle\"><button class=\"secondary\" type=\"submit\" disabled>").Append(session.IsProgressPanelVisible ? "Hide progress panel" : "View progress &amp; charts").Append("</button></form></div></section>");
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
            html.Append("<section class=\"card login-card\"><div class=\"login-heading\"><span class=\"login-status-dot\" aria-hidden=\"true\"></span><div><h2>Connect to ").Append(Encode(activeAccountName)).Append("</h2><p class=\"muted\">Complete broker authentication to continue.</p></div></div>");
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

            html.Append("<form class=\"change-account-form\" method=\"post\" action=\"/login/change-account\">");
            AppendToken(html, requestToken);
            html.Append("<button class=\"secondary\" type=\"submit\">Change Account</button></form></section>");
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
                foreach (KeyValuePair<string, string> account in accounts.OrderBy(account => account.Value, StringComparer.OrdinalIgnoreCase))
                {
                    html.Append("<option value=\"").Append(Encode(account.Key)).Append("\"").Append(string.Equals(session.AccountId, account.Key, StringComparison.OrdinalIgnoreCase) ? " selected" : string.Empty).Append(">").Append(Encode(account.Value)).Append("</option>");
                }

                html.Append("</select></div><button type=\"submit\">Login</button></form>");
            }

            html.Append("<p class=\"muted login-footnote\">This app is available only on this computer.</p></section>");
        }

        html.Append("</main></body></html>");
        return html.ToString();
    }

    private static void AppendStockPreview(StringBuilder html, TradingWebSession session, string requestToken)
    {
        StockPurchasePlan? plan = session.StockPurchasePlan;
        if (plan is null)
        {
            return;
        }

        html.Append("<section class=\"card stock-preview\"><div class=\"preview-heading\"><div><h2>Stock buy preview</h2><p class=\"muted\">Review the ranked list and available buy actions.</p></div><div class=\"preview-heading-actions\"><span class=\"preview-badge\">").Append(plan.RankedStocks.Count).Append(" screened</span>");
        if (plan.Options.Count == 0)
        {
            html.Append("<button class=\"buy-all-button\" type=\"button\" disabled>Buy All</button>");
        }
        else
        {
            string confirmation = BuildBuyConfirmation(plan.Options, Math.Max(0m, plan.AvailableMargin - session.StockCapitalUsed));
            html.Append("<form method=\"post\" action=\"/action\" data-confirm=\"").Append(Encode(confirmation)).Append("\">");
            AppendToken(html, requestToken);
            html.Append("<input type=\"hidden\" name=\"action\" value=\"StockConfirm\"><button class=\"buy-all-button\" type=\"submit\">Buy All</button></form>");
        }

        html.Append("</div></div>");
        if (plan.RankedStocks.Count == 0 && plan.Options.Count == 0)
        {
            html.Append("<p class=\"empty-state\">No stocks are available for this scan.</p>");
            html.Append("</section>");
            return;
        }

        Dictionary<string, StockPurchaseOption> optionsBySymbol = plan.Options.ToDictionary(option => option.Symbol, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, StockPurchasePreview> previewsBySymbol = plan.PurchasePreviews.ToDictionary(preview => preview.Symbol, StringComparer.OrdinalIgnoreCase);
        HashSet<string> existingHoldings = plan.ExistingHoldingSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> renderedSymbols = new(StringComparer.OrdinalIgnoreCase);
        decimal availableBefore = Math.Max(0m, plan.AvailableMargin - session.StockCapitalUsed);
        decimal totalAllocation = plan.Options.Sum(option => option.CapitalAllocation);
        decimal availableAfter = availableBefore - totalAllocation;

        html.Append("<div class=\"table-scroll\"><table class=\"stock-table\"><thead><tr><th>Symbol</th><th>Total Score</th><th>LTP</th><th>Units</th><th>Fund Allocation</th><th>Action</th><th>Comment</th></tr></thead><tbody>");
        foreach (RankedSwingStock stock in plan.RankedStocks)
        {
            optionsBySymbol.TryGetValue(stock.Symbol, out StockPurchaseOption? option);
            previewsBySymbol.TryGetValue(stock.Symbol, out StockPurchasePreview? preview);
            AppendStockRow(html, stock, option, preview, existingHoldings.Contains(stock.Symbol), session.CompletedStockSymbols.Contains(stock.Symbol), requestToken, availableBefore);
            renderedSymbols.Add(stock.Symbol);
        }

        foreach (StockPurchaseOption option in plan.Options.Where(option => !renderedSymbols.Contains(option.Symbol)))
        {
            previewsBySymbol.TryGetValue(option.Symbol, out StockPurchasePreview? preview);
            AppendStockRow(html, null, option, preview, existingHoldings.Contains(option.Symbol), session.CompletedStockSymbols.Contains(option.Symbol), requestToken, availableBefore);
        }

        html.Append("</tbody><tfoot><tr><th colspan=\"5\">Capital available before remaining orders</th><td>").Append(availableBefore.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td></td></tr><tr><th colspan=\"5\">Total capital allocation</th><td>").Append(totalAllocation.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td></td></tr><tr><th colspan=\"5\">Estimated capital after Buy All</th><td>").Append(availableAfter.ToString("N2", CultureInfo.InvariantCulture)).Append("</td><td></td></tr></tfoot></table></div>");

        if (plan.Options.Count == 0)
        {
            html.Append("<p class=\"muted\">There are no eligible stocks to buy in this preview.</p>");
        }

        html.Append("</section>");
    }

    private static void AppendStockRow(
        StringBuilder html,
        RankedSwingStock? stock,
        StockPurchaseOption? option,
        StockPurchasePreview? preview,
        bool isExistingHolding,
        bool isCompleted,
        string requestToken,
        decimal availableBefore)
    {
        string symbol = stock?.Symbol ?? option?.Symbol ?? preview?.Symbol ?? string.Empty;
        html.Append("<tr><td class=\"symbol-cell\">").Append(Encode(symbol)).Append("</td>");
        html.Append("<td>").Append(stock?.Score.ToString("N0", CultureInfo.InvariantCulture) ?? "—").Append("</td>");
        html.Append("<td>").Append(option?.Ltp.ToString("N2", CultureInfo.InvariantCulture) ?? preview?.Ltp?.ToString("N2", CultureInfo.InvariantCulture) ?? "—").Append("</td>");
        html.Append("<td>").Append(option?.UnitsToPurchase.ToString(CultureInfo.InvariantCulture) ?? preview?.UnitsToPurchase?.ToString(CultureInfo.InvariantCulture) ?? "—").Append("</td>");
        html.Append("<td>").Append(option?.CapitalAllocation.ToString("N2", CultureInfo.InvariantCulture) ?? preview?.CapitalAllocation?.ToString("N2", CultureInfo.InvariantCulture) ?? "—").Append("</td><td class=\"stock-action-cell\">");

        string? disabledReason = null;
        if (isCompleted)
        {
            disabledReason = "Already bought in this preview.";
            html.Append("<button class=\"buy-button\" type=\"button\" disabled>BUY</button>");
        }
        else if (isExistingHolding)
        {
            disabledReason = "Already held in your account.";
            html.Append("<button class=\"buy-button\" type=\"button\" disabled>BUY</button>");
        }
        else if (option is not null)
        {
            string confirmation = BuildBuyConfirmation(new[] { option }, availableBefore);
            html.Append("<form method=\"post\" action=\"/action\" data-confirm=\"").Append(Encode(confirmation)).Append("\">");
            AppendToken(html, requestToken);
            html.Append("<input type=\"hidden\" name=\"action\" value=\"StockBuyOne\"><input type=\"hidden\" name=\"symbol\" value=\"").Append(Encode(option.Symbol)).Append("\"><button class=\"buy-button\" type=\"submit\">BUY</button></form>");
        }
        else
        {
            disabledReason = preview?.DisabledReason ?? "No eligible purchase option was generated.";
            html.Append("<button class=\"buy-button\" type=\"button\" disabled>BUY</button>");
        }

        html.Append("</td><td class=\"stock-comment-cell\">").Append(disabledReason is null ? "—" : Encode(disabledReason)).Append("</td></tr>");
    }

    private static string BuildBuyConfirmation(IEnumerable<StockPurchaseOption> options, decimal availableBefore)
    {
        StockPurchaseOption[] orderOptions = options.ToArray();
        decimal allocation = orderOptions.Sum(option => option.CapitalAllocation);
        StringBuilder message = new();
        message.Append("Confirm buy order");
        message.Append(orderOptions.Length == 1 ? ":" : "s:");
        foreach (StockPurchaseOption option in orderOptions)
        {
            message.AppendLine();
            message.Append($"{option.Symbol}: {option.UnitsToPurchase} units at {option.Ltp:N2}; funds {option.CapitalAllocation:N2}");
        }

        message.AppendLine();
        message.Append($"Total funds: {allocation:N2}");
        message.AppendLine();
        message.Append($"Available before: {availableBefore:N2}");
        message.AppendLine();
        message.Append($"Estimated after purchase: {availableBefore - allocation:N2}");
        return message.ToString();
    }

    private static void AppendSellPreview(StringBuilder html, TradingWebSession session, string requestToken)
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
            html.Append("<button name=\"action\" value=\"SellConfirm\" type=\"submit\">Confirm sell orders</button></form>");
            AppendCancelButton(html, requestToken);
            html.Append("</div>");
        }

        html.Append("</section>");
    }

    private static void AppendCancelButton(StringBuilder html, string requestToken)
    {
        html.Append("<form method=\"post\" action=\"/action\">");
        AppendToken(html, requestToken);
        html.Append("<button class=\"secondary\" name=\"action\" value=\"CancelPreview\" type=\"submit\">Cancel preview</button></form>");
    }

    private static void AppendToken(StringBuilder html, string requestToken)
    {
        html.Append("<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\">");
    }

    private static string Encode(string value)
    {
        return WebUtility.HtmlEncode(value);
    }
}
