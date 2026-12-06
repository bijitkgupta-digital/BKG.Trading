using BKG.Trading.Domain.Entity;
using Microsoft.Extensions.DependencyInjection;

namespace BKG.Trading.Web;

internal sealed class TradingWebSession : IDisposable
{
    private readonly object _sync = new();
    private TaskCompletionSource<string>? _pendingInput;
    private bool _loggedOut;

    public string? AccountId { get; set; }
    public string? LoginPrompt { get; private set; }
    public string? Error { get; set; }
    public string? Notice { get; set; }
    public bool IsLoggingIn { get; set; }
    public IServiceProvider? ServiceProvider { get; private set; }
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
    public IReadOnlyCollection<SellTargetOption>? SellTargetOptions { get; set; }
    public DateTimeOffset? SellPreviewExpiresAt { get; set; }
    public decimal SellTargetPercentage { get; set; }
    public bool IsProgressPanelVisible { get; set; }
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

    public void SetServiceProvider(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        lock (_sync)
        {
            if (!_loggedOut)
            {
                ServiceProvider = serviceProvider;
                IsLoggingIn = false;
                return;
            }
        }

        if (serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        throw new OperationCanceledException("The web session was logged out during broker authentication.");
    }

    public IServiceProvider? GetServiceProvider()
    {
        lock (_sync)
        {
            return ServiceProvider;
        }
    }

    public void Logout()
    {
        IServiceProvider? serviceProvider;
        lock (_sync)
        {
            _loggedOut = true;
            _pendingInput?.TrySetCanceled();
            _pendingInput = null;
            LoginPrompt = null;
            IsLoggingIn = false;
            AccountId = null;
            StockPurchasePlan = null;
            StockPreviewExpiresAt = null;
            SellTargetOptions = null;
            SellPreviewExpiresAt = null;
            IsProgressPanelVisible = false;
            serviceProvider = ServiceProvider;
            ServiceProvider = null;
        }

        if (serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    public void Dispose()
    {
        Logout();
    }
}
