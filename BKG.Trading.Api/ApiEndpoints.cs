using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.AspNetCore.Mvc;

namespace BKG.Trading.Api;

public static class ApiEndpoints
{
    public static void MapTradingApi(this WebApplication app)
    {
        app.MapGet("/healthz", () => Results.Ok(new { status = "healthy" }));

        RouteGroupBuilder api = app.MapGroup("/api");

        api.MapGet("/margin", async (ITradingApplicationFacade facade) =>
        {
            decimal margin = await facade.GetAvailableMarginAsync();
            return Results.Ok(new { availableMargin = margin });
        });

        api.MapGet("/holdings", async (ITradingApplicationFacade facade, string? assetType) =>
        {
            if (string.Equals(assetType, "stock", StringComparison.OrdinalIgnoreCase))
            {
                IReadOnlyCollection<string> holdings = await facade.GetStockHoldingsAsync();
                return Results.Ok(new { assetType = "stock", holdings });
            }

            if (string.Equals(assetType, "etf", StringComparison.OrdinalIgnoreCase))
            {
                IReadOnlyCollection<string> holdings = await facade.GetETFHoldingsAsync();
                return Results.Ok(new { assetType = "etf", holdings });
            }

            return Results.BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Unsupported asset type",
                Detail = "Set assetType to 'stock' or 'etf'."
            });
        });

        api.MapGet("/holdings-review", async (ITradingApplicationFacade facade) =>
        {
            HoldingsReview review = await facade.GetHoldingsReviewAsync();
            return Results.Ok(review);
        });

        api.MapGet("/positions", async (ITradingApplicationFacade facade) =>
        {
            IReadOnlyCollection<PositionedStock> positions = await facade.GetPositionsAsync();
            return Results.Ok(new { positions });
        });

        api.MapGet("/sell-targets", async (ITradingApplicationFacade facade) =>
        {
            IReadOnlyCollection<ActiveSellTarget> sellTargets = await facade.GetActiveSellTargetsAsync();
            return Results.Ok(new { sellTargets });
        });

        api.MapGet("/etfs", async (ITradingApplicationFacade facade) =>
        {
            IReadOnlyList<ETF> etfs = await facade.GetETFsAsync();
            return Results.Ok(new { etfs });
        });

        api.MapGet("/quotes", async (ITradingApplicationFacade facade, string? symbols) =>
        {
            string[] requestedSymbols = (symbols ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (requestedSymbols.Length is 0 or > 100
                || requestedSymbols.Any(symbol => symbol.Length > 32
                    || !symbol.All(character => char.IsLetterOrDigit(character) || character is '-' or '&' or '.')))
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid symbols",
                    Detail = "Provide between 1 and 100 comma-separated symbols using letters, numbers, '.', '&', or '-'."
                });
            }

            IDictionary<string, decimal> quotes = await facade.GetQuotesAsync(requestedSymbols);
            return Results.Ok(new { quotes });
        });

        api.MapGet("/stock-rankings", async (ITradingApplicationFacade facade) =>
        {
            StockPurchasePlan plan = await facade.GetStockPurchasePlanAsync();
            return Results.Ok(new
            {
                rankedStocks = plan.RankedStocks,
                noSelectionReason = plan.NoPurchaseReason
            });
        });

        api.MapGet("/sell-rankings", async (
            ITradingApplicationFacade facade,
            decimal? percentage) =>
        {
            decimal targetPercentage = percentage ?? TradingSettings.MinimumSellMarkupPercentage;
            if (targetPercentage < TradingSettings.MinimumSellMarkupPercentage)
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid sell target percentage",
                    Detail = $"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%."
                });
            }

            SellTargetScreeningResult sellables = await facade.GetSellableStocksAsync(targetPercentage);
            return Results.Ok(new
            {
                percentage = targetPercentage,
                rankedPositions = sellables.Screening.RankedPositions,
                sellTargets = sellables.SellTargets,
                excludedSymbols = sellables.Screening.ExcludedSymbols,
                noSelectionReason = sellables.Screening.NoSelectionReason
            });
        });

        api.MapGet("/sellable-stocks", async (
            ITradingApplicationFacade facade,
            decimal? percentage) =>
        {
            decimal targetPercentage = percentage ?? TradingSettings.MinimumSellMarkupPercentage;
            if (targetPercentage < TradingSettings.MinimumSellMarkupPercentage)
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid sell target percentage",
                    Detail = $"Sell target percentage must be at least {TradingSettings.MinimumSellMarkupPercentage:N2}%."
                });
            }

            SellTargetScreeningResult result = await facade.GetSellableStocksAsync(targetPercentage);
            return Results.Ok(new
            {
                percentage = targetPercentage,
                rankedPositions = result.Screening.RankedPositions,
                sellTargets = result.SellTargets,
                excludedSymbols = result.Screening.ExcludedSymbols,
                noSelectionReason = result.Screening.NoSelectionReason
            });
        });

        api.MapPost("/stock-purchase-previews", async (
            ITradingApplicationFacade facade,
            StockPurchasePreviewStore previews) =>
        {
            StockPurchasePlan plan = await facade.GetStockPurchasePlanAsync();
            StockPurchasePreviewEntry entry = previews.Create("default", plan);
            return Results.Created($"/api/stock-purchase-previews/{entry.Id:D}", ToPreviewResponse(entry));
        });

        api.MapGet("/stock-purchase-previews/{previewId:guid}", (
            Guid previewId,
            StockPurchasePreviewStore previews) =>
        {
            StockPurchasePreviewLookup lookup = previews.Find(previewId, "default");
            return lookup.State switch
            {
                StockPurchasePreviewState.Available => Results.Ok(ToPreviewResponse(lookup.Entry!)),
                StockPurchasePreviewState.Expired => Results.Problem(
                    statusCode: StatusCodes.Status410Gone,
                    title: "Preview expired",
                    detail: "Create a new stock-purchase preview before placing an order."),
                _ => Results.NotFound()
            };
        });

        api.MapPost("/stock-purchase-previews/{previewId:guid}/orders", async (
            HttpContext context,
            Guid previewId,
            PlaceStockPurchaseOrderRequest? request,
            ITradingApplicationFacade facade,
            StockPurchasePreviewStore previews,
            FileIdempotencyStore idempotencyStore,
            ILoggerFactory loggerFactory) =>
        {
            string symbol = request?.Symbol?.Trim() ?? string.Empty;
            string idempotencyKey = context.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(symbol) || symbol.Length > 32
                || !symbol.All(character => char.IsLetterOrDigit(character) || character is '-' or '&' or '.'))
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid symbol",
                    Detail = "The order symbol is required and must be a valid stock symbol."
                });
            }

            if (string.IsNullOrWhiteSpace(idempotencyKey)
                || idempotencyKey.Length > 128
                || !idempotencyKey.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '~'))
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Valid Idempotency-Key required",
                    Detail = "Provide an Idempotency-Key containing up to 128 URL-safe characters."
                });
            }

            string fingerprint = $"{previewId:N}|{symbol.ToUpperInvariant()}";
            IdempotencyBeginResult idempotency = idempotencyStore.Begin("default", idempotencyKey, fingerprint);
            if (idempotency.State == IdempotencyBeginState.KeyConflict)
            {
                return Results.Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Idempotency key conflict",
                    Detail = "This key was already used for a different order request."
                });
            }

            if (idempotency.State == IdempotencyBeginState.Existing)
            {
                return idempotency.Record.Status switch
                {
                    "Completed" => Results.Ok(new { status = "submitted", replayed = true, result = idempotency.Record.Result }),
                    "OutcomeUnknown" => Results.Conflict(new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "Order outcome requires reconciliation",
                        Detail = "Verify the order with the broker before submitting another order."
                    }),
                    _ => Results.Accepted(value: new { status = "in-progress", replayed = true })
                };
            }

            StockPurchasePreviewLookup preview = previews.Find(previewId, "default");
            if (preview.State == StockPurchasePreviewState.Expired)
            {
                idempotencyStore.MarkRetryable("default", idempotencyKey);
                return Results.Problem(statusCode: StatusCodes.Status410Gone, title: "Preview expired", detail: "Create a new preview.");
            }

            if (preview.Entry is null)
            {
                idempotencyStore.MarkRetryable("default", idempotencyKey);
                return Results.NotFound();
            }

            StockPurchaseOption? option = preview.Entry.Plan.Options.FirstOrDefault(candidate =>
                string.Equals(candidate.Symbol, symbol, StringComparison.OrdinalIgnoreCase));
            if (option is null)
            {
                idempotencyStore.MarkRetryable("default", idempotencyKey);
                return Results.Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Symbol is not eligible",
                    Detail = "Only symbols listed in this preview can be ordered."
                });
            }

            if (!preview.Entry.TryReserveSymbol(option.Symbol, idempotencyKey))
            {
                idempotencyStore.MarkRetryable("default", idempotencyKey);
                return Results.Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Preview item already submitted",
                    Detail = "This preview item already has an order request."
                });
            }

            try
            {
                StockPurchaseResult result = await facade.PurchaseStockAsync(new[] { option });
                idempotencyStore.Complete("default", idempotencyKey, result);
                return Results.Ok(new { status = "submitted", replayed = false, result });
            }
            catch (Exception exception)
            {
                idempotencyStore.MarkOutcomeUnknown("default", idempotencyKey);
                loggerFactory.CreateLogger("BKG.Trading.Api.Orders").LogError(
                    exception,
                    "Order submission failed or returned an uncertain outcome. Symbol={Symbol}",
                    option.Symbol);
                return Results.Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Order outcome is uncertain",
                    detail: "Verify the order with the broker before submitting another order.");
            }
        });

        api.MapGet("/order-requests/{idempotencyKey}", (
            string idempotencyKey,
            FileIdempotencyStore idempotencyStore) =>
        {
            if (idempotencyKey.Length > 128
                || !idempotencyKey.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '~'))
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid idempotency key",
                    Detail = "Idempotency keys must contain up to 128 URL-safe characters."
                });
            }

            IdempotencyRecord? record = idempotencyStore.Get("default", idempotencyKey);
            if (record is null)
            {
                return Results.NotFound();
            }

            return record.Status switch
            {
                "Completed" => Results.Ok(new { status = "submitted", result = record.Result }),
                "OutcomeUnknown" => Results.Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Order outcome requires reconciliation",
                    Detail = "Verify the order with the broker before submitting another order."
                }),
                _ => Results.Accepted(value: new { status = record.Status })
            };
        });

        api.MapPost("/sell-targets/{percentage:decimal}", async (
            decimal percentage,
            IReadOnlyCollection<SellTargetOption> options,
            ITradingApplicationFacade facade) =>
        {
            IReadOnlyCollection<SellTargetPlacement> placements = await facade.SetSellTargetsAsync(options, percentage);
            return Results.Ok(new { placements });
        });
    }

    private static object ToPreviewResponse(StockPurchasePreviewEntry entry)
    {
        return new
        {
            previewId = entry.Id,
            createdAt = entry.CreatedAt,
            expiresAt = entry.ExpiresAt,
            availableMargin = entry.Plan.AvailableMargin,
            options = entry.Plan.Options,
            purchasePreviews = entry.Plan.PurchasePreviews,
            rankedStocks = entry.Plan.RankedStocks,
            existingHoldings = entry.Plan.ExistingHoldingSymbols,
            noPurchaseReason = entry.Plan.NoPurchaseReason
        };
    }
}

public sealed record PlaceStockPurchaseOrderRequest(string? Symbol);
