namespace MarketIntel.Gateway.Security;

/// <summary>
/// Conservative headers for a JSON/WebSocket API. The SPA is served separately (CDN) with its own CSP.
/// </summary>
public static class SecurityHeaders
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            h["Cross-Origin-Resource-Policy"] = "same-site";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            h.CacheControl = h.CacheControl.Count == 0 ? "no-store" : h.CacheControl;
            await next();
        });
}
