using Nucleora.Configuration;

namespace MONEYflow.Domain;

/// <summary>
/// Normalizes string formatting in <see cref="MoneyFlowSettings"/> prior to fail-closed validation.
/// Numeric bounds and enum values are intentionally preserved so invalid settings are rejected rather than silently masked.
/// </summary>
public sealed class MoneyFlowSettingsNormalizer : ISettingsNormalizer<MoneyFlowSettings>
{
    public MoneyFlowSettings Normalize(MoneyFlowSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings with
        {
            HostEndpoint = settings.HostEndpoint is null ? null! : NormalizeHostEndpoint(settings.HostEndpoint),
            Llm = settings.Llm is null ? null! : NormalizeLlm(settings.Llm)
        };
    }

    private static HostEndpointSettings NormalizeHostEndpoint(HostEndpointSettings endpoint) =>
        endpoint with
        {
            Scheme = endpoint.Scheme?.Trim().ToLowerInvariant() ?? string.Empty,
            Host = endpoint.Host?.Trim() ?? string.Empty,
            NativeSocketPath = endpoint.NativeSocketPath?.Trim() ?? string.Empty
        };

    private static LlmSettings NormalizeLlm(LlmSettings llm) =>
        llm with
        {
            FastProvider = llm.FastProvider?.Trim().ToLowerInvariant() ?? string.Empty,
            FastModel = llm.FastModel?.Trim() ?? string.Empty,
            FastBaseUrl = NormalizeOptionalUrl(llm.FastBaseUrl),
            JudgeProvider = llm.JudgeProvider?.Trim().ToLowerInvariant() ?? string.Empty,
            JudgeModel = llm.JudgeModel?.Trim() ?? string.Empty,
            JudgeBaseUrl = NormalizeOptionalUrl(llm.JudgeBaseUrl)
        };

    private static string? NormalizeOptionalUrl(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
