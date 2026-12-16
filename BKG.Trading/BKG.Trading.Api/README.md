# BKG.Trading API

The API is a separate host that calls Application services through the shared `TradingServiceFactory`. It does not reference adapter or repository projects directly.

## Configuration

Configure the API host's account settings and API clients using environment variables, user secrets, or a protected secret provider. Do not commit API keys, broker API keys, or broker API secrets.

Each API client must map to exactly one configured account. API keys must be unique and at least 32 characters long:

```text
Api__Clients__<client-name>__ApiKey=<strong-random-key>
Api__Clients__<client-name>__AccountId=<configured-account-id>
Accounts__<account-id>__DisplayName=<display-name>
Accounts__<account-id>__ApiKey=<broker-api-key>
Accounts__<account-id>__ApiSecret=<broker-api-secret>
```

Provide the remaining account and `Trading` settings required by the selected broker/strategy. ETF master files are copied from the Console project during build and publish.

Broker authentication is performed in the Web UI. Configure the **same protected absolute directory** for both Web and API using `Trading__BrokerTokenCacheDirectory`; both hosts must run with filesystem permission to read and update it. When this setting is empty, the existing host-local `AppContext.BaseDirectory` behavior is preserved and the API cannot reuse the Web login.

Set `Api__IdempotencyDirectory` to a persistent, writable directory for order request records. By default, records are written under the API host's `api-state\idempotency` directory. Run one API instance when using this file-backed store; do not share it between machines or replicas. An order left `InProgress` or `OutcomeUnknown` after a crash is not automatically resubmitted.

The API listens on `http://127.0.0.1:5081` by default. Keep it loopback-only unless HTTPS and the API-key secret are protected end-to-end.

## Endpoints

Except `/healthz`, all routes require `X-API-Key`. Account routes are restricted to the account mapped to that key.

- `GET /api/accounts`
- `GET /api/sessions/current`
- `GET /api/accounts/{accountId}/margin`
- `GET /api/accounts/{accountId}/holdings?assetType=stock|etf`
- `GET /api/accounts/{accountId}/positions`
- `GET /api/accounts/{accountId}/sell-targets`
- `GET /api/accounts/{accountId}/stock-rankings`
- `GET /api/accounts/{accountId}/quotes?symbols=ABC,XYZ`
- `GET /api/accounts/{accountId}/etfs`
- `POST /api/accounts/{accountId}/stock-purchase-previews`
- `GET` and `DELETE /api/accounts/{accountId}/stock-purchase-previews/{previewId}`
- `POST /api/accounts/{accountId}/stock-purchase-previews/{previewId}/orders` with `Idempotency-Key` and a JSON `symbol`
- `GET /api/accounts/{accountId}/order-requests/{idempotencyKey}`

Stock previews expire after five minutes. The order endpoint accepts only a symbol that is eligible in the stored preview. Reuse the same idempotency key to safely retrieve a completed result. If the API reports an uncertain outcome, verify the broker order before attempting another order; the API deliberately will not submit it again automatically.

Order batches, ETF orders, and sell-target orders are not exposed yet.
