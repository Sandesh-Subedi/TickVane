using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using MarketIntel.Ingestion;
using MarketIntel.Ingestion.Sources;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateSlimBuilder(args);
builder.AddServiceDefaults("marketintel-ingestion");

builder.Services.AddOptions<IngestionOptions>()
    .Bind(builder.Configuration.GetSection(IngestionOptions.Section))
    .PostConfigure<IConfiguration>((o, config) =>
    {
        // An env var like Ingestion__Symbols=AAPL,MSFT arrives as a scalar the array binder ignores.
        var csv = config[$"{IngestionOptions.Section}:Symbols"];
        o.Symbols = SplitSymbols(string.IsNullOrWhiteSpace(csv) ? o.Symbols : [csv]);
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<AlpacaOptions>()
    .Bind(builder.Configuration.GetSection(AlpacaOptions.Section))
    .ValidateDataAnnotations()
    .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var u) && u.Scheme == "wss", "Alpaca:BaseUrl must be a wss:// URL.")
    .ValidateOnStart();

builder.Services.AddSingleton<ITickSource>(sp =>
    sp.GetRequiredService<IOptions<IngestionOptions>>().Value.Source switch
    {
        SourceKind.Alpaca => ActivatorUtilities.CreateInstance<AlpacaTickSource>(sp),
        _ => new SyntheticTickSource(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IOptions<IngestionOptions>>().Value),
    });

builder.Services.AddHostedService<IngestionWorker>();
builder.Services.AddHealthChecks().AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"]);

var app = builder.Build();
app.MapDefaultEndpoints();
await app.RunAsync();

// Env vars can't express arrays ergonomically, so accept "AAPL,MSFT" too.
static string[] SplitSymbols(string[] raw) =>
    raw.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
       .Distinct(StringComparer.OrdinalIgnoreCase)
       .ToArray();
