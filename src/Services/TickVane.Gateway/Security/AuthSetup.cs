using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TickVane.Gateway.Security;

public enum AuthMode
{
    /// <summary>Any standards-compliant OIDC provider (Cognito, Auth0, Entra ID, Okta, Keycloak).</summary>
    Oidc,
    /// <summary>Local development only: HMAC-signed tokens minted by /dev/token. Refused in Production.</summary>
    DevSymmetric,
}

public sealed class AuthOptions
{
    public const string Section = "Auth";

    public AuthMode Mode { get; set; } = AuthMode.Oidc;
    public string? Authority { get; set; }
    public string Audience { get; set; } = "tickvane-api";
    /// <summary>
    /// Scope the access token must carry. Cognito prefixes custom scopes with the resource server id,
    /// e.g. "tickvane-api/market-data.read". Empty = no scope check (audience + signature still enforced),
    /// used with Keycloak where API access is granted through the audience mapper instead.
    /// </summary>
    public string RequiredScope { get; set; } = Policies.Scope;

    /// <summary>
    /// Cognito access tokens carry no "aud"; they carry "client_id". When set, audience validation is
    /// replaced by checking client_id (or aud) against this allow-list.
    /// </summary>
    public string[] ValidClientIds { get; set; } = [];

    public string? DevSigningKey { get; set; }
    public string DevIssuer { get; set; } = "tickvane-dev";
}

public static class Policies
{
    public const string MarketDataRead = "market-data:read";
    public const string Scope = "market-data.read";
}

public static class AuthSetup
{
    public static IServiceCollection AddPlatformAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var options = config.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();

        if (options.Mode == AuthMode.DevSymmetric && !env.IsDevelopment())
        {
            // Guardrail: a misconfigured prod deploy must fail closed, not run with a shared secret.
            throw new InvalidOperationException("Auth:Mode=DevSymmetric is only permitted in the Development environment.");
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    ValidAudience = options.Audience,
                    NameClaimType = "sub",
                };

                if (options.Mode == AuthMode.Oidc)
                {
                    if (string.IsNullOrWhiteSpace(options.Authority))
                    {
                        throw new InvalidOperationException("Auth:Authority is required when Auth:Mode=Oidc.");
                    }

                    jwt.Authority = options.Authority; // keys come from the provider's JWKS, rotated automatically
                    jwt.RequireHttpsMetadata = !env.IsDevelopment();
                }
                else
                {
                    if (string.IsNullOrEmpty(options.DevSigningKey) || options.DevSigningKey.Length < 32)
                    {
                        throw new InvalidOperationException("Auth:DevSigningKey must be at least 32 characters.");
                    }

                    jwt.TokenValidationParameters.ValidIssuer = options.DevIssuer;
                    jwt.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.DevSigningKey));
                }

                // Browsers can't set headers on WebSocket upgrades, so SignalR sends the token as a query
                // parameter. Accept it ONLY on the hub path. (Ensure your proxy does not log query strings.)
                if (options.ValidClientIds.Length > 0)
                {
                    jwt.TokenValidationParameters.ValidateAudience = false;
                }

                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ctx =>
                    {
                        if (options.ValidClientIds.Length > 0)
                        {
                            var client = ctx.Principal?.FindFirst("client_id")?.Value ?? ctx.Principal?.FindFirst("aud")?.Value;
                            if (client is null || !options.ValidClientIds.Contains(client, StringComparer.Ordinal))
                            {
                                ctx.Fail("Token was not issued to an allowed client.");
                            }
                        }

                        return Task.CompletedTask;
                    },
                    OnMessageReceived = ctx =>
                    {
                        var token = ctx.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        {
                            ctx.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.MarketDataRead, p => p
                .RequireAuthenticatedUser()
                .RequireAssertion(ctx => string.IsNullOrEmpty(options.RequiredScope) || HasScope(ctx.User, options.RequiredScope)))
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().Build()); // secure by default: endpoints must opt OUT of auth

        services.AddSingleton(options);
        return services;
    }

    /// <summary>Supports both space-delimited "scope" (OAuth2) and array "scp"/"cognito:groups"-style claims.</summary>
    internal static bool HasScope(ClaimsPrincipal user, string scope) =>
        user.FindAll("scope").Concat(user.FindAll("scp"))
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);

    /// <summary>Development-only token minting so the dashboard works locally without an IdP.</summary>
    public static void MapDevTokenEndpoint(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<AuthOptions>();
        if (!app.Environment.IsDevelopment() || options.Mode != AuthMode.DevSymmetric)
        {
            return;
        }

        app.MapPost("/dev/token", () =>
        {
            var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.DevSigningKey!)), SecurityAlgorithms.HmacSha256);
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = options.DevIssuer,
                Audience = options.Audience,
                Claims = new Dictionary<string, object> { ["sub"] = "dev-user", ["scope"] = Policies.Scope },
                Expires = DateTime.UtcNow.AddHours(1),
                SigningCredentials = creds,
            });
            return Results.Ok(new { access_token = token, expires_in = 3600 });
        }).AllowAnonymous().ExcludeFromDescription();
    }
}
