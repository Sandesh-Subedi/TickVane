using MarketIntel.Gateway.Api;
using MarketIntel.Gateway.Data;
using MarketIntel.Gateway.Hubs;
using MarketIntel.Gateway.Security;
using MarketIntel.Gateway.Streaming;
using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults("marketintel-gateway");

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;               // don't advertise the server stack
    k.Limits.MaxRequestBodySize = 64 * 1024; // the API is read-only
    k.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
});

// ---- Security --------------------------------------------------------------
builder.Services.AddPlatformAuth(builder.Configuration, builder.Environment);
builder.Services.AddPlatformRateLimiting(builder.Configuration);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)  // explicit allow-list; never AllowAnyOrigin with credentials
    .WithMethods("GET", "POST")
    .WithHeaders("Authorization", "Content-Type", "X-Requested-With", "X-SignalR-User-Agent")
    .AllowCredentials()
    .SetPreflightMaxAge(TimeSpan.FromHours(1))));

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Behind the ALB/ingress; trust only the cluster network (configure KnownNetworks in production).
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

builder.Services.AddProblemDetails(); // RFC 7807 errors; no stack traces leave the process
builder.Services.AddOutputCache();
builder.Services.AddOpenApi();

// ---- Data ------------------------------------------------------------------
var connectionString = builder.Configuration.GetConnectionString("TimescaleReadOnly")
    ?? throw new InvalidOperationException("ConnectionStrings:TimescaleReadOnly is required.");
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
builder.Services.AddSingleton<ICandleQueries, CandleQueries>();

// ---- Real-time -------------------------------------------------------------
builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 8 * 1024;     // clients only send small subscribe calls
    o.MaximumParallelInvocationsPerClient = 1;
    o.EnableDetailedErrors = builder.Environment.IsDevelopment();
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<SubscriptionRegistry>();
builder.Services.AddHostedService<MarketFeedConsumer>();

builder.Services.AddHealthChecks()
    .AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"])
    .AddNpgSql(sp => sp.GetRequiredService<NpgsqlDataSource>(), name: "timescale", tags: ["ready"]);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseSecurityHeaders();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseOutputCache();

app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapDevTokenEndpoint();
app.MapMarketApi();
app.MapHub<MarketHub>(MarketHub.Path, o =>
{
    // WebSockets only: no long-polling means no sticky sessions needed behind the load balancer.
    o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
});

await app.RunAsync();

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
