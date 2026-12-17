using System.ComponentModel.DataAnnotations;
using Confluent.Kafka;

namespace MarketIntel.Infrastructure.Kafka;

/// <summary>Bound from the "Kafka" configuration section. Validated at startup (fail fast, not at first message).</summary>
public sealed class KafkaOptions
{
    public const string Section = "Kafka";

    [Required, MinLength(1)]
    public string BootstrapServers { get; set; } = "localhost:9092";

    /// <summary>Plaintext | Ssl | SaslPlaintext | SaslSsl. Production must use Ssl or SaslSsl.</summary>
    public SecurityProtocol SecurityProtocol { get; set; } = SecurityProtocol.Plaintext;

    public SaslMechanism? SaslMechanism { get; set; }

    public string? SaslUsername { get; set; }

    public string? SaslPassword { get; set; }

    /// <summary>Client id prefix; the host name is appended so brokers can attribute traffic per pod.</summary>
    public string ClientId { get; set; } = "marketintel";

    internal T Apply<T>(T config) where T : ClientConfig
    {
        config.BootstrapServers = BootstrapServers;
        config.SecurityProtocol = SecurityProtocol;
        config.ClientId = $"{ClientId}-{Environment.MachineName}";
        if (SaslMechanism is not null)
        {
            config.SaslMechanism = SaslMechanism;
            config.SaslUsername = SaslUsername;
            config.SaslPassword = SaslPassword;
        }

        return config;
    }
}
