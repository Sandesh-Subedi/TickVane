using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketIntel.Gateway.Security;

/// <summary>
/// Per-identity token buckets. Authenticated users are limited by subject; anonymous traffic by IP.
/// This is a second line of defence — the edge (CloudFront + AWS WAF) handles volumetric abuse.
/// </summary>
public static class RateLimits
{
    public const string PerUser = "per-user";

    public static IServiceCollection AddPlatformRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        var permitsPerMinute = config.GetValue("RateLimiting:PermitsPerMinute", 120);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                {
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };

            o.AddPolicy(PerUser, ctx =>
            {
                var key = ctx.User.Identity?.IsAuthenticated == true
                    ? "u:" + ctx.User.FindFirst("sub")?.Value
                    : "ip:" + ctx.Connection.RemoteIpAddress;

                return RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = permitsPerMinute,
                    TokensPerPeriod = permitsPerMinute,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
        });

        return services;
    }
}
