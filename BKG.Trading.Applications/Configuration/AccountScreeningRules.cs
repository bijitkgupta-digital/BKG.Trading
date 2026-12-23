using BKG.Trading.Domain.ValueObjects;
using Microsoft.Extensions.Configuration;

namespace BKG.Trading.Applications.Configuration;

public sealed class AccountScreeningRules(IConfiguration configuration)
{
    public int MinimumRequiredCandles
    {
        get
        {
            int count = configuration.GetValue<int>("SwingTrading:MinimumRequiredCandles");
            if (count < 200) throw new InvalidOperationException("MinimumRequiredCandles must be at least 200.");
            return count;
        }
    }

    public BuyScreeningOptions GetBuy(string accountId)
    {
        var options = GetSection(accountId, "BuyScreening").Get<BuyScreeningOptions>()
            ?? throw new InvalidOperationException("BuyScreening configuration missing.");
        if (options.MinimumPurchaseScore is < 0 or > 100 || options.EntryRules.MinimumRSI > options.EntryRules.MaximumRSI)
            throw new InvalidOperationException("Invalid buy screening thresholds.");
        string[] names = ["DMA50Vs100", "DMA100Vs200", "CloseVsDMA20", "RSI14", "RSISlope",
            "VolumeRatio", "CandleBodyPercent", "CloseLocationValue", "ATRVolatilityPercent", "DailyChangePercent"];
        int[] maximums = [5, 5, 10, 10, 10, 20, 5, 10, 10, 15];
        for (int i = 0; i < names.Length; i++)
        {
            if (!options.ScoringRules.TryGetValue(names[i], out var rule) || rule.Bands.Count == 0)
                throw new InvalidOperationException($"Missing scoring rule: {names[i]}");
            decimal? previous = null;
            foreach (var band in rule.Bands)
            {
                if (previous.HasValue && band.Limit <= previous.Value)
                    throw new InvalidOperationException($"Unsorted or overlapping band boundaries: {names[i]}");
                if (band.Points < 0 || band.Points > maximums[i])
                    throw new InvalidOperationException($"Invalid points in {names[i]}");
                previous = band.Limit;
            }
            if (rule.AbovePoints < 0 || rule.AbovePoints > maximums[i])
                throw new InvalidOperationException($"Invalid AbovePoints in {names[i]}");
        }
        return options;
    }

    public SellScreeningOptions GetSell(string accountId)
    {
        var options = GetSection(accountId, "SellScreening").Get<SellScreeningOptions>()
            ?? throw new InvalidOperationException("SellScreening configuration missing.");
        if (options.RsiStrongBreakdownThreshold < 0 || options.RsiBreakdownThreshold > 100 ||
            options.DistributionVolumeRatioThreshold <= 0 || options.MinActiveAtrPercent <= 0)
            throw new InvalidOperationException("Invalid sell screening thresholds.");
        return options;
    }

    private IConfigurationSection GetSection(string accountId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        var section = configuration.GetSection($"Accounts:{accountId}:{name}");
        if (!section.Exists()) throw new InvalidOperationException($"Missing configuration: Accounts:{accountId}:{name}");
        return section;
    }
}
