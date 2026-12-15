using Microsoft.Extensions.DependencyInjection.Extensions;
using MONEYflow.Domain;
using Nucleora.Configuration;

namespace MONEYflow.Host;

/// <summary>DI registration helpers for typed <see cref="MoneyFlowSettings"/> backed by <c>Nucleora.Configuration</c>.</summary>
public static class MoneyFlowSettingsServiceCollectionExtensions
{
    public const string SettingsPathConfigKey = "MONEYflow:SettingsPath";
    public const string SettingsPathEnvKey = "MONEYFLOW_SETTINGS_PATH";
    public const string ApplicationName = "MONEYflow";

    /// <summary>
    /// Registers <see cref="MoneyFlowSettings"/> normalization, fail-closed validation, path resolution,
    /// <see cref="ISettingsStore{TSettings}"/> (<see cref="JsonFileSettingsStore{TSettings}"/>), and startup loading.
    /// Existing <see cref="IConfiguration"/> bindings remain untouched.
    /// </summary>
    public static IServiceCollection AddMoneyFlowConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<ISettingsNormalizer<MoneyFlowSettings>, MoneyFlowSettingsNormalizer>();
        services.TryAddSingleton<ISettingsValidator<MoneyFlowSettings>, MoneyFlowSettingsValidator>();
        services.TryAddSingleton<ISettingsPathResolver>(_ => ResolveSettingsPath(configuration));

        services.TryAddSingleton<ISettingsStore<MoneyFlowSettings>>(sp => new JsonFileSettingsStore<MoneyFlowSettings>(
            sp.GetRequiredService<ISettingsPathResolver>(),
            MoneyFlowSettings.CreateDefault,
            sp.GetRequiredService<ISettingsNormalizer<MoneyFlowSettings>>(),
            sp.GetRequiredService<ISettingsValidator<MoneyFlowSettings>>(),
            new JsonFileSettingsStoreOptions
            {
                BackupCorruptFiles = true,
                SerializerOptions = JsonSettingsSerializerOptions.Default
            }));

        services.AddHostedService<MoneyFlowSettingsStartupHostedService>();
        return services;
    }

    internal static ISettingsPathResolver ResolveSettingsPath(IConfiguration configuration)
    {
        var configuredPath = configuration[SettingsPathConfigKey];
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            configuredPath = configuration[SettingsPathEnvKey];
        }

        return string.IsNullOrWhiteSpace(configuredPath)
            ? DefaultSettingsPathResolver.ForApplication(ApplicationName, DefaultSettingsPathResolver.DefaultFileName)
            : DefaultSettingsPathResolver.FromFilePath(configuredPath.Trim());
    }
}
