using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Api;

public sealed class FileIdempotencyStore
{
    private readonly string _directory;

    public FileIdempotencyStore(IConfiguration configuration)
    {
        string? configuredDirectory = configuration["Api:IdempotencyDirectory"];
        string directory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "api-state", "idempotency")
            : configuredDirectory;
        _directory = Path.GetFullPath(Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(AppContext.BaseDirectory, directory));
        Directory.CreateDirectory(_directory);
    }

    public IdempotencyBeginResult Begin(string accountId, string idempotencyKey, string requestFingerprint)
    {
        Validate(accountId, idempotencyKey, requestFingerprint);
        string path = GetRecordPath(accountId, idempotencyKey);
        using MutexLease lease = AcquireMutex(path);

        IdempotencyRecord? existing = Read(path);
        if (existing is not null)
        {
            if (!string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return new IdempotencyBeginResult(IdempotencyBeginState.KeyConflict, existing);
            }

            if (string.Equals(existing.Status, "Retryable", StringComparison.Ordinal))
            {
                IdempotencyRecord retry = existing with
                {
                    Status = "InProgress",
                    StartedAt = DateTimeOffset.UtcNow
                };
                Write(path, retry);
                return new IdempotencyBeginResult(IdempotencyBeginState.Started, retry);
            }

            return new IdempotencyBeginResult(IdempotencyBeginState.Existing, existing);
        }

        IdempotencyRecord record = new(
            accountId,
            requestFingerprint,
            "InProgress",
            DateTimeOffset.UtcNow,
            null);
        Write(path, record);
        return new IdempotencyBeginResult(IdempotencyBeginState.Started, record);
    }

    public IdempotencyRecord? Get(string accountId, string idempotencyKey)
    {
        ValidateKey(accountId, idempotencyKey);
        string path = GetRecordPath(accountId, idempotencyKey);
        using MutexLease lease = AcquireMutex(path);
        return Read(path);
    }

    public IdempotencyRecord Complete(string accountId, string idempotencyKey, StockPurchaseResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        string path = GetRecordPath(accountId, idempotencyKey);
        using MutexLease lease = AcquireMutex(path);
        IdempotencyRecord record = Read(path)
            ?? throw new InvalidOperationException("The idempotency record was not found after order submission.");
        if (!string.Equals(record.Status, "InProgress", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The idempotency record is not in progress.");
        }

        IdempotencyRecord completed = record with
        {
            Status = "Completed",
            Result = result
        };
        Write(path, completed);
        return completed;
    }

    public IdempotencyRecord MarkRetryable(string accountId, string idempotencyKey)
    {
        string path = GetRecordPath(accountId, idempotencyKey);
        using MutexLease lease = AcquireMutex(path);
        IdempotencyRecord record = Read(path)
            ?? throw new InvalidOperationException("The idempotency record was not found before order submission.");
        if (!string.Equals(record.Status, "InProgress", StringComparison.Ordinal))
        {
            return record;
        }

        IdempotencyRecord retryable = record with { Status = "Retryable" };
        Write(path, retryable);
        return retryable;
    }

    public IdempotencyRecord MarkOutcomeUnknown(string accountId, string idempotencyKey)
    {
        string path = GetRecordPath(accountId, idempotencyKey);
        using MutexLease lease = AcquireMutex(path);
        IdempotencyRecord record = Read(path)
            ?? throw new InvalidOperationException("The idempotency record was not found after order submission.");
        if (!string.Equals(record.Status, "InProgress", StringComparison.Ordinal))
        {
            return record;
        }

        IdempotencyRecord unknown = record with { Status = "OutcomeUnknown" };
        Write(path, unknown);
        return unknown;
    }

    private string GetRecordPath(string accountId, string idempotencyKey)
    {
        string recordKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{accountId}\n{idempotencyKey}")));
        return Path.Combine(_directory, $"{recordKey}.json");
    }

    private static void Validate(string accountId, string idempotencyKey, string requestFingerprint)
    {
        ValidateKey(accountId, idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestFingerprint);
    }

    private static void ValidateKey(string accountId, string idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (idempotencyKey.Length > 128
            || !idempotencyKey.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '~'))
        {
            throw new ArgumentException("Idempotency keys must contain up to 128 URL-safe characters.", nameof(idempotencyKey));
        }
    }

    private static IdempotencyRecord? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<IdempotencyRecord>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException("The persisted API idempotency record is invalid.");
    }

    private static void Write(string path, IdempotencyRecord record)
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, JsonSerializer.SerializeToUtf8Bytes(record));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private MutexLease AcquireMutex(string path)
    {
        string mutexHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        Mutex mutex = new(false, $"BKG.Trading.Api.Idempotency.{mutexHash}");
        try
        {
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
                {
                    throw new TimeoutException("Timed out waiting for the API idempotency record lock.");
                }
            }
            catch (AbandonedMutexException)
            {
            }

            return new MutexLease(mutex);
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    private sealed class MutexLease : IDisposable
    {
        private readonly Mutex _mutex;

        public MutexLease(Mutex mutex)
        {
            _mutex = mutex;
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }
}

public sealed record IdempotencyRecord(
    string AccountId,
    string RequestFingerprint,
    string Status,
    DateTimeOffset StartedAt,
    StockPurchaseResult? Result);

public sealed record IdempotencyBeginResult(
    IdempotencyBeginState State,
    IdempotencyRecord Record);

public enum IdempotencyBeginState
{
    Started,
    Existing,
    KeyConflict
}
