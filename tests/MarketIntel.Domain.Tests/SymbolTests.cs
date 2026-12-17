using MarketIntel.Domain;

namespace MarketIntel.Domain.Tests;

public class SymbolTests
{
    [Theory]
    [InlineData("AAPL", "AAPL")]
    [InlineData(" msft ", "MSFT")]
    [InlineData("BRK.B", "BRK.B")]
    [InlineData("BTC/USD", "BTC/USD")]
    public void Parses_and_normalizes_valid_symbols(string raw, string expected) =>
        Assert.Equal(expected, Symbol.Parse(raw).Value);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1ABC")]
    [InlineData("AAPL;DROP TABLE")]
    [InlineData("<script>")]
    [InlineData("ABCDEFGHIJKLMNOP")]
    [InlineData("AA PL")]
    public void Rejects_invalid_or_hostile_input(string? raw)
    {
        Assert.False(Symbol.TryParse(raw, out _));
        Assert.Throws<ArgumentException>(() => Symbol.Parse(raw));
    }
}
