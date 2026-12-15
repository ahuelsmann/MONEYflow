using System.Text.Json;
using System.Text.Json.Serialization;

namespace MONEYflow.Domain;

/// <summary>Execution mode for MONEYflow. Defaults fail-safe to <see cref="Paper"/>.</summary>
[JsonConverter(typeof(TradingModeJsonConverter))]
public enum TradingMode
{
    /// <summary>Simulated paper trading mode (fail-safe default).</summary>
    Paper = 0,

    /// <summary>Live broker trading mode (must be explicitly configured and validated).</summary>
    Live = 1
}

/// <summary>
/// Strict JSON converter for <see cref="TradingMode"/> that rejects numeric values and unknown strings
/// so corrupt or tampered settings trigger fail-closed fallback.
/// </summary>
public sealed class TradingModeJsonConverter : JsonConverter<TradingMode>
{
    public override TradingMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("TradingMode must be serialized as a string ('Paper' or 'Live').");
        }

        var raw = reader.GetString()?.Trim();
        if (string.Equals(raw, nameof(TradingMode.Paper), StringComparison.OrdinalIgnoreCase))
        {
            return TradingMode.Paper;
        }

        if (string.Equals(raw, nameof(TradingMode.Live), StringComparison.OrdinalIgnoreCase))
        {
            return TradingMode.Live;
        }

        throw new JsonException($"Unknown TradingMode value '{raw}'.");
    }

    public override void Write(Utf8JsonWriter writer, TradingMode value, JsonSerializerOptions options)
    {
        if (!Enum.IsDefined(value))
        {
            throw new JsonException($"Cannot serialize undefined TradingMode value '{value}'.");
        }

        writer.WriteStringValue(value.ToString());
    }
}

/// <summary>Typed non-secret application settings root persisted via <c>Nucleora.Configuration</c>.</summary>
public sealed record MoneyFlowSettings
{
    /// <summary>Default telemetry polling/refresh interval in seconds.</summary>
    public const int DefaultTelemetryIntervalSeconds = 5;

    /// <summary>Settings schema version for forward compatibility.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Execution mode. Always defaults fail-safe to <see cref="TradingMode.Paper"/>.</summary>
    public TradingMode TradingMode { get; init; } = TradingMode.Paper;

    /// <summary>Hard risk bounds enforced alongside <c>MONEYflow.Risk</c> policy defaults.</summary>
    public RiskLimitsSettings RiskLimits { get; init; } = new();

    /// <summary>Host HTTP endpoint and native UDS socket settings.</summary>
    public HostEndpointSettings HostEndpoint { get; init; } = new();

    /// <summary>Decision-Swarm non-secret LLM provider, model, and timeout settings (API keys stay in env vars).</summary>
    public LlmSettings Llm { get; init; } = new();

    /// <summary>Interval in seconds for runtime telemetry sampling/publication.</summary>
    public int TelemetryIntervalSeconds { get; init; } = DefaultTelemetryIntervalSeconds;

    /// <summary>True when operating in fail-safe paper mode.</summary>
    [JsonIgnore]
    public bool IsPaperTrading => TradingMode == TradingMode.Paper;

    /// <summary>Creates a fresh default <see cref="MoneyFlowSettings"/> instance with <see cref="TradingMode.Paper"/>.</summary>
    public static MoneyFlowSettings CreateDefault() => new();
}

/// <summary>Typed deterministic risk limit settings (positive magnitudes; negative values are rejected fail-closed).</summary>
public sealed record RiskLimitsSettings
{
    public int MaxOpenPositions { get; init; } = 5;
    public decimal MaxDailyLossPct { get; init; } = 0.02m;
    public decimal MaxPositionEquityPct { get; init; } = 0.05m;
    public decimal MaxSectorExposurePct { get; init; } = 0.25m;
    public decimal MinOrderNotionalUsd { get; init; } = 100m;
    public int CooldownMinutes { get; init; } = 60;
    public double MinConfidence { get; init; } = 0.70;
    public bool AllowShorting { get; init; }
}

/// <summary>Typed host HTTP listener and native Unix-domain socket endpoint settings.</summary>
public sealed record HostEndpointSettings
{
    public const string DefaultScheme = "http";
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 8080;
    public const string DefaultNativeSocketPath = "/run/moneyflow/native.sock";

    public string Scheme { get; init; } = DefaultScheme;
    public string Host { get; init; } = DefaultHost;
    public int Port { get; init; } = DefaultPort;
    public string NativeSocketPath { get; init; } = DefaultNativeSocketPath;

    /// <summary>Validates that <paramref name="scheme"/> is <c>http</c> or <c>https</c>.</summary>
    public static bool IsAllowedScheme(string? scheme) =>
        string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase);

    /// <summary>Validates that <paramref name="host"/> is a valid IPv4/IPv6 literal or RFC 1123 DNS host name.</summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) ||
            host.IndexOfAny(['%', '/', '\\', '?', '#', '@']) >= 0 ||
            host.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        var hostType = Uri.CheckHostName(host);
        if (hostType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return true;
        }

        if (hostType != UriHostNameType.Dns)
        {
            return false;
        }

        var trimmed = host.EndsWith('.') ? host[..^1] : host;
        if (trimmed.Length is 0 or > 253)
        {
            return false;
        }

        var labels = trimmed.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63 ||
                !char.IsAsciiLetterOrDigit(label[0]) ||
                !char.IsAsciiLetterOrDigit(label[^1]) ||
                label.Any(static c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            {
                return false;
            }
        }

        // RFC 1123 §2.1 / RFC 3696 §2: rightmost label cannot be all-numeric (rejects invalid IPv4 like 300.0.0.1).
        return labels[^1].Any(char.IsAsciiLetter);
    }

    /// <summary>Attempts to build the HTTP(S) listen URI from <see cref="Scheme"/>, <see cref="Host"/>, and <see cref="Port"/>.</summary>
    public bool TryBuildListenUri(out Uri? uri)
    {
        if (!IsAllowedScheme(Scheme) ||
            !IsValidHost(Host) ||
            Port is < 1 or > 65535)
        {
            uri = null;
            return false;
        }

        var formattedHost = Host.Contains(':', StringComparison.Ordinal) && !Host.StartsWith('[')
            ? $"[{Host}]"
            : Host;
        return Uri.TryCreate($"{Scheme}://{formattedHost}:{Port}", UriKind.Absolute, out uri) &&
               uri.Port == Port &&
               string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal) &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               string.IsNullOrEmpty(uri.Query) &&
               string.IsNullOrEmpty(uri.Fragment);
    }

    /// <summary>Builds the HTTP(S) listen URI from <see cref="Scheme"/>, <see cref="Host"/>, and <see cref="Port"/>.</summary>
    public Uri BuildListenUri() =>
        TryBuildListenUri(out var uri) && uri is not null
            ? uri
            : throw new UriFormatException($"Invalid HostEndpoint '{Scheme}://{Host}:{Port}'.");
}

/// <summary>
/// Non-secret Decision-Swarm LLM configuration. Secrets (<c>LLM_FAST_API_KEY</c>, <c>LLM_JUDGE_API_KEY</c>)
/// remain exclusively in environment variables.
/// </summary>
public sealed record LlmSettings
{
    public const string OpenAiCompatibleProvider = "openai_compatible";
    public const string AnthropicProvider = "anthropic";

    public string FastProvider { get; init; } = OpenAiCompatibleProvider;
    public string FastModel { get; init; } = "gpt-4o-mini";
    public string? FastBaseUrl { get; init; }
    public int FastTimeoutSeconds { get; init; } = 8;

    public string JudgeProvider { get; init; } = AnthropicProvider;
    public string JudgeModel { get; init; } = "claude-sonnet-4-5";
    public string? JudgeBaseUrl { get; init; }
    public int JudgeTimeoutSeconds { get; init; } = 20;
}
