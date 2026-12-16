using BKG.Trading.Domain.Entity;

namespace BKG.Trading.Web;

internal sealed class TradingWebSession : IDisposable
{
    private readonly object _sync = new();
    private TaskCompletionSource<string>? _pendingInput;
    private bool _loggedOut;
    private long _loginAttemptId;

    public string? AccountId { get; set; }
    public string? LoginPrompt { get; private set; }
    public string? Error { get; set; }
    public string? Notice { get; set; }
    public bool IsLoggingIn { get; set; }
    public bool IsAuthenticated { get; private set; }
    public bool IsLoggedOut
    {
        get
        {
            lock (_sync)
            {
                return _loggedOut;
            }
        }
    }

    public StockPurchasePlan? StockPurchasePlan { get; set; }
    public DateTimeOffset? StockPreviewExpiresAt { get; set; }
    public DateTimeOffset? CandidatesUpdatedAt { get; set; }
    public HoldingsReview? HoldingsReview { get; set; }
    public decimal AvailableMargin { get; set; }
    public DateTimeOffset? HoldingsUpdatedAt { get; set; }
    public IReadOnlyCollection<SellTargetOption>? SellTargetOptions { get; set; }
    public SellScreenerResult? SellScreenerResult { get; set; }
    public DateTimeOffset? SellPreviewExpiresAt { get; set; }
    public decimal SellTargetPercentage { get; set; }
    public decimal StockCapitalUsed { get; set; }
    public HashSet<string> CompletedStockSymbols { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SemaphoreSlim OperationLock { get; } = new(1, 1);

    public string RequestInput(string prompt)
    {
        TaskCompletionSource<string> input = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            _pendingInput = input;
            LoginPrompt = prompt;
        }

        try
        {
            return input.Task.WaitAsync(TimeSpan.FromMinutes(5)).GetAwaiter().GetResult();
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_pendingInput, input))
                {
                    _pendingInput = null;
                    LoginPrompt = null;
                }
            }
        }
    }

    public bool SubmitInput(string value)
    {
        lock (_sync)
        {
            return _pendingInput?.TrySetResult(value) ?? false;
        }
    }

    public string? GetLoginPrompt()
    {
        lock (_sync)
        {
            return LoginPrompt;
        }
    }

    public long StartLogin(string accountId)
    {
        lock (_sync)
        {
            AccountId = accountId;
            Error = null;
            Notice = null;
            IsLoggingIn = true;
            IsAuthenticated = false;
            return ++_loginAttemptId;
        }
    }

    public bool IsCurrentLogin(long loginAttemptId)
    {
        lock (_sync)
        {
            return !_loggedOut && IsLoggingIn && _loginAttemptId == loginAttemptId;
        }
    }

    public void ChangeAccount()
    {
        lock (_sync)
        {
            _loginAttemptId++;
            _pendingInput?.TrySetCanceled();
            _pendingInput = null;
            LoginPrompt = null;
            IsLoggingIn = false;
            IsAuthenticated = false;
            AccountId = null;
            Error = null;
            Notice = null;
        }
    }

    public void CompleteLogin(long loginAttemptId)
    {
        lock (_sync)
        {
            if (!_loggedOut && IsLoggingIn && _loginAttemptId == loginAttemptId)
            {
                IsAuthenticated = true;
                IsLoggingIn = false;
                return;
            }
        }

        throw new OperationCanceledException("The web session changed accounts during broker authentication.");
    }

    public void Logout()
    {
        lock (_sync)
        {
            _loggedOut = true;
            _pendingInput?.TrySetCanceled();
            _pendingInput = null;
            LoginPrompt = null;
            IsLoggingIn = false;
            IsAuthenticated = false;
            AccountId = null;
            StockPurchasePlan = null;
            StockPreviewExpiresAt = null;
            CandidatesUpdatedAt = null;
            HoldingsReview = null;
            AvailableMargin = 0m;
            HoldingsUpdatedAt = null;
            StockCapitalUsed = 0;
            CompletedStockSymbols.Clear();
            SellTargetOptions = null;
            SellScreenerResult = null;
            SellPreviewExpiresAt = null;
        }
    }

    public void Dispose()
    {
        Logout();
    }
}
