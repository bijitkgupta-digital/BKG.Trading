using BKG.Trading.Api;
using BKG.Trading.DependencyInjection;

WebApplicationOptions options = new()
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
};

WebApplicationBuilder builder = WebApplication.CreateBuilder(options);
builder.Services.AddProblemDetails();
builder.Services.AddTradingApplication(builder.Configuration);
builder.Services.AddSingleton<StockPurchasePreviewStore>();
builder.Services.AddSingleton<FileIdempotencyStore>();

WebApplication app = builder.Build();
app.Services.GetRequiredService<FileIdempotencyStore>();

string listenUrl = builder.Configuration["Api:ListenUrl"] ?? "http://127.0.0.1:5081";
if (!Uri.TryCreate(listenUrl, UriKind.Absolute, out Uri? listenUri)
    || (!string.Equals(listenUri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(listenUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
    || (string.Equals(listenUri.Scheme, "http", StringComparison.OrdinalIgnoreCase) && !listenUri.IsLoopback))
{
    throw new InvalidOperationException("Configure Api:ListenUrl with HTTPS, or use HTTP on a loopback address only.");
}

app.Urls.Clear();
app.Urls.Add(listenUrl);
app.UseExceptionHandler();
app.MapTradingApi();
app.Run();
