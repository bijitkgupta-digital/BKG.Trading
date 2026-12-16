using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace BKG.Trading.Applications.StockSwing;

public sealed class ETFAverageService
{
    private readonly ITradingRepository _masterStore;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IBroker _broker;
    private readonly ILogger<ETFAverageService> _logger;

    public ETFAverageService(
        ITradingRepository masterStore,
        IMarketDataProvider marketDataProvider,
        IBroker broker,
        ILogger<ETFAverageService> logger)
    {
        _masterStore = masterStore;
        _marketDataProvider = marketDataProvider;
        _broker = broker;
        _logger = logger;
    }

    public async Task<ETFPurchaseResult> PurchaseAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ETF> etfs = await _masterStore.LoadETFMasterAsync(cancellationToken);
        HashSet<string> existingHoldings = (await _broker.GetExistingETFHoldings()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IDictionary<string, decimal> prices = await _marketDataProvider.GetLtpsAsync(etfs.Select(etf => etf.ETFName));
        List<ETFPurchaseRecord> purchases = new();

        foreach (ETF etf in etfs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!prices.TryGetValue(etf.ETFName, out decimal ltp) || ltp <= 0)
            {
                throw new InvalidOperationException($"No valid LTP was returned for ETF '{etf.ETFName}'.");
            }

            _logger.LogInformation("Evaluating ETF. Symbol={Symbol}, Ltp={Ltp}, ATH={ATH}", etf.ETFName, ltp, etf.ATH);
            if (ltp > etf.ATH)
            {
                etf.ATH = ltp;
                await _masterStore.SaveETFMasterAsync(etfs, cancellationToken);
                _logger.LogInformation("ETF ATH updated. Symbol={Symbol}, ATH={ATH}", etf.ETFName, etf.ATH);
                continue;
            }

            decimal referencePeak;
            if (existingHoldings.Contains(etf.ETFName))
            {
                if (string.IsNullOrWhiteSpace(etf.RecentPeak))
                {
                    _logger.LogWarning(
                        "Skipping held ETF because RecentPeak is not initialized. Symbol={Symbol}",
                        etf.ETFName);
                    continue;
                }

                if (!decimal.TryParse(etf.RecentPeak, NumberStyles.Number, CultureInfo.InvariantCulture, out referencePeak)
                    || referencePeak <= 0)
                {
                    throw new InvalidDataException($"RecentPeak for ETF '{etf.ETFName}' must be a positive invariant-culture number.");
                }

                if (ltp >= referencePeak)
                {
                    etf.RecentPeak = ltp.ToString(CultureInfo.InvariantCulture);
                    await _masterStore.SaveETFMasterAsync(etfs, cancellationToken);
                    _logger.LogInformation("ETF recent peak updated. Symbol={Symbol}, RecentPeak={RecentPeak}", etf.ETFName, etf.RecentPeak);
                    continue;
                }
            }
            else
            {
                referencePeak = etf.ATH;
            }

            int purchaseUnits = GetPurchaseUnits(etf, referencePeak, ltp);
            if (purchaseUnits == 0)
            {
                _logger.LogInformation("No ETF purchase level reached. Symbol={Symbol}, Ltp={Ltp}, ReferencePeak={ReferencePeak}", etf.ETFName, ltp, referencePeak);
                continue;
            }

            _logger.LogInformation("Placing ETF market buy order. Symbol={Symbol}, PurchaseLevel={PurchaseLevel}, Quantity={Quantity}, Ltp={Ltp}", etf.ETFName, purchaseUnits, purchaseUnits, ltp);
            await _broker.PlaceMarketBuyOrderAsync(etf.ETFName, purchaseUnits);
            etf.RecentPeak = ltp.ToString(CultureInfo.InvariantCulture);
            await _masterStore.SaveETFMasterAsync(etfs, cancellationToken);
            purchases.Add(new ETFPurchaseRecord
            {
                Symbol = etf.ETFName,
                Ltp = ltp,
                UnitsPurchased = purchaseUnits
            });
        }

        _logger.LogInformation("ETF average purchase completed. PurchaseCount={PurchaseCount}", purchases.Count);
        return new ETFPurchaseResult
        {
            ExecutedAt = DateTime.UtcNow,
            Purchases = purchases
        };
    }

    private static int GetPurchaseUnits(ETF etf, decimal referencePeak, decimal ltp)
    {
        decimal drawdownPercentage = (referencePeak - ltp) / referencePeak * 100m;
        switch (drawdownPercentage)
        {
            case decimal value when value >= etf.Level4:
                return 4;
            case decimal value when value >= etf.Level3:
                return 3;
            case decimal value when value >= etf.Level2:
                return 2;
            case decimal value when value >= etf.Level1:
                return 1;
            default:
                return 0;
        }
    }
}
