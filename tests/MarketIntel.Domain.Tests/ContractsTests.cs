using System.Text;
using MarketIntel.Contracts;
using MarketIntel.TestKit;

namespace MarketIntel.Domain.Tests;

public class ContractsTests
{
    [Fact]
    public void Trade_round_trips_without_losing_decimal_precision()
    {
        var tick = Ticks.At("AAPL", 1.25, 187.123456m, 42, 99);
        var bytes = WireSerializer.Serialize(TradeMessage.From(tick));
        var back = WireSerializer.DeserializeTrade(bytes);

        Assert.NotNull(back);
        Assert.True(back!.TryToTick(out var parsed));
        Assert.Equal(tick, parsed);
    }

    [Fact]
    public void Wire_format_uses_compact_property_names()
    {
        var json = Encoding.UTF8.GetString(WireSerializer.Serialize(TradeMessage.From(Ticks.At("AAPL", 0, 1m))));
        Assert.Contains("\"s\":\"AAPL\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Symbol", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_symbol_on_the_wire_is_rejected()
    {
        var msg = new TradeMessage("bad symbol!", 1m, 1, Ticks.T0, 1, "X");
        Assert.False(msg.TryToTick(out _));
    }
}
