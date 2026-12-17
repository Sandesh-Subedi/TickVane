using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MarketIntel.Gateway.Tests;

/// <summary>
/// Boots the real gateway pipeline in memory. Kafka/DB are not contacted by these requests, so the
/// tests verify the security posture: secure-by-default auth, headers, and the production guardrail.
/// </summary>
public class GatewaySecurityTests : IClassFixture<GatewaySecurityTests.DevFactory>
{
    private readonly DevFactory _factory;

    public GatewaySecurityTests(DevFactory factory) => _factory = factory;

    public sealed class DevFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Auth:Mode", "DevSymmetric");
            builder.UseSetting("Auth:DevSigningKey", new string('k', 48));
            builder.UseSetting("ConnectionStrings:TimescaleReadOnly", "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x");
            builder.UseSetting("Kafka:BootstrapServers", "127.0.0.1:1");
        }
    }

    [Theory]
    [InlineData("/api/v1/symbols")]
    [InlineData("/api/v1/candles/AAPL")]
    public async Task Api_requires_a_token(string path)
    {
        var res = await _factory.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Liveness_is_anonymous_and_hardened()
    {
        var res = await _factory.CreateClient().GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.False(res.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Dev_token_grants_access_to_symbols()
    {
        var client = _factory.CreateClient();
        var tokenRes = await client.PostAsync("/dev/token", null);
        tokenRes.EnsureSuccessStatusCode();
        var token = System.Text.Json.JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync()).RootElement.GetProperty("access_token").GetString();

        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var res = await client.GetAsync("/api/v1/symbols");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public void Production_refuses_dev_auth()
    {
        using var prod = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Auth:Mode", "DevSymmetric");
            b.UseSetting("Auth:DevSigningKey", new string('k', 48));
            b.UseSetting("ConnectionStrings:TimescaleReadOnly", "Host=x");
        });
        var ex = Assert.ThrowsAny<Exception>(() => prod.CreateClient());
        Assert.Contains("DevSymmetric", ex.ToString(), StringComparison.Ordinal);
    }
}
