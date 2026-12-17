using System.Text;
using MarketIntel.Domain;
using MarketIntel.Ingestion.Sources;

namespace MarketIntel.Ingestion.Tests;

public class AlpacaMessageParserTests
{
    private readonly AlpacaMessageParser _parser = new(new HashSet<string>(["W", "Z"], StringComparer.Ordinal));

    private (List<Tick> Ticks, List<AlpacaControl> Controls) Parse(string json)
    {
        var ticks = new List<Tick>();
        var controls = new List<AlpacaControl>();
        _parser.Parse(Encoding.UTF8.GetBytes(json), ticks, controls);
        return (ticks, controls);
    }

    [Fact]
    public void Parses_a_trade_frame()
    {
        var (ticks, _) = Parse("""
            [{"T":"t","S":"AAPL","i":96921,"x":"V","p":126.55,"s":1,"t":"2021-02-22T15:51:44.208Z","c":["@","I"],"z":"C"}]
            """);

        var t = Assert.Single(ticks);
        Assert.Equal("AAPL", t.Symbol.Value);
        Assert.Equal(126.55m, t.Price);
        Assert.Equal(1, t.Size);
        Assert.Equal(96921, t.TradeId);
        Assert.Equal(new DateTimeOffset(2021, 2, 22, 15, 51, 44, 208, TimeSpan.Zero), t.Timestamp);
    }

    [Fact]
    public void Handles_nanosecond_timestamps_that_dotnet_cannot_parse_natively()
    {
        Assert.True(AlpacaMessageParser.TryParseTimestamp("2021-02-22T15:51:44.208123456Z", out var ts));
        Assert.Equal(new DateTimeOffset(2021, 2, 22, 15, 51, 44, TimeSpan.Zero).AddTicks(2_081_234), ts);
    }

    [Fact]
    public void Skips_trades_with_excluded_sale_conditions()
    {
        var (ticks, _) = Parse("""
            [{"T":"t","S":"AAPL","p":1,"s":1,"t":"2021-02-22T15:51:44Z","c":["W"]},
             {"T":"t","S":"AAPL","p":2,"s":1,"t":"2021-02-22T15:51:44Z","c":["@"]}]
            """);
        Assert.Equal(2m, Assert.Single(ticks).Price);
    }

    [Fact]
    public void Surfaces_control_messages_including_error_codes()
    {
        var (_, controls) = Parse("""[{"T":"success","msg":"authenticated"},{"T":"error","code":402,"msg":"auth failed"}]""");
        Assert.Equal(new AlpacaControl("success", "authenticated", null), controls[0]);
        Assert.Equal(new AlpacaControl("error", "auth failed", 402), controls[1]);
    }

    [Theory]
    [InlineData("""[{"T":"t","S":"bad sym","p":1,"s":1,"t":"2021-02-22T15:51:44Z"}]""")]
    [InlineData("""[{"T":"t","S":"AAPL","p":-1,"s":1,"t":"2021-02-22T15:51:44Z"}]""")]
    [InlineData("""[{"T":"t","S":"AAPL","p":"1","s":1,"t":"2021-02-22T15:51:44Z"}]""")]
    [InlineData("""[{"T":"t","S":"AAPL","p":1,"s":1,"t":"yesterday"}]""")]
    [InlineData("""[{"T":"t","S":"AAPL","p":1,"s":1}]""")]
    [InlineData("""{"T":"t"}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("""[{"T":"t","S":123,"p":1,"s":1,"t":"2021-02-22T15:51:44Z","c":[1,null]}]""")]
    [InlineData("""[{"T":42}]""")]
    public void Ignores_malformed_vendor_messages_without_throwing(string json) =>
        Assert.Empty(Parse(json).Ticks);

    [Fact]
    public void Backoff_is_capped_and_jittered()
    {
        for (var attempt = 1; attempt < 40; attempt++)
        {
            var d = AlpacaTickSource.Backoff(attempt, TimeSpan.FromSeconds(30));
            Assert.InRange(d, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        }
    }
}
