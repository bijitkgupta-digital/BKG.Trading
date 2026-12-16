using System.Collections.Concurrent;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Api;

public sealed class StockPurchasePreviewStore
{
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<Guid, StockPurchasePreviewEntry> _entries = new();

    public StockPurchasePreviewEntry Create(string accountId, StockPurchasePlan plan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(plan);

        DateTimeOffset createdAt = DateTimeOffset.UtcNow;
        StockPurchasePreviewEntry entry = new(
            Guid.NewGuid(),
            accountId,
            plan,
            createdAt,
            createdAt.Add(PreviewLifetime));
        _entries[entry.Id] = entry;
        return entry;
    }

    public StockPurchasePreviewLookup Find(Guid previewId, string accountId)
    {
        if (!_entries.TryGetValue(previewId, out StockPurchasePreviewEntry? entry)
            || !string.Equals(entry.AccountId, accountId, StringComparison.OrdinalIgnoreCase))
        {
            return new StockPurchasePreviewLookup(StockPurchasePreviewState.NotFound, null);
        }

        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _entries.TryRemove(previewId, out _);
            return new StockPurchasePreviewLookup(StockPurchasePreviewState.Expired, null);
        }

        return new StockPurchasePreviewLookup(StockPurchasePreviewState.Available, entry);
    }

    public bool Remove(Guid previewId, string accountId)
    {
        StockPurchasePreviewLookup lookup = Find(previewId, accountId);
        return lookup.State == StockPurchasePreviewState.Available
            && _entries.TryRemove(previewId, out _);
    }
}

public sealed class StockPurchasePreviewEntry
{
    private readonly ConcurrentDictionary<string, string> _reservedOrders = new(StringComparer.OrdinalIgnoreCase);

    public StockPurchasePreviewEntry(
        Guid id,
        string accountId,
        StockPurchasePlan plan,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        Id = id;
        AccountId = accountId;
        Plan = plan;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; }
    public string AccountId { get; }
    public StockPurchasePlan Plan { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset ExpiresAt { get; }

    public bool TryReserveSymbol(string symbol, string idempotencyKey)
    {
        string reservedKey = _reservedOrders.GetOrAdd(symbol, idempotencyKey);
        return string.Equals(reservedKey, idempotencyKey, StringComparison.Ordinal);
    }
}

public sealed record StockPurchasePreviewLookup(
    StockPurchasePreviewState State,
    StockPurchasePreviewEntry? Entry);

public enum StockPurchasePreviewState
{
    NotFound,
    Expired,
    Available
}
