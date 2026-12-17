using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace MarketIntel.Domain;

/// <summary>
/// A validated, normalized ticker symbol. Constructing one is the single trust boundary for
/// symbols coming from users, vendors or the wire — everything downstream can assume it is safe
/// to use as a Kafka key, SignalR group name or SQL parameter.
/// </summary>
public readonly partial record struct Symbol
{
    public const int MaxLength = 15;

    public string Value { get; }

    private Symbol(string value) => Value = value;

    /// <summary>Parses and normalizes (upper-cases) a symbol, throwing on invalid input.</summary>
    public static Symbol Parse(string? raw) =>
        TryParse(raw, out var symbol)
            ? symbol
            : throw new ArgumentException($"Invalid symbol '{Truncate(raw)}'.", nameof(raw));

    /// <summary>Parses without throwing. Accepts letters, digits, '.', '-' and '/' (e.g. BRK.B, BTC/USD).</summary>
    public static bool TryParse([NotNullWhen(true)] string? raw, out Symbol symbol)
    {
        symbol = default;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxLength)
        {
            return false;
        }

        var normalized = raw.Trim().ToUpperInvariant();
        if (!SymbolPattern().IsMatch(normalized))
        {
            return false;
        }

        symbol = new Symbol(normalized);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;

    private static string Truncate(string? s) => s is null ? "<null>" : s.Length <= 20 ? s : s[..20] + "…";

    [GeneratedRegex("^[A-Z][A-Z0-9./-]{0,14}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 50)]
    private static partial Regex SymbolPattern();
}
