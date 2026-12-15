using Nucleora.Configuration;

namespace MONEYflow.Domain;

/// <summary>
/// Fail-closed validator for <see cref="MoneyFlowSettings"/>. Rejects unknown trading modes,
/// negative or out-of-range risk limits, invalid host ports, and unsafe LLM endpoints.
/// </summary>
public sealed class MoneyFlowSettingsValidator : ISettingsValidator<MoneyFlowSettings>
{
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int MaxTelemetryIntervalSeconds = 3600;
    public const int MaxOpenPositionsLimit = 100;
    public const int MaxCooldownMinutes = 1440;
    public const int MaxFastTimeoutSeconds = 120;
    public const int MaxJudgeTimeoutSeconds = 300;

    public SettingsValidationResult Validate(MoneyFlowSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        List<SettingsValidationError> errors = [];

        if (settings.SchemaVersion < 1)
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.SchemaVersion),
                "SchemaVersion must be at least 1."));
        }

        if (!Enum.IsDefined(settings.TradingMode))
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.TradingMode),
                "TradingMode must be a defined value ('Paper' or 'Live')."));
        }

        if (settings.TelemetryIntervalSeconds is <= 0 or > MaxTelemetryIntervalSeconds)
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.TelemetryIntervalSeconds),
                $"TelemetryIntervalSeconds must be between 1 and {MaxTelemetryIntervalSeconds}."));
        }

        ValidateRiskLimits(settings.RiskLimits, errors);
        ValidateHostEndpoint(settings.HostEndpoint, errors);
        ValidateLlm(settings.Llm, errors);

        return errors.Count == 0
            ? SettingsValidationResult.Success()
            : SettingsValidationResult.Failure(errors);
    }

    private static void ValidateRiskLimits(RiskLimitsSettings? limits, List<SettingsValidationError> errors)
    {
        if (limits is null)
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.RiskLimits),
                "RiskLimits must not be null."));
            return;
        }

        if (limits.MaxOpenPositions is <= 0 or > MaxOpenPositionsLimit)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MaxOpenPositions)}",
                $"MaxOpenPositions must be between 1 and {MaxOpenPositionsLimit}."));
        }

        if (limits.MaxDailyLossPct is <= 0m or > 1.0m)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MaxDailyLossPct)}",
                "MaxDailyLossPct must be greater than 0 and at most 1.0."));
        }

        if (limits.MaxPositionEquityPct is <= 0m or > 1.0m)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MaxPositionEquityPct)}",
                "MaxPositionEquityPct must be greater than 0 and at most 1.0."));
        }

        if (limits.MaxSectorExposurePct is <= 0m or > 1.0m)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MaxSectorExposurePct)}",
                "MaxSectorExposurePct must be greater than 0 and at most 1.0."));
        }

        if (limits.MaxPositionEquityPct > 0m &&
            limits.MaxSectorExposurePct > 0m &&
            limits.MaxPositionEquityPct > limits.MaxSectorExposurePct)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MaxPositionEquityPct)}",
                "MaxPositionEquityPct must not exceed MaxSectorExposurePct."));
        }

        if (limits.MinOrderNotionalUsd <= 0m)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MinOrderNotionalUsd)}",
                "MinOrderNotionalUsd must be greater than 0."));
        }

        if (limits.CooldownMinutes is < 0 or > MaxCooldownMinutes)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.CooldownMinutes)}",
                $"CooldownMinutes must be between 0 and {MaxCooldownMinutes}."));
        }

        if (!double.IsFinite(limits.MinConfidence) || limits.MinConfidence is < 0.0 or > 1.0)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.RiskLimits)}.{nameof(RiskLimitsSettings.MinConfidence)}",
                "MinConfidence must be finite and between 0.0 and 1.0."));
        }
    }

    private static void ValidateHostEndpoint(HostEndpointSettings? endpoint, List<SettingsValidationError> errors)
    {
        if (endpoint is null)
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.HostEndpoint),
                "HostEndpoint must not be null."));
            return;
        }

        var schemeValid = HostEndpointSettings.IsAllowedScheme(endpoint.Scheme);
        if (!schemeValid)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.HostEndpoint)}.{nameof(HostEndpointSettings.Scheme)}",
                "Scheme must be 'http' or 'https'."));
        }

        var hostValid = HostEndpointSettings.IsValidHost(endpoint.Host);
        if (!hostValid)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.HostEndpoint)}.{nameof(HostEndpointSettings.Host)}",
                "Host must be a valid DNS host name or IP address."));
        }

        var portValid = endpoint.Port is >= MinPort and <= MaxPort;
        if (!portValid)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.HostEndpoint)}.{nameof(HostEndpointSettings.Port)}",
                $"Port must be between {MinPort} and {MaxPort}."));
        }

        if (schemeValid && hostValid && portValid && !endpoint.TryBuildListenUri(out _))
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.HostEndpoint)}.{nameof(HostEndpointSettings.Host)}",
                "HostEndpoint cannot form a valid HTTP(S) listen URI."));
        }

        if (string.IsNullOrWhiteSpace(endpoint.NativeSocketPath) ||
            endpoint.NativeSocketPath.Contains('\0', StringComparison.Ordinal))
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.HostEndpoint)}.{nameof(HostEndpointSettings.NativeSocketPath)}",
                "NativeSocketPath must be a non-empty path without NUL characters."));
        }
    }

    private static void ValidateLlm(LlmSettings? llm, List<SettingsValidationError> errors)
    {
        if (llm is null)
        {
            errors.Add(new SettingsValidationError(
                nameof(MoneyFlowSettings.Llm),
                "Llm settings must not be null."));
            return;
        }

        ValidateTier(
            "Fast",
            llm.FastProvider,
            llm.FastModel,
            llm.FastBaseUrl,
            llm.FastTimeoutSeconds,
            MaxFastTimeoutSeconds,
            errors);

        ValidateTier(
            "Judge",
            llm.JudgeProvider,
            llm.JudgeModel,
            llm.JudgeBaseUrl,
            llm.JudgeTimeoutSeconds,
            MaxJudgeTimeoutSeconds,
            errors);
    }

    private static void ValidateTier(
        string tierPrefix,
        string? provider,
        string? model,
        string? baseUrl,
        int timeoutSeconds,
        int maxTimeoutSeconds,
        List<SettingsValidationError> errors)
    {
        if (!IsKnownProvider(provider))
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.Llm)}.{tierPrefix}Provider",
                $"{tierPrefix}Provider must be '{LlmSettings.OpenAiCompatibleProvider}' or '{LlmSettings.AnthropicProvider}'."));
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.Llm)}.{tierPrefix}Model",
                $"{tierPrefix}Model must not be empty."));
        }

        if (!IsAllowedOptionalBaseUrl(baseUrl))
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.Llm)}.{tierPrefix}BaseUrl",
                $"{tierPrefix}BaseUrl must be null or an absolute https:// (or loopback http://) URL without userinfo, query, or fragment."));
        }

        if (timeoutSeconds <= 0 || timeoutSeconds > maxTimeoutSeconds)
        {
            errors.Add(new SettingsValidationError(
                $"{nameof(MoneyFlowSettings.Llm)}.{tierPrefix}TimeoutSeconds",
                $"{tierPrefix}TimeoutSeconds must be between 1 and {maxTimeoutSeconds}."));
        }
    }

    private static bool IsKnownProvider(string? provider) =>
        string.Equals(provider, LlmSettings.OpenAiCompatibleProvider, StringComparison.Ordinal) ||
        string.Equals(provider, LlmSettings.AnthropicProvider, StringComparison.Ordinal);

    private static bool IsAllowedOptionalBaseUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return true;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            !uri.IsAbsoluteUri ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback;
    }
}
