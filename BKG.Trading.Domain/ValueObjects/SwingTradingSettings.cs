namespace BKG.Trading.Domain.ValueObjects;

// Shared technical settings only. Account-specific trading rules are under Accounts:{accountId}.
public sealed record SwingTradingSettings
{
    public int MinimumRequiredCandles { get; init; }
}
