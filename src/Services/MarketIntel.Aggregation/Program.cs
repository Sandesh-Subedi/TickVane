using MarketIntel.Aggregation;
using MarketIntel.Aggregation.Pipeline;
using MarketIntel.Aggregation.Storage;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using Microsoft.Extensions.Options;
using Npgsql;

var builder = WebApplication.CreateSlimBuilder(args);
builder.AddServiceDefaults("marketintel-aggregation");

builder.Services.AddOptions<AggregationOptions>()
    .Bind(builder.Configuration.GetSection(AggregationOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var connectionString = builder.Configuration.GetConnectionString("Timescale")
    ?? throw new InvalidOperationException("ConnectionStrings:Timescale is required.");
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());

builder.Services.AddSingleton<ICandleStore, TimescaleCandleStore>();
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<AggregationOptions>>().Value;
    return new CandleAggregatorOptions { AllowedLateness = o.AllowedLateness, IdleTimeout = o.IdleTimeout };
});
builder.Services.AddSingleton<AggregationEngine>();
builder.Services.AddHostedService<AggregationWorker>();

builder.Services.AddHealthChecks()
    .AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"])
    .AddNpgSql(sp => sp.GetRequiredService<NpgsqlDataSource>(), name: "timescale", tags: ["ready"]);

var app = builder.Build();
app.MapDefaultEndpoints();
await app.RunAsync();
