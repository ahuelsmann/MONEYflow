using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MONEYflow.Domain;
using MONEYflow.Host;
using MONEYflow.Ingestion;
using Nucleora.Configuration;

namespace MONEYflow.Integration.Tests;

public sealed class HostTests
{
    [Fact]
    public async Task HealthIsAvailableWithPlaceholderCredentialsAndNativeOffline()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "",
                ["MONEYflow:ConfigPath"] = UniverseAndXTests.UniversePath,
                ["MONEYflow:NativeSocketPath"] = Path.Combine(Path.GetTempPath(), $"sx-{Guid.NewGuid():N}.sock"),
                ["MONEYflow:SettingsPath"] = Path.Combine(Path.GetTempPath(), $"sx-settings-{Guid.NewGuid():N}.json"),
                ["Alpaca:ApiKey"] = "PK_YOUR_PAPER_KEY",
                ["Alpaca:SecretKey"] = "YOUR_PAPER_SECRET",
                ["ALPACA_API_KEY"] = "PK_YOUR_PAPER_KEY",
                ["ALPACA_SECRET_KEY"] = "YOUR_PAPER_SECRET",
                ["ALPACA_TRADING_ENABLED"] = "false",
                ["TRADING_ENABLED"] = "false",
                ["X:BearerToken"] = "",
                ["Finnhub:ApiKey"] = "placeholder",
                ["Sec:UserAgent"] = "disabled"
            })));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", payload.RootElement.GetProperty("status").GetString());
        Assert.Equal("0.5.0", payload.RootElement.GetProperty("version").GetString());
        Assert.Equal("unavailable", payload.RootElement.GetProperty("native").GetString());
        Assert.Equal(4, payload.RootElement.GetProperty("phase").GetInt32());
        Assert.Equal("UNAVAILABLE", payload.RootElement.GetProperty("tradingState").GetString());
        Assert.False(payload.RootElement.GetProperty("paperSwitchArmed").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("paperExecutionConfigured").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("tradingEnabled").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("orderExecutionEnabled").GetBoolean());

        using var overviewResponse = await client.GetAsync("/api/overview");
        Assert.Equal(HttpStatusCode.OK, overviewResponse.StatusCode);
        using var overviewPayload = JsonDocument.Parse(await overviewResponse.Content.ReadAsStringAsync());
        Assert.Equal("0.5.0", overviewPayload.RootElement.GetProperty("version").GetString());

        var workers = factory.Services.GetServices<IHostedService>().OfType<BackgroundService>().ToArray();
        await Assert.Single(workers.OfType<AlpacaNewsCollector>()).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.Single(workers.OfType<XIngestionWorker>()).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.Single(workers.OfType<SecEdgarCollector>()).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.Single(workers.OfType<ScheduledEventsSyncWorker>()).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.Single(workers.OfType<AlpacaQuotesCollector>()).ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("0.5.0", "0.5.0")]
    [InlineData("v0.5.0", "0.5.0")]
    [InlineData("0.5.0+42c9af79dcaf3895", "0.5.0+42c9af7")]
    [InlineData("  ", "0.5.0")]
    public void ResolveHostVersionFormatsCleanVersionStrings(string raw, string expected)
    {
        Assert.Equal(expected, TelemetryEndpoints.ResolveHostVersion(raw));
    }

    [Fact]
    public async Task HostWiresTypedMoneyFlowSettingsStoreWithFailSafePaperDefaults()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mf-host-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var settingsPath = Path.Combine(tempRoot, "settings.json");
            await File.WriteAllTextAsync(settingsPath, "{ corrupt json");

            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
                host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = "",
                    ["MONEYflow:ConfigPath"] = UniverseAndXTests.UniversePath,
                    ["MONEYflow:NativeSocketPath"] = Path.Combine(tempRoot, "native.sock"),
                    ["MONEYflow:SettingsPath"] = settingsPath,
                    ["Sec:UserAgent"] = "disabled"
                })));

            using var client = factory.CreateClient();
            using var response = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var store = factory.Services.GetRequiredService<ISettingsStore<MoneyFlowSettings>>();
            Assert.IsType<JsonFileSettingsStore<MoneyFlowSettings>>(store);
            Assert.NotNull(factory.Services.GetRequiredService<ISettingsNormalizer<MoneyFlowSettings>>());
            Assert.NotNull(factory.Services.GetRequiredService<ISettingsValidator<MoneyFlowSettings>>());
            Assert.Equal(settingsPath, factory.Services.GetRequiredService<ISettingsPathResolver>().ResolveFilePath());

            Assert.Equal(TradingMode.Paper, store.Current.TradingMode);
            Assert.True(store.Current.IsPaperTrading);
            Assert.Single(Directory.GetFiles(tempRoot, "settings.json.corrupt.*.bak"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HostAllowsReplacingSettingsStoreWithInMemorySettingsStoreForTests()
    {
        using var inMemoryStore = new InMemorySettingsStore<MoneyFlowSettings>(
            MoneyFlowSettings.CreateDefault,
            new MoneyFlowSettingsNormalizer(),
            new MoneyFlowSettingsValidator());
        await inMemoryStore.UpdateAsync(s => s with { TelemetryIntervalSeconds = 17 });

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "",
                ["MONEYflow:ConfigPath"] = UniverseAndXTests.UniversePath,
                ["MONEYflow:NativeSocketPath"] = Path.Combine(Path.GetTempPath(), $"sx-{Guid.NewGuid():N}.sock"),
                ["MONEYflow:SettingsPath"] = Path.Combine(Path.GetTempPath(), $"sx-settings-{Guid.NewGuid():N}.json"),
                ["Sec:UserAgent"] = "disabled"
            }));
            host.ConfigureServices(services =>
            {
                services.AddSingleton<ISettingsStore<MoneyFlowSettings>>(inMemoryStore);
            });
        });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var resolved = factory.Services.GetRequiredService<ISettingsStore<MoneyFlowSettings>>();
        Assert.Same(inMemoryStore, resolved);
        Assert.Equal(TradingMode.Paper, resolved.Current.TradingMode);
        Assert.Equal(17, resolved.Current.TelemetryIntervalSeconds);
    }
}
