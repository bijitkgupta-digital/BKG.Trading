# BKG.Trading Application, API, and Host Architecture

**Status:** Design proposal only; no implementation changes are included in this document.  
**Decision:** SPA/Web, Console, and API are separate presentation/host boundaries. Each calls the Application layer directly. SPA/Web does not call the REST API.

## 1. Goals and architectural decisions

- Provide RESTful resources for independent API consumers, including reusable account, market-data, ranking, holdings, and order reads.
- Keep Application as the only business-use-case boundary used by the API, Web/SPA, and Console.
- Keep the REST API independent from the first-party Web UI. The Web UI does not use the REST API as an internal proxy.
- Centralize business rules and orchestration so the three hosts cannot drift in stock allocation, eligibility, or order submission behavior.
- Keep broker, market-data, persistence, notification, and export implementations behind Application-owned ports.
- Use `BKG.Trading.Infrastructure` for integration plugins such as WhatsApp, Telegram, Excel, and Email; keep their vendor libraries and transport details out of Application and the hosts.
- Re-align the existing projects incrementally while preserving the working Web and Console flows.

## 2. Current solution observations

The solution currently contains these projects:

- `BKG.Trading.Domain`
- `BKG.Trading.Applications`
- `BKG.Trading.Adapters`
- `BKG.Trading.Repository`
- `BKG.Trading.DependencyInjection`
- `BKG.Trading.Infrastructure`
- `BKG.Trading.Web`
- `BKG.Trading.Console`

Current responsibilities and issues relevant to the redesign:

- `Applications` contains `StockSwingService`, `ETFAverageService`, and `StockSwingScreener`. These already orchestrate use cases, but broad service classes combine several workflows.
- `Domain` has trading data and policies, but also contains infrastructure-facing contracts such as `IBroker`, `IMarketDataProvider`, and `ITradingRepository`, plus configuration models. These boundaries should be reviewed and mostly moved to Application or host configuration.
- `Web/Program.cs` currently renders HTML and contains a large `/action` switch that performs login and trading workflows. This should become a thin Web presentation boundary that calls Application use cases.
- `Console` uses Application services, but its project references implementation projects directly. The Console host should not need vendor and repository implementations as compile-time dependencies.
- `DependencyInjection` currently constructs account-scoped services asynchronously, including broker clients. Preserve it as the shared composition root and add registrations for the Infrastructure plugins there.
- `Infrastructure` is intended to hold integration plugins, including WhatsApp, Telegram, Excel, and Email. It should implement Application ports and contain integration-specific transport, file-format, and vendor-library details; it is not a second composition root.

## 3. Target dependency model

```mermaid
flowchart LR
	Domain[Domain<br/>entities and rules]
	Applications[Applications<br/>use cases and ports]
	Adapters[Adapters<br/>broker and market data]
	Repository[Repository<br/>persistence]
	Infrastructure[Infrastructure plugins<br/>WhatsApp, Telegram, Excel, Email]
	DependencyInjection[DependencyInjection<br/>shared composition root]
	Web[Web/SPA]
	Console[Console]
	Api[REST API]

	Applications -->|references| Domain
	Adapters -->|implements ports| Applications
	Repository -->|implements ports| Applications
	Infrastructure -->|implements ports| Applications
	Web -->|calls directly| Applications
	Console -->|calls directly| Applications
	Api -->|calls directly| Applications
	Web --> DependencyInjection
	Console --> DependencyInjection
	Api --> DependencyInjection
	DependencyInjection --> Adapters
	DependencyInjection --> Repository
	DependencyInjection --> Infrastructure
	DependencyInjection --> Applications
```

The hosts call Application directly. They do not call each other:

- **Web/SPA host -> Application**
- **Console host -> Application**
- **REST API host -> Application**

The API is a separate interface for external/independent API clients. It is not the backend-for-frontend used by the SPA.

### Important SPA implementation note

A browser-only JavaScript SPA cannot reference and execute a server-side .NET Application project directly. To honor the decision that the SPA does not call the REST API, the Web host must execute Application use cases server-side. The browser communicates with its own Web host using the Web UI's normal page/form or UI-specific interaction mechanism; this is not a call from the SPA to the public REST API. If the intended SPA is entirely browser-hosted with no server-side Web interaction boundary, the direct-Application requirement would need reconsideration because Application code and broker credentials must not run in the untrusted browser.

## 4. REST API resource design

The API is a presentation adapter over Application. Endpoints bind/validate HTTP input, invoke an Application query or command, and map its result to an HTTP representation. Endpoints must not call broker SDKs, repositories, or domain services directly.

### Read resources

| Method | Endpoint | Purpose |
|---|---|---|
| `GET` | `/api/accounts` | Configured account identifiers and display names only; never credentials |
| `GET` | `/api/sessions/current` | Current API client's authentication/session state |
| `GET` | `/api/accounts/{accountId}/margin` | Available margin |
| `GET` | `/api/accounts/{accountId}/holdings?assetType=stock\|etf` | Account holdings by asset class |
| `GET` | `/api/accounts/{accountId}/positions` | Current stock positions |
| `GET` | `/api/accounts/{accountId}/sell-targets` | Active sell targets |
| `GET` | `/api/accounts/{accountId}/stock-rankings` | Latest screened/ranked stock data |
| `GET` | `/api/accounts/{accountId}/quotes?symbols=...` | Latest quotes for one or more symbols |
| `GET` | `/api/accounts/{accountId}/etfs` | ETF master entries used by the strategy |
| `GET` | `/api/accounts/{accountId}/order-requests/{idempotencyKey}` | Status/result for an idempotent order request |

Every API route except `/healthz` requires an account-scoped `X-API-Key`. The key is mapped to exactly one configured account; callers cannot select another account by changing the route parameter.

### Preview resources

| Method | Endpoint | Purpose |
|---|---|---|
| `POST` | `/api/accounts/{accountId}/stock-purchase-previews` | Create a stock-purchase preview resource |
| `GET` | `/api/accounts/{accountId}/stock-purchase-previews/{previewId}` | Read preview estimates, item eligibility, and disabled reasons |
| `DELETE` | `/api/accounts/{accountId}/stock-purchase-previews/{previewId}` | Discard a preview |
| `POST` | `/api/accounts/{accountId}/sell-target-previews` | Create a sell-target preview resource using requested parameters |
| `GET` | `/api/accounts/{accountId}/sell-target-previews/{previewId}` | Read proposed targets and item details |
| `DELETE` | `/api/accounts/{accountId}/sell-target-previews/{previewId}` | Discard a sell-target preview |

`POST` is suitable here because it creates a preview resource in a collection. It should return a resource representation and `Location` header, for example `201 Created` with `/api/stock-purchase-previews/{previewId}`. A preview should include owner/account scope, creation time, expiry, status, and item-level eligibility information.

### Order resources

| Method | Endpoint | Purpose |
|---|---|---|
| `POST` | `/api/accounts/{accountId}/stock-purchase-previews/{previewId}/orders` | Create one order from an eligible preview item; requires `Idempotency-Key` |
| `POST` | `/api/order-batches` | Create a batch from remaining eligible items in a preview (the Buy All action) |
| `POST` | `/api/sell-target-orders` | Create sell-target orders from an eligible sell-target preview |
| `POST` | `/api/etf-order-batches` | Create an order batch generated by the ETF strategy |

Order creation is a state-changing operation and uses `POST` to create an order or batch resource. The request should refer to a preview item or preview ID. It must not treat browser-submitted price, quantity, allocation, or eligibility as authoritative.

### API authentication and broker session

- API clients authenticate with `X-API-Key`. Each unique key is configured under `Api:Clients:{clientName}` and maps to one configured `AccountId`.
- Keep API keys in environment variables or a secret provider, not committed appsettings. Keys must contain at least 32 characters.
- `GET /api/sessions/current` reports whether the mapped account can initialize its broker session.
- Broker authentication remains in the Web UI. The API reads the existing broker token cache and does not accept or return broker tokens.
- Set `Trading:BrokerTokenCacheDirectory` to the same protected absolute path in Web and API configuration. If omitted, each host keeps its existing `AppContext.BaseDirectory` default and they will not share broker login state.
- The API listens on loopback by default. Use HTTPS and protect the shared token directory and idempotency-state directory before allowing remote callers.

The implemented stock-order endpoint requires an unexpired server-created preview and an eligible symbol from that preview. It records an idempotency intent before calling the broker. Completed requests replay the stored result; an uncertain broker outcome is never automatically resubmitted and requires reconciliation. The file-backed idempotency store is for a single API host instance. Batch, sell-target, and ETF order endpoints remain deferred until partial-batch and retry semantics are agreed.

### HTTP conventions

- Use resource nouns and HTTP semantics; avoid `/run`, `/confirm`, or `/buy-now` command-style routes.
- `GET` must be read-only; `POST` creates previews/orders/batches/session resources; `PUT` replaces a session authentication representation; `DELETE` discards or ends resources.
- Return `ProblemDetails`-style errors consistently and use HTTP status codes precisely.
- Include cancellation, pagination for potentially large order collections, and an idempotency key for order creation.
- Scope every account-specific request to the authenticated principal/session. Validate authorization even if the request contains an `accountId` path segment.
- `GET /api/orders` is a proposed capability; the current broker contract does not expose a general order-history read, so this may require adapter support or be deferred.

## 5. Target project responsibilities and changes

| Project | Target responsibility and planned alignment |
|---|---|
| `BKG.Trading.Domain` | Keep business entities, value objects, invariants, and policies. Remove HTTP/vendor/configuration concerns. Move external service ports out unless they are demonstrably domain abstractions. |
| `BKG.Trading.Applications` | Own use-case orchestration, application ports, command/query DTOs, validation that coordinates domain policies, and results. This is the shared boundary called directly by Web, Console, and API. |
| `BKG.Trading.Adapters` | Implement broker and market-data ports using Kite, Fyers, Yahoo, TradingView, or future vendors. Keep vendor models and SDK references here. |
| `BKG.Trading.Repository` | Implement Application-owned persistence ports for ETF master and future stored previews/order records. Keep storage format and SQL/JSON details here. |
| `BKG.Trading.DependencyInjection` | Keep as the single shared composition root. Register equivalent Application services, Adapters, Repository, and Infrastructure plugins for all hosts, including account-scoped broker clients. |
| `BKG.Trading.Infrastructure` | Own integration plugins for WhatsApp, Telegram, Excel, and Email. Implement narrow Application ports for notifications, report/export generation, or delivery; keep vendor SDKs, protocols, credentials access, and file-format details here. Do not put trading policies or a competing composition root here. |
| `BKG.Trading.Web` | Own SPA/Web rendering and Web-specific interaction/session state. Call Application use cases directly server-side. Do not call the REST API. |
| `BKG.Trading.Console` | Own terminal prompts/output and command parsing. Call Application use cases directly. Remove direct dependencies on concrete adapters/repositories. |
| **New `BKG.Trading.Api`** | Own REST routing, HTTP binding, authentication/authorization integration, status/error mapping, and API DTOs. Call Application use cases directly; do not call Web or vendor implementations. |

### Reference direction

- `Domain` is referenced by `Applications`.
- `Applications` defines ports for broker/market-data access, persistence, notifications, and report/export delivery.
- `Adapters`, `Repository`, and `Infrastructure` implement the relevant Application ports and depend inward on Application contracts where needed.
- `DependencyInjection` is the single composition root. It references Application, Adapters, Repository, and Infrastructure to register the implementations and construct host-ready services.
- Web, Console, and API reference Application plus the composition entry point needed to obtain configured services. They should not reference Adapters, Repository, or Infrastructure directly.
- Adapters, Repository, and Infrastructure do not reference the Web, Console, or API hosts.

## 6. Application layer design

The existing broad services are a starting point, not the final boundary. Refactor toward focused use cases, using ordinary classes/handlers; a mediator framework is not required.

### Queries

- `GetConfiguredAccounts`
- `GetCurrentSession`
- `GetAvailableMargin`
- `GetHoldings`
- `GetPositions`
- `GetActiveSellTargets`
- `GetStockRankings`
- `GetQuotes`
- `GetOrders` (when supported)
- `GetETFMaster`
- `GetStockPurchasePreview`
- `GetSellTargetPreview`

### Commands

- `StartAccountSession`
- `SubmitAuthenticationResponse`
- `EndAccountSession`
- `CreateStockPurchasePreview`
- `PlaceStockOrderFromPreview`
- `CreateStockOrderBatchFromPreview`
- `DiscardStockPurchasePreview`
- `CreateSellTargetPreview`
- `PlaceSellTargetOrdersFromPreview`
- `DiscardSellTargetPreview`
- `CreateETFOrderBatch`

Each use case should have a clear input, result, validation boundary, and failure model. Shared policies such as stock allocation, minimum sell markup, and order-type selection belong in reusable Application/Domain policies, not duplicated in the hosts.

### Application ports

Replace the broad or misplaced interfaces with ports that reflect actual use cases. Candidate boundaries:

- `IBrokerAccountReader` — margin, holdings, positions, active targets.
- `IBrokerOrderWriter` — submit buy/sell orders and return external order identifiers/results.
- `IMarketDataReader` — quotes and historical candles.
- `IScreener` or ranking provider — return screened symbols/rank data where screening is external.
- `IETFMasterRepository` — load/update ETF master data.
- `IOrderHistoryReader` — order history, if supported and required.
- Session/authentication port — account-specific broker connection lifecycle, where applicable.
- `ITradeNotificationSender` (or focused notification ports) — deliver approved application events through WhatsApp, Telegram, or Email implementations in Infrastructure.
- `ITradeReportExporter` — create/export requested trading reports, including Excel output, through an Infrastructure implementation.

These plugins are optional integrations: use cases depend only on Application interfaces, and hosts select/configure enabled implementations through the shared composition root. Keep message templates and export schemas at the appropriate Application/presentation boundary; Infrastructure handles delivery and format mechanics. Do not let a plugin make trading, allocation, or order-eligibility decisions. Avoid forcing a query to depend on order-writing APIs. Define ports in Application because use cases consume them; Adapters, Repository, or Infrastructure implement them.

## 7. Domain and DDD boundaries

Use DDD where it clarifies trading behavior; do not add domain ceremony without business value.

Possible domain concepts:

- Value objects: `Symbol`, `Money`, `Quantity`, `Percentage`, account identifiers.
- Stock-purchase preview and preview item: status, expiry, per-symbol suggested values, eligibility and disabled reason.
- Sell-target preview and target item.
- Allocation policy and sell-target pricing policy, enforcing business invariants.
- Order/batch lifecycle state only where the application must track its own lifecycle.

A preview price is an estimate, not an execution guarantee. Broker order IDs and exchange execution details are external facts represented in application results or integration models. Avoid making Domain depend on `appsettings.json`-bound classes or broker SDK types. Review `TradingSettings`, `KiteAccountSettings`, `FyersSettings`, and vendor-specific payload/result types for correct ownership.

## 8. SOLID application

- **Single Responsibility:** HTTP mapping, Web UI behavior, Console interaction, use-case orchestration, domain policy, and vendor integration each have focused responsibilities.
- **Open/Closed:** Add a market-data or broker implementation through a port implementation rather than vendor-specific branches in use cases.
- **Liskov Substitution:** Verify adapter implementations satisfy the semantics and error behavior of their ports with contract tests.
- **Interface Segregation:** Use narrow read and write ports rather than one oversized broker interface.
- **Dependency Inversion:** Application depends on abstractions; hosts do not instantiate Kite/Yahoo/JSON implementations.

## 9. Preview and order lifecycle

A preview is a server-owned, account-scoped resource with an ID, created/expiry timestamps, status, and item-level details. A preview can be read until it is expired, discarded, or consumed according to the agreed lifecycle.

For an individual order or Buy All batch, Application should:

1. Verify preview ownership/account scope and expiry.
2. Verify each selected item is eligible and has not already been submitted.
3. Revalidate relevant holdings, margin, and market values according to the order policy.
4. Submit via the broker port.
5. Record/report outcomes and return an order or batch representation.
6. Use idempotency protection and explicitly report duplicate submissions.

A broker and local storage do not share an atomic transaction. A batch can partially succeed. Return per-item outcomes and errors rather than a success-shaped response that hides partial completion.

## 10. Host behavior

### Web/SPA

- The Web host owns page rendering, browser-specific interactions, and its own session state.
- Its server-side handlers call Application directly.
- It does not use REST API endpoints as an internal backend.
- Browser inputs are untrusted; all order and preview validation remains server-side in Application.

### Console

- Keeps command parsing, terminal confirmation, and output formatting.
- Calls the same Application preview/order use cases as Web and API.
- Does not duplicate allocation, eligibility, or broker submission logic.

### REST API

- Is an independent HTTP host for other clients and integrations.
- Calls Application directly and maps Application results into HTTP representations.
- Uses account-scoped API keys and a shared Web/API broker-token cache; the API does not expose broker secrets or accept broker tokens.
- Does not call the Web host or Console, and does not access adapters/repositories directly.

## 11. Migration sequence

1. **Confirm contracts:** Agree API resource representations, preview expiry, account authorization, idempotency, and partial-batch response semantics.
2. **Refactor Application:** Introduce focused use cases and ports; maintain temporary facades for current callers where useful.
3. **Align composition:** Keep DependencyInjection as the single composition root. Register Application services, broker/market-data Adapters, Repository, and opt-in Infrastructure plugins so all hosts receive consistent configuration.
4. **Add Infrastructure plugin ports and implementations:** Define notification and report/export contracts in Application; implement WhatsApp, Telegram, Email, and Excel integrations in Infrastructure. Keep each integration configurable and optional, and test it behind its port.
5. **Align Console:** Route all operations through Application use cases and remove direct implementation project references. (Completed for project references.)
6. **Align Web:** Replace business orchestration in `Program.cs` with calls to Application. Keep the Web presentation flow independent of the REST API. (Application calls are direct; further handler extraction remains.)
7. **Create API host:** Add `BKG.Trading.Api` with account-scoped API-key authorization, Web-managed broker authentication, read resources, stock previews, and idempotent single-stock orders. (Initial host implemented; batch, sell-target, and ETF order resources remain.)
8. **Add tests:** Application unit tests, adapter/plugin contract tests, API integration tests, Web interaction tests, and Console workflow tests.
9. **Retire legacy paths:** Remove the Web `/action` switch and temporary facades only after equivalent flows pass in each host.
10. **Enforce architecture:** Add project-reference checks to prevent hosts from reaching into Adapters, Repository, or Infrastructure, or depending on one another.

## 12. Acceptance criteria

- Web, Console, and API each call Application directly; none uses another host as its business backend.
- Allocation, eligibility, preview validation, and order workflows are implemented once and reused.
- API reads provide independent account, margin, holdings, positions, ranking, quote, and supported order data.
- REST endpoints expose resources and use consistent status and error representations.
- No host receives or trusts browser-supplied values as authoritative order data.
- Account secrets, broker credentials, and messaging-provider credentials never appear in resource representations or logs.
- WhatsApp, Telegram, Email, and Excel integrations are implemented in Infrastructure behind Application ports and can be enabled/configured without changing trading policies or host workflows.
- Partial order-batch outcomes are explicit and retry behavior is defined.
- Project references express the dependency direction and are verified in CI/tests.
- Existing Web and Console user flows remain supported during migration.
