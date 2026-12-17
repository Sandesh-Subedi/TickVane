using MarketIntel.Domain;

namespace MarketIntel.TestKit;

/// <summary>Terse builders so test intent stays readable.</summary>
public static class Ticks
{
    public static readonly DateTimeOffset T0 = new(2026, 1, 2, 15, 30, 0, TimeSpan.Zero);

    public static Tick At(string symbol, double secondsFromT0, decimal price, long size = 100, long tradeId = 0) =>
        new(Symbol.Parse(symbol), price, size, T0.AddSeconds(secondsFromT0), tradeId, "X");
}
