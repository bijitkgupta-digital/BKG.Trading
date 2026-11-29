namespace BKG.Trading.Domain.Entity;

public sealed class ETF
{
    public string ETFName { get; set; } = string.Empty;
    public decimal ATH { get; set; }
    public decimal CurrentPrice { get; set; }
    public decimal Level1 { get; set; }
    public decimal Level2 { get; set; }
    public decimal Level3 { get; set; }
    public decimal Level4 { get; set; }
    public string RecentPeak { get; set; } = string.Empty;
}
