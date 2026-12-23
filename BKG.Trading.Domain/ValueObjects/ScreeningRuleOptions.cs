namespace BKG.Trading.Domain.ValueObjects;

public sealed class BuyScreeningOptions
{
    public decimal MinimumPurchaseScore { get; set; }
    public BuyEntryRules EntryRules { get; set; } = new();
    public Dictionary<string, ScoringRule> ScoringRules { get; set; } = new();
}
public sealed class BuyEntryRules
{
    public bool RequireDMA50AboveDMA100 { get; set; }
    public bool RequireDMA100AboveDMA200 { get; set; }
    public bool RequireCloseAboveDMA20 { get; set; }
    public decimal MinimumRSI { get; set; }
    public decimal MaximumRSI { get; set; }
    public decimal MinimumVolumeRatio { get; set; }
    public decimal MinimumATRVolatilityPercent { get; set; }
    public bool RequirePositiveDailyChange { get; set; }
}
public sealed class ScoringRule
{
    public List<ScoringBand> Bands { get; set; } = new();
    public decimal AbovePoints { get; set; }
}
public sealed class ScoringBand
{
    public decimal Limit { get; set; }
    public bool Inclusive { get; set; }
    public decimal Points { get; set; }
}
public sealed class SellScreeningOptions
{
    public decimal RsiBreakdownThreshold { get; set; }
    public decimal RsiStrongBreakdownThreshold { get; set; }
    public decimal RsiSharpDropThreshold { get; set; }
    public decimal DistributionVolumeRatioThreshold { get; set; }
    public decimal MinActiveAtrPercent { get; set; }
}
