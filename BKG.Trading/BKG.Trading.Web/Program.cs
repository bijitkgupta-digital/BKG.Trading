using BKG.Trading.Applications.Contracts;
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

        TradingSettings settings = builder.Services.AddTradingApplication(builder.Configuration);

        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:5080");
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self' https://cdn.jsdelivr.net; font-src 'self' https://cdn.jsdelivr.net; script-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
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

        app.MapGet("/", async (HttpContext context, IConfiguration configuration, IMemoryCache cache, IAntiforgery antiforgery, ITradingApplicationFacade facade, string? logoutWarning) =>
        {
            await context.Session.LoadAsync();
            TradingWebSession session = GetSession(context, cache);
            if (string.Equals(logoutWarning, "token-cache", StringComparison.Ordinal))
            {
                session.Notice = "You are logged out, but the broker token cache could not be removed. Check the application logs before logging in again.";
            }

            if (session.IsAuthenticated && session.HoldingsReview is null)
            {
                await RefreshHoldingsAsync(facade, session, settings);
            }

            AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
            Dictionary<string, string> accounts = configuration.GetSection("Accounts").GetChildren()
                .ToDictionary(account => account.Key, account => account["DisplayName"] ?? account.Key, StringComparer.OrdinalIgnoreCase);

            return Results.Content(RenderPage(session, accounts, settings, tokens.RequestToken ?? string.Empty), "text/html; charset=utf-8");
        });

        formRoutes.MapPost("/login", async (HttpContext context, IConfiguration configuration, ILogger<Program> logger, ITradingApplicationFacade facade, IMemoryCache cache) =>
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

            if (session.IsAuthenticated || session.IsLoggingIn)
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
                    await facade.AuthenticateAsync(account.Key, session.RequestInput);
                    session.CompleteLogin(loginAttemptId);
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

        formRoutes.MapPost("/action", async (HttpContext context, IMemoryCache cache, ILogger<Program> logger, ITradingApplicationFacade facade) =>
        {
            await context.Session.LoadAsync();
            TradingWebSession session = GetSession(context, cache);
            IFormCollection form = await context.Request.ReadFormAsync();
            string action = form["action"].ToString();
            if (!session.IsAuthenticated)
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
                    case "StockPreview":
                        {
                            session.StockPurchasePlan = null;
                            session.StockPreviewExpiresAt = null;
                            session.StockCapitalUsed = 0;
                            session.CompletedStockSymbols.Clear();
                            session.SellTargetOptions = null;
                            session.SellScreenerResult = null;
                            session.SellPreviewExpiresAt = null;
                            logger.LogInformation("Web stock swing preview requested. Account={AccountId}", session.AccountId);
                            session.StockPurchasePlan = await facade.GetStockPurchasePlanAsync(session.AccountId);
                            session.CandidatesUpdatedAt = DateTimeOffset.Now;
                            session.AvailableMargin = session.StockPurchasePlan.AvailableMargin;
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
                            StockPurchaseResult singleResult = await facade.PurchaseStockAsync(new[] { option }, session.AccountId);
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

                            StockPurchaseResult result = await facade.PurchaseStockAsync(plan.Options, session.AccountId);
                            session.StockCapitalUsed += result.Purchases.Sum(purchase =>
                        plan.Options.FirstOrDefault(option => string.Equals(option.Symbol, purchase.Symbol, StringComparison.OrdinalIgnoreCase))?.CapitalAllocation ?? 0m);
                            session.Notice = result.Purchases.Count == 0
                        ? "No stock orders were placed."
                        : "Stock purchase completed: " + string.Join("; ", result.Purchases.Select(purchase => $"{purchase.Symbol} - {purchase.UnitsPurchased} units at {purchase.Ltp:N2}"));
                            logger.LogInformation("Web stock purchase completed. Account={AccountId}, OrderCount={OrderCount}", session.AccountId, result.Purchases.Count);
                            break;
                        }
                    case "RefreshHoldings":
                        {
                            await RefreshHoldingsAsync(facade, session, settings);
                            session.Notice = "Holdings and sell screening refreshed.";
                            break;
                        }
                    case "SetSellGttPreview":
                        {
                            session.StockPurchasePlan = null;
                            session.StockPreviewExpiresAt = null;
                            session.SellTargetOptions = null;
                            session.SellScreenerResult = null;
                            session.SellPreviewExpiresAt = null;
                            if (!decimal.TryParse(form["percentage"], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal percentage)
                        || percentage < TradingSettings.MinimumSellMarkupPercentage)
                            {
                                throw new InvalidOperationException($"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%.");
                            }

                            session.SellTargetPercentage = percentage;
                            session.SellTargetOptions = await facade.GetSellTargetOptionsAsync(percentage, session.AccountId);
                            if (session.SellTargetOptions.Count > 0)
                            {
                                session.SellPreviewExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
                            }

                            session.Notice = session.SellTargetOptions.Count == 0
                                ? "No eligible sell GTT targets are available for the current holdings."
                                : "Review the sell GTT preview below before confirming.";
                            logger.LogInformation("Web sell GTT preview completed. Account={AccountId}, Percentage={Percentage}, TargetCount={TargetCount}", session.AccountId, percentage, session.SellTargetOptions.Count);
                            break;
                        }
                    case "SellScreener":
                        {
                            session.StockPurchasePlan = null;
                            session.StockPreviewExpiresAt = null;
                            session.SellTargetOptions = null;
                            session.SellPreviewExpiresAt = null;
                            session.SellTargetPercentage = settings.SellTargetPercentage;
                            session.SellScreenerResult = await facade.GetSellRankingAsync(settings.SellTargetPercentage, session.AccountId);
                            session.Notice = session.SellScreenerResult.RankedPositions.Count == 0
                                ? session.SellScreenerResult.NoSelectionReason ?? "No positions passed sell screening."
                                : "Sell screening completed. Review the ranked candidates below.";
                            logger.LogInformation("Web stock sell screening completed. Account={AccountId}, Percentage={Percentage}, RankedCount={RankedCount}", session.AccountId, settings.SellTargetPercentage, session.SellScreenerResult.RankedPositions.Count);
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

                            IReadOnlyCollection<SellTargetPlacement> placements = await facade
                                .SetSellTargetsAsync(options, session.SellTargetPercentage, session.AccountId);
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
                        session.SellScreenerResult = null;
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

        formRoutes.MapPost("/logout", async (HttpContext context, IMemoryCache cache, ILogger<Program> logger, ITradingApplicationFacade facade) =>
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
                        facade.ClearCachedAccessTokens(accountId);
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

    private static async Task RefreshHoldingsAsync(ITradingApplicationFacade facade, TradingWebSession session, TradingSettings settings)
    {
        if (!session.IsAuthenticated)
        {
            return;
        }

        session.HoldingsReview = await facade.GetHoldingsReviewAsync(session.AccountId);
        session.AvailableMargin = await facade.GetAvailableMarginAsync(session.AccountId);
        session.SellScreenerResult = await facade.GetSellRankingAsync(settings.SellTargetPercentage, session.AccountId);
        session.HoldingsUpdatedAt = DateTimeOffset.Now;
    }

    private static string RenderPage(TradingWebSession session, IReadOnlyDictionary<string, string> accounts, TradingSettings settings, string requestToken)
    {
        StringBuilder html = new();
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>BKG Trading</title>");
        if (session.IsLoggingIn && session.GetLoginPrompt() is null)
        {
            html.Append("<meta http-equiv=\"refresh\" content=\"3\">");
        }

        html.Append("<link rel=\"stylesheet\" href=\"https://cdn.jsdelivr.net/npm/bootstrap@5.3.8/dist/css/bootstrap.min.css\"><link rel=\"stylesheet\" href=\"https://cdn.jsdelivr.net/npm/bootstrap-icons@1.13.1/font/bootstrap-icons.min.css\"><link rel=\"stylesheet\" href=\"/site.css?v=11\"><script src=\"/site.js?v=11\" defer></script></head><body><nav class=\"top-nav navbar navbar-expand\"><div class=\"top-nav-inner container-fluid\"><div class=\"brand-block\"><a class=\"brand\" href=\"/\">BKG Trading</a><span class=\"tagline\">Trading Console</span></div>");
        if (session.AccountId is not null)
        {
            html.Append("<div class=\"nav-account\">Account: ").Append(Encode(session.AccountId is not null && accounts.TryGetValue(session.AccountId, out string? navAccountName) ? navAccountName : session.AccountId)).Append("</div>");
        }

        if (session.IsAuthenticated)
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

        bool isAuthenticated = session.IsAuthenticated;
        string activeAccountName = session.AccountId is not null && accounts.TryGetValue(session.AccountId, out string? configuredName)
            ? configuredName
            : session.AccountId ?? string.Empty;
        if (isAuthenticated)
        {
            AppendAuthenticatedDashboard(html, session, settings, requestToken);
            AppendSellScreenerResults(html, session);
            AppendSellTargetPreview(html, session, requestToken);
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

    private static void AppendAuthenticatedDashboard(StringBuilder html, TradingWebSession session, TradingSettings settings, string requestToken)
    {
        HoldingsReview? holdings = session.HoldingsReview;
        IReadOnlyCollection<PositionedStock> positions = holdings?.Positions ?? Array.Empty<PositionedStock>();
        IReadOnlyCollection<ActiveSellTarget> activeTargets = holdings?.ActiveSellTargets ?? Array.Empty<ActiveSellTarget>();
        StockPurchasePlan? plan = session.StockPurchasePlan;
        IReadOnlyCollection<RankedSwingStock> rankedStocks = plan?.RankedStocks ?? Array.Empty<RankedSwingStock>();
        IReadOnlyCollection<StockPurchaseOption> purchaseOptions = plan?.Options ?? Array.Empty<StockPurchaseOption>();
        decimal candidateAllocation = purchaseOptions.Sum(option => option.CapitalAllocation);
        decimal invested = positions.Sum(position => position.Quantity * position.AveragePrice);
        decimal currentValue = positions.Sum(position => position.Quantity * position.LastPrice);
        decimal unrealized = currentValue - invested;
        decimal cashBalance = session.AvailableMargin;
        decimal availableBefore = plan is null ? 0m : Math.Max(0m, plan.AvailableMargin - session.StockCapitalUsed);

        html.Append("<section class=\"broker-status success-banner\" role=\"status\"><div><i class=\"bi bi-check-circle-fill\" aria-hidden=\"true\"></i><strong> Broker Connected Successfully</strong></div><div class=\"status-sync\">Last synchronization: ")
            .Append(session.HoldingsUpdatedAt is null ? "Not yet refreshed" : session.HoldingsUpdatedAt.Value.ToString("dd MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture))
            .Append("</div></section>");

        html.Append("<section class=\"kpi-grid row g-3\" aria-label=\"Trading summary\">");
        AppendKpiCard(html, "Candidates", rankedStocks.Count.ToString(CultureInfo.InvariantCulture), "kpi-blue", "bi-lightning-charge");
        AppendKpiCard(html, "Holdings", positions.Count.ToString(CultureInfo.InvariantCulture), "kpi-indigo", "bi-briefcase");
        AppendKpiCard(html, "Invested", invested.ToString("C0", new CultureInfo("en-IN")), "kpi-gray", "bi-wallet2");
        AppendKpiCard(html, "Current P/L", unrealized.ToString("C0", new CultureInfo("en-IN")), unrealized >= 0m ? "kpi-profit" : "kpi-loss", unrealized >= 0m ? "bi-arrow-up-right" : "bi-arrow-down-right");
        AppendKpiCard(html, "Cash Balance", cashBalance.ToString("C0", new CultureInfo("en-IN")), "kpi-blue", "bi-cash-stack");
        html.Append("</section>");

        html.Append("<section class=\"row g-3 trading-workspace\"><div class=\"col-lg-4\"><section class=\"card trading-card h-100\"><div class=\"card-header trading-card-header\"><h2><i class=\"bi bi-list-stars\" aria-hidden=\"true\"></i> Purchase Candidates</h2><div class=\"header-actions\"><form method=\"post\" action=\"/action\" data-loading-message=\"Fetching market data and preparing purchase candidates...\">")
            .Append("<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"StockPreview\"><button class=\"btn btn-primary btn-sm\" type=\"submit\"><i class=\"bi bi-arrow-clockwise\" aria-hidden=\"true\"></i> Refresh Candidates</button><span class=\"loading-status\" data-loading-status role=\"status\" aria-live=\"polite\" hidden><span class=\"loading-spinner\" aria-hidden=\"true\"></span><span data-loading-text></span></span></form>");
        if (purchaseOptions.Count == 0)
        {
            html.Append("<button class=\"btn btn-success btn-sm\" type=\"button\" disabled><i class=\"bi bi-cart\" aria-hidden=\"true\"></i> Buy All</button>");
        }
        else
        {
            string confirmation = BuildBuyConfirmation(purchaseOptions, availableBefore);
            html.Append("<form method=\"post\" action=\"/action\" data-confirm=\"").Append(Encode(confirmation)).Append("\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"StockConfirm\"><button class=\"btn btn-success btn-sm\" type=\"submit\"><i class=\"bi bi-cart\" aria-hidden=\"true\"></i> Buy All</button></form>");
        }

        html.Append("</div></div><div class=\"card-body\"><div class=\"summary-strip\"><div><span>Candidates</span><strong>").Append(rankedStocks.Count.ToString(CultureInfo.InvariantCulture)).Append("</strong></div><div><span>Total Allocation</span><strong>").Append(candidateAllocation.ToString("C0", new CultureInfo("en-IN"))).Append("</strong></div><div><span>Last Refresh</span><strong>").Append(session.CandidatesUpdatedAt is null ? "—" : session.CandidatesUpdatedAt.Value.ToString("dd MMM, HH:mm", CultureInfo.InvariantCulture)).Append("</strong></div></div>");
        html.Append("<div class=\"table-responsive trading-table-scroll\"><table class=\"table align-middle\"><thead><tr><th>Rank</th><th>Score</th><th>Stock</th><th>LTP</th><th>Qty</th><th>Allocation</th><th>Action</th></tr></thead><tbody>");

        Dictionary<string, StockPurchaseOption> optionsBySymbol = purchaseOptions.ToDictionary(option => option.Symbol, StringComparer.OrdinalIgnoreCase);
        HashSet<string> existingHoldings = plan?.ExistingHoldingSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new(StringComparer.OrdinalIgnoreCase);
        int rank = 1;
        foreach (RankedSwingStock stock in rankedStocks)
        {
            optionsBySymbol.TryGetValue(stock.Symbol, out StockPurchaseOption? option);
            AppendPurchaseCandidateRow(html, rank++, stock, option, existingHoldings.Contains(stock.Symbol), session.CompletedStockSymbols.Contains(stock.Symbol), requestToken, availableBefore);
        }

        if (rankedStocks.Count == 0)
        {
            html.Append("<tr><td colspan=\"7\" class=\"empty-table\">No purchase candidates available. Refresh to run the screener.</td></tr>");
        }

        html.Append("</tbody></table></div></div></section></div>");

        html.Append("<div class=\"col-lg-8\"><section class=\"card trading-card h-100\">");
        html.Append("<div class=\"card-header trading-card-header\"><h2><i class=\"bi bi-bar-chart-fill\" aria-hidden=\"true\"></i> Current Holdings</h2>");
        html.Append("<div class=\"header-actions holdings-actions\"><form method=\"post\" action=\"/action\" data-loading-message=\"Refreshing holdings...\">");
        AppendToken(html, requestToken);
        html.Append("<input type=\"hidden\" name=\"action\" value=\"RefreshHoldings\"><button class=\"btn btn-primary btn-sm\" type=\"submit\"><i class=\"bi bi-arrow-clockwise\" aria-hidden=\"true\"></i> Refresh Holdings</button><span class=\"loading-status\" data-loading-status role=\"status\" aria-live=\"polite\" hidden><span class=\"loading-spinner\" aria-hidden=\"true\"></span><span data-loading-text></span></span></form></div></div>");

        html.Append("<div class=\"card-body\">");

        Dictionary<string, ActiveSellTarget> targetsBySymbol = activeTargets
            .GroupBy(target => target.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(target => target.SellPrice).First(), StringComparer.OrdinalIgnoreCase);
        HashSet<string> forceSellSymbols = session.SellScreenerResult?.Symbols.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new(StringComparer.OrdinalIgnoreCase);
        html.Append("<div class=\"table-responsive trading-table-scroll\"><table class=\"table align-middle sortable-table\"><thead><tr><th data-sortable=\"text\"><button type=\"button\" class=\"table-sort\">Stock</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">Qty</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">Invested</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">Current Value</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">Chg %</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">LTP</button></th><th data-sortable=\"number\"><button type=\"button\" class=\"table-sort\">Sell Target</button></th><th data-sortable=\"text\"><button type=\"button\" class=\"table-sort\">Manual Action</button></th></tr></thead><tbody>");
        foreach (PositionedStock position in positions)
        {
            decimal positionInvested = position.Quantity * position.AveragePrice;
            decimal positionValue = position.Quantity * position.LastPrice;
            decimal changePercent = position.AveragePrice == 0m ? 0m : ((position.LastPrice / position.AveragePrice) - 1m) * 100m;
            bool forceSell = forceSellSymbols.Contains(position.Symbol);
            targetsBySymbol.TryGetValue(position.Symbol, out ActiveSellTarget? target);
            string rowClass = forceSell ? "holding-force" : target is null ? "holding-no-target" : changePercent >= 10m ? "holding-profit" : string.Empty;
            html.Append("<tr class=\"").Append(rowClass).Append("\"><td class=\"stock-symbol\">").Append(Encode(position.Symbol)).Append("</td><td>").Append(position.Quantity.ToString("N0", CultureInfo.InvariantCulture)).Append("</td><td>").Append(positionInvested.ToString("C0", new CultureInfo("en-IN"))).Append("</td><td>").Append(positionValue.ToString("C0", new CultureInfo("en-IN"))).Append("</td><td class=\"").Append(changePercent >= 0m ? "positive-change" : "negative-change").Append("\">").Append(changePercent.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture)).Append("%</td><td>").Append(position.LastPrice.ToString("C2", new CultureInfo("en-IN"))).Append("</td><td>");
            if (target is not null)
            {
                html.Append("<span class=\"badge bg-success-subtle text-success target-badge\">").Append(target.SellPrice.ToString("C0", new CultureInfo("en-IN"))).Append("</span>");
            }
            else
            {
                html.Append("<form method=\"post\" action=\"/action\" data-loading-message=\"Preparing sell GTT target...\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"SetSellGttPreview\"><input type=\"hidden\" name=\"percentage\" value=\"").Append(settings.SellTargetPercentage.ToString(CultureInfo.InvariantCulture)).Append("\"><button class=\"btn btn-warning btn-sm\" type=\"submit\"><i class=\"bi bi-bullseye\" aria-hidden=\"true\"></i> Set Target</button></form>");
            }

            html.Append("</td><td>");
            if (forceSell)
            {
                html.Append("<button class=\"btn btn-danger btn-sm\" type=\"button\" disabled><i class=\"bi bi-exclamation-triangle-fill\" aria-hidden=\"true\"></i> Force Sell</button>");
            }
            else
            {
                html.Append("<span class=\"muted-dash\">-</span>");
            }

            html.Append("</td></tr>");
        }

        if (positions.Count == 0)
        {
            html.Append("<tr><td colspan=\"8\" class=\"empty-table\">No current holdings available.</td></tr>");
        }

        html.Append("</tbody></table></div><div class=\"workspace-actions\"><form method=\"post\" action=\"/action\" data-loading-message=\"Preparing sell GTT targets...\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"SetSellGttPreview\"><input type=\"hidden\" name=\"percentage\" value=\"").Append(settings.SellTargetPercentage.ToString(CultureInfo.InvariantCulture)).Append("\"><button class=\"btn btn-outline-warning btn-sm\" type=\"submit\"><i class=\"bi bi-bullseye\" aria-hidden=\"true\"></i> Set Sell GTT</button></form><form method=\"post\" action=\"/action\" data-loading-message=\"Reviewing holdings and screening sell candidates...\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"SellScreener\"><button class=\"btn btn-outline-danger btn-sm\" type=\"submit\"><i class=\"bi bi-shield-exclamation\" aria-hidden=\"true\"></i> Stock Sell Screener</button></form></div></div></section></div></section>");

        AppendFooterStatusStrip(html, session);
    }

    private static void AppendKpiCard(StringBuilder html, string title, string value, string theme, string icon)
    {
        html.Append("<div class=\"col-6 col-md-4 col-xl\"><section class=\"kpi-card ").Append(theme).Append("\"><div class=\"kpi-icon\"><i class=\"bi ").Append(icon).Append("\" aria-hidden=\"true\"></i></div><div><span>").Append(title).Append("</span><strong>").Append(value).Append("</strong></div></section></div>");
    }

    private static void AppendPurchaseCandidateRow(StringBuilder html, int rank, RankedSwingStock stock, StockPurchaseOption? option, bool existingHolding, bool completed, string requestToken, decimal availableBefore)
    {
        string rankBadge = rank == 1 ? "rank-gold" : rank == 2 ? "rank-silver" : rank == 3 ? "rank-bronze" : "rank-standard";
        string scoreClass = stock.Score >= 90m ? "score-success" : stock.Score >= 80m ? "score-warning" : "score-secondary";
        html.Append("<tr><td><span class=\"rank-badge ").Append(rankBadge).Append("\">").Append(rank.ToString(CultureInfo.InvariantCulture)).Append("</span></td><td><span class=\"score-badge ").Append(scoreClass).Append("\">").Append(stock.Score.ToString("N0", CultureInfo.InvariantCulture)).Append("</span></td><td class=\"stock-symbol\">").Append(Encode(stock.Symbol)).Append("</td><td>").Append(option?.Ltp.ToString("C2", new CultureInfo("en-IN")) ?? "—").Append("</td><td>").Append(option?.UnitsToPurchase.ToString(CultureInfo.InvariantCulture) ?? "—").Append("</td><td>").Append(option?.CapitalAllocation.ToString("C0", new CultureInfo("en-IN")) ?? "—").Append("</td><td>");
        if (completed)
        {
            html.Append("<button class=\"btn btn-success btn-sm\" type=\"button\" disabled><i class=\"bi bi-cart-check\"></i> Buy</button>");
        }
        else if (existingHolding)
        {
            html.Append("<button class=\"btn btn-success btn-sm\" type=\"button\" disabled><i class=\"bi bi-cart\"></i> Buy</button>");
        }
        else if (option is not null)
        {
            string confirmation = BuildBuyConfirmation(new[] { option }, availableBefore);
            html.Append("<form method=\"post\" action=\"/action\" data-confirm=\"").Append(Encode(confirmation)).Append("\"><input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(Encode(requestToken)).Append("\"><input type=\"hidden\" name=\"action\" value=\"StockBuyOne\"><input type=\"hidden\" name=\"symbol\" value=\"").Append(Encode(option.Symbol)).Append("\"><button class=\"btn btn-success btn-sm\" type=\"submit\"><i class=\"bi bi-cart\" aria-hidden=\"true\"></i> Buy</button></form>");
        }
        else
        {
            html.Append("<button class=\"btn btn-success btn-sm\" type=\"button\" disabled><i class=\"bi bi-cart\"></i> Buy</button>");
        }

        html.Append("</td></tr>");
    }

    private static void AppendFooterStatusStrip(StringBuilder html, TradingWebSession session)
    {
        DateTimeOffset istNow = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "India Standard Time");
        bool marketOpen = istNow.DayOfWeek != DayOfWeek.Saturday && istNow.DayOfWeek != DayOfWeek.Sunday
            && istNow.TimeOfDay >= TimeSpan.FromHours(9.25) && istNow.TimeOfDay <= TimeSpan.FromHours(15.5);
        html.Append("<footer class=\"footer-status-strip\"><div><span>Purchase Candidates Last Updated</span><strong>").Append(session.CandidatesUpdatedAt is null ? "—" : session.CandidatesUpdatedAt.Value.ToString("dd MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture)).Append("</strong></div><div><span>Holdings Last Updated</span><strong>").Append(session.HoldingsUpdatedAt is null ? "—" : session.HoldingsUpdatedAt.Value.ToString("dd MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture)).Append("</strong></div><div><span>Broker Status</span><strong class=\"text-success\">Connected</strong></div><div><span>Market Status</span><strong class=\"").Append(marketOpen ? "text-success" : "text-secondary").Append("\">").Append(marketOpen ? "Open" : "Closed").Append("</strong></div></footer>");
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

    private static void AppendSellScreenerResults(StringBuilder html, TradingWebSession session)
    {
        SellScreenerResult? screening = session.SellScreenerResult;
        if (screening is null)
        {
            return;
        }

        html.Append("<section class=\"card\"><h2>Stock Sell Screener Results</h2>");
        if (screening.RankedPositions.Count == 0)
        {
            html.Append("<p>").Append(Encode(screening.NoSelectionReason ?? "No positions passed sell screening.")).Append("</p>");
        }
        else
        {
            html.Append("<h3>Ranked sell candidates</h3><div class=\"table-scroll\"><table><thead><tr><th>Rank</th><th>Symbol</th><th>Score</th><th>Profit target</th><th>Trend reversal</th><th>Momentum</th><th>Target price</th></tr></thead><tbody>");
            int rank = 1;
            foreach (RankedSellPosition candidate in screening.RankedPositions)
            {
                html.Append("<tr><td>").Append(rank++.ToString(CultureInfo.InvariantCulture))
                    .Append("</td><td>").Append(Encode(candidate.Symbol))
                    .Append("</td><td>").Append(candidate.Score.ToString("N1", CultureInfo.InvariantCulture))
                    .Append("</td><td>").Append(candidate.ProfitTargetScore.ToString("N1", CultureInfo.InvariantCulture))
                    .Append("</td><td>").Append(candidate.TrendReversalScore.ToString("N1", CultureInfo.InvariantCulture))
                    .Append("</td><td>").Append(candidate.MomentumWeakeningScore.ToString("N1", CultureInfo.InvariantCulture))
                    .Append("</td><td>").Append(candidate.TargetPrice.ToString("N2", CultureInfo.InvariantCulture))
                    .Append("</td></tr>");
            }

            html.Append("</tbody></table></div>");
        }

        if (screening.ExcludedSymbols.Count > 0)
        {
            html.Append("<p class=\"muted\">Excluded positions: ")
                .Append(Encode(string.Join(", ", screening.ExcludedSymbols)))
                .Append("</p>");
        }

        html.Append("</section>");
    }

    private static void AppendSellTargetPreview(StringBuilder html, TradingWebSession session, string requestToken)
    {
        IReadOnlyCollection<SellTargetOption>? options = session.SellTargetOptions;
        if (options is null)
        {
            return;
        }

        html.Append("<section class=\"card\"><h2>Sell GTT Preview (minimum markup ")
            .Append(session.SellTargetPercentage.ToString("N2", CultureInfo.InvariantCulture))
            .Append("%)</h2>");
        if (options.Count == 0)
        {
            html.Append("<p>No eligible sell GTT targets are available for the current holdings.</p>");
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
