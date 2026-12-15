using MONEYflow.Domain;
using Nucleora.Configuration;

namespace MONEYflow.Host;

/// <summary>
/// Loads persisted <see cref="MoneyFlowSettings"/> on host startup so corrupt or missing files
/// settle into validated fail-safe (<see cref="TradingMode.Paper"/>) defaults immediately.
/// </summary>
internal sealed class MoneyFlowSettingsStartupHostedService(
    ISettingsStore<MoneyFlowSettings> settingsStore,
    ILogger<MoneyFlowSettingsStartupHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var loaded = await settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation(
                "Loaded MoneyFlowSettings (TradingMode={TradingMode}, Endpoint={Endpoint}, TelemetryIntervalSeconds={Interval}s).",
                loaded.TradingMode,
                loaded.HostEndpoint.BuildListenUri(),
                loaded.TelemetryIntervalSeconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                ex,
                "Could not read persisted MoneyFlowSettings; retaining fail-safe defaults (TradingMode={TradingMode}).",
                settingsStore.Current.TradingMode);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
