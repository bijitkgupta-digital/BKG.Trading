namespace BKG.Trading.Desktop.Services;

public sealed class RequestTokenInput
{
    private string? _requestToken;

    public void SetToken(string requestToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestToken);
        _requestToken = requestToken.Trim();
    }

    public string Read(string prompt)
    {
        string token = _requestToken ?? throw new InvalidOperationException("Request token was not provided.");
        _requestToken = null;
        return token;
    }

    public void Clear()
    {
        _requestToken = null;
    }
}