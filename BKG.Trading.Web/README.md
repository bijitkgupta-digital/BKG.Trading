# BKG Trading Web

A small localhost-only web UI for the trading actions available in the Console. It uses the shared `TradingServiceFactory`, the same account list and trading settings from `BKG.Trading.Console/appsettings.json`, and the account-specific ETF master files from the Console project.

## Run

From the solution directory:

```powershell
dotnet run --project .\BKG.Trading.Web\BKG.Trading.Web.csproj
```

Open <http://127.0.0.1:5080>. Select Bijit Kumar Gupta or Sayantani Koley and complete the broker login prompt. The login token is submitted to the local app and is not included in the URL. Kite tokens are stored beside the application as `<account-prefix>_ddMMyyyy_kitetoken.txt`; logging out removes that account's dated token files.

The UI supports ETF average purchase, stock swing ranking and purchase preview, individual stock buys, Buy All, sell-target preview/confirmation, and a fourth Progress & Charts action panel. Clicking the Progress & Charts action shows its placeholder detail panel below the actions. Each browser click runs one stock scan; repeat the scan from the UI as needed. Buy and sell previews expire after five minutes. Logging out clears the web session and its local broker-token cache, requiring a fresh broker login next time. The app binds only to loopback; do not expose it to a network without adding proper user authentication and deployment security.
