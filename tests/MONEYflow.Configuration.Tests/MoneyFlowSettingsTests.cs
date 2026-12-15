using System.Text.Json;
using MONEYflow.Domain;
using Nucleora.Configuration;

namespace MONEYflow.Configuration.Tests;

public sealed class MoneyFlowSettingsTests
{
    private readonly MoneyFlowSettingsNormalizer _normalizer = new();
    private readonly MoneyFlowSettingsValidator _validator = new();

    [Fact]
    public void Defaults_AreFailSafePaperModeAndValid()
    {
        var defaults = MoneyFlowSettings.CreateDefault();

        Assert.Equal(TradingMode.Paper, defaults.TradingMode);
        Assert.NotEqual(TradingMode.Live, defaults.TradingMode);
        Assert.True(defaults.IsPaperTrading);
        Assert.Equal(1, defaults.SchemaVersion);
        Assert.Equal(5, defaults.TelemetryIntervalSeconds);

        Assert.Equal(5, defaults.RiskLimits.MaxOpenPositions);
        Assert.Equal(0.02m, defaults.RiskLimits.MaxDailyLossPct);
        Assert.Equal(0.05m, defaults.RiskLimits.MaxPositionEquityPct);
        Assert.Equal(0.25m, defaults.RiskLimits.MaxSectorExposurePct);
        Assert.Equal(100m, defaults.RiskLimits.MinOrderNotionalUsd);
        Assert.Equal(60, defaults.RiskLimits.CooldownMinutes);
        Assert.Equal(0.70, defaults.RiskLimits.MinConfidence);
        Assert.False(defaults.RiskLimits.AllowShorting);

        Assert.Equal("http", defaults.HostEndpoint.Scheme);
        Assert.Equal("127.0.0.1", defaults.HostEndpoint.Host);
        Assert.Equal(8080, defaults.HostEndpoint.Port);
        Assert.Equal("/run/moneyflow/native.sock", defaults.HostEndpoint.NativeSocketPath);
        Assert.Equal(new Uri("http://127.0.0.1:8080/"), defaults.HostEndpoint.BuildListenUri());

        Assert.Equal(LlmSettings.OpenAiCompatibleProvider, defaults.Llm.FastProvider);
        Assert.Equal("gpt-4o-mini", defaults.Llm.FastModel);
        Assert.Null(defaults.Llm.FastBaseUrl);
        Assert.Equal(8, defaults.Llm.FastTimeoutSeconds);
        Assert.Equal(LlmSettings.AnthropicProvider, defaults.Llm.JudgeProvider);
        Assert.Equal("claude-sonnet-4-5", defaults.Llm.JudgeModel);
        Assert.Null(defaults.Llm.JudgeBaseUrl);
        Assert.Equal(20, defaults.Llm.JudgeTimeoutSeconds);

        var validation = _validator.Validate(_normalizer.Normalize(defaults));
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Errors);
    }

    [Fact]
    public void Normalizer_TrimsStringsNormalizesCasingAndCollapsesBlankOptionalUrls()
    {
        var dirty = new MoneyFlowSettings
        {
            HostEndpoint = new HostEndpointSettings
            {
                Scheme = "  HTTPS ",
                Host = "  localhost  ",
                Port = 8443,
                NativeSocketPath = "  /tmp/mf.sock  "
            },
            Llm = new LlmSettings
            {
                FastProvider = "  OpenAI_Compatible ",
                FastModel = "  gpt-4o-mini  ",
                FastBaseUrl = "   ",
                JudgeProvider = "  ANTHROPIC ",
                JudgeModel = "  claude-sonnet-4-5  ",
                JudgeBaseUrl = "  https://api.anthropic.com/v1  "
            }
        };

        var normalized = _normalizer.Normalize(dirty);

        Assert.Equal("https", normalized.HostEndpoint.Scheme);
        Assert.Equal("localhost", normalized.HostEndpoint.Host);
        Assert.Equal("/tmp/mf.sock", normalized.HostEndpoint.NativeSocketPath);
        Assert.Equal("openai_compatible", normalized.Llm.FastProvider);
        Assert.Equal("gpt-4o-mini", normalized.Llm.FastModel);
        Assert.Null(normalized.Llm.FastBaseUrl);
        Assert.Equal("anthropic", normalized.Llm.JudgeProvider);
        Assert.Equal("claude-sonnet-4-5", normalized.Llm.JudgeModel);
        Assert.Equal("https://api.anthropic.com/v1", normalized.Llm.JudgeBaseUrl);
        Assert.True(_validator.Validate(normalized).IsValid);
    }

    [Fact]
    public void Normalizer_PreservesInvalidValuesAndNullSectionsForFailClosedValidation()
    {
        var withNullSections = new MoneyFlowSettings
        {
            TradingMode = (TradingMode)42,
            RiskLimits = null!,
            HostEndpoint = null!,
            Llm = null!,
            TelemetryIntervalSeconds = -5
        };

        var normalized = _normalizer.Normalize(withNullSections);
        var result = _validator.Validate(normalized);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.TradingMode));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.TelemetryIntervalSeconds));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.RiskLimits));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.HostEndpoint));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.Llm));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validator_RejectsInvalidMaxOpenPositions(int maxOpenPositions)
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            RiskLimits = new RiskLimitsSettings { MaxOpenPositions = maxOpenPositions }
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxOpenPositions");
    }

    [Fact]
    public void Validator_RejectsNegativeAndOutOfRangeRiskLimits()
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            RiskLimits = new RiskLimitsSettings
            {
                MaxOpenPositions = -2,
                MaxDailyLossPct = -0.05m,
                MaxPositionEquityPct = -0.10m,
                MaxSectorExposurePct = -0.25m,
                MinOrderNotionalUsd = -10m,
                CooldownMinutes = -1,
                MinConfidence = -0.1
            }
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxOpenPositions");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxDailyLossPct");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxPositionEquityPct");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxSectorExposurePct");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MinOrderNotionalUsd");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.CooldownMinutes");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MinConfidence");
    }

    [Fact]
    public void Validator_RejectsPositionLimitExceedingSectorLimitAndNonFiniteConfidence()
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            RiskLimits = new RiskLimitsSettings
            {
                MaxPositionEquityPct = 0.40m,
                MaxSectorExposurePct = 0.25m,
                MinConfidence = double.NaN
            }
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MaxPositionEquityPct");
        Assert.Contains(result.Errors, e => e.PropertyName == "RiskLimits.MinConfidence");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-8080)]
    [InlineData(65536)]
    public void Validator_RejectsInvalidPorts(int port)
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            HostEndpoint = new HostEndpointSettings { Port = port }
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "HostEndpoint.Port");
    }

    [Theory]
    [InlineData("ftp", "127.0.0.1", "/run/moneyflow/native.sock", "HostEndpoint.Scheme")]
    [InlineData("http", "", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "invalid host name", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "[fe80::1%a@b]", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "[fe80::1%]", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "[fe80::1%a b]", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "[fe80::1/64]", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "[::1]junk", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "local\u00a0host", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "bad-.example", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "bad_host", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "300.0.0.1", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "999.999.999.999", "/run/moneyflow/native.sock", "HostEndpoint.Host")]
    [InlineData("http", "127.0.0.1", "", "HostEndpoint.NativeSocketPath")]
    [InlineData("http", "127.0.0.1", "/tmp/\0bad.sock", "HostEndpoint.NativeSocketPath")]
    public void Validator_RejectsInvalidHostEndpointFields(
        string scheme,
        string host,
        string socketPath,
        string expectedProperty)
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            HostEndpoint = new HostEndpointSettings
            {
                Scheme = scheme,
                Host = host,
                Port = 8080,
                NativeSocketPath = socketPath
            }
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == expectedProperty);
        if (expectedProperty != "HostEndpoint.NativeSocketPath")
        {
            Assert.False(settings.HostEndpoint.TryBuildListenUri(out _));
        }
    }

    [Theory]
    [InlineData("::1", "http://[::1]:8080/")]
    [InlineData("[::1]", "http://[::1]:8080/")]
    [InlineData("127.0.0.1", "http://127.0.0.1:8080/")]
    public void HostEndpoint_TryBuildListenUri_FormatsValidIpv4AndIpv6Hosts(string host, string expectedUri)
    {
        var endpoint = new HostEndpointSettings { Host = host };

        Assert.True(endpoint.TryBuildListenUri(out var uri));
        Assert.Equal(new Uri(expectedUri), uri);
    }

    [Fact]
    public void Validator_RejectsUnknownTradingModeAndInvalidTelemetryOrSchema()
    {
        var settings = MoneyFlowSettings.CreateDefault() with
        {
            SchemaVersion = 0,
            TradingMode = (TradingMode)999,
            TelemetryIntervalSeconds = 0
        };

        var result = _validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.SchemaVersion));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.TradingMode));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(MoneyFlowSettings.TelemetryIntervalSeconds));
    }

    [Fact]
    public void Validator_RejectsUnsafeOrUnknownLlmSettingsAndAllowsLoopbackHttp()
    {
        var unsafeSettings = MoneyFlowSettings.CreateDefault() with
        {
            Llm = new LlmSettings
            {
                FastProvider = "unknown_vendor",
                FastModel = "",
                FastBaseUrl = "http://remote.example.com/v1",
                FastTimeoutSeconds = 0,
                JudgeProvider = "anthropic",
                JudgeModel = "claude-sonnet-4-5",
                JudgeBaseUrl = "https://user:pass@api.anthropic.com/v1?foo=bar",
                JudgeTimeoutSeconds = 301
            }
        };

        var unsafeResult = _validator.Validate(unsafeSettings);
        Assert.False(unsafeResult.IsValid);
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.FastProvider");
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.FastModel");
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.FastBaseUrl");
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.FastTimeoutSeconds");
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.JudgeBaseUrl");
        Assert.Contains(unsafeResult.Errors, e => e.PropertyName == "Llm.JudgeTimeoutSeconds");

        var loopbackSettings = MoneyFlowSettings.CreateDefault() with
        {
            Llm = new LlmSettings
            {
                FastBaseUrl = "http://127.0.0.1:11434/v1"
            }
        };
        Assert.True(_validator.Validate(loopbackSettings).IsValid);
    }

    [Fact]
    public async Task JsonFileSettingsStore_RoundTripsNormalizedTypedSettings()
    {
        using var tempDir = new TempDirectory();
        var filePath = Path.Combine(tempDir.Path, "moneyflow-settings.json");

        using var writerStore = CreateFileStore(filePath);
        var updated = await writerStore.UpdateAsync(current => current with
        {
            TradingMode = TradingMode.Live,
            TelemetryIntervalSeconds = 12,
            RiskLimits = current.RiskLimits with { MaxOpenPositions = 8, MaxDailyLossPct = 0.03m },
            HostEndpoint = current.HostEndpoint with { Scheme = " HTTPS ", Host = " localhost ", Port = 9090 },
            Llm = current.Llm with { FastBaseUrl = "  http://127.0.0.1:11434/v1  " }
        });

        Assert.Equal(TradingMode.Live, updated.TradingMode);
        Assert.Equal("https", updated.HostEndpoint.Scheme);
        Assert.Equal("localhost", updated.HostEndpoint.Host);
        Assert.Equal(9090, updated.HostEndpoint.Port);
        Assert.Equal("http://127.0.0.1:11434/v1", updated.Llm.FastBaseUrl);

        var rawJson = await File.ReadAllTextAsync(filePath);
        using (var doc = JsonDocument.Parse(rawJson))
        {
            Assert.Equal("Live", doc.RootElement.GetProperty("tradingMode").GetString());
        }

        using var readerStore = CreateFileStore(filePath);
        var loaded = await readerStore.LoadAsync();
        Assert.Equal(updated, loaded);
    }

    [Theory]
    [InlineData("{ not-valid-json")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("""{"tradingMode": "Margin"}""")]
    [InlineData("""{"tradingMode": "1"}""")]
    [InlineData("""{"tradingMode": "Paper, Live"}""")]
    [InlineData("""{"tradingMode": 1}""")]
    [InlineData("""{"riskLimits": {"maxDailyLossPct": -0.25}}""")]
    [InlineData("""{"hostEndpoint": {"port": 70000}}""")]
    public async Task JsonFileSettingsStore_CorruptOrInvalidJson_BacksUpAndFallsBackToPaperDefaults(string jsonContent)
    {
        using var tempDir = new TempDirectory();
        var filePath = Path.Combine(tempDir.Path, "settings.json");
        await File.WriteAllTextAsync(filePath, jsonContent);

        using var store = CreateFileStore(filePath, backupCorruptFiles: true);
        var loaded = await store.LoadAsync();

        Assert.Equal(TradingMode.Paper, loaded.TradingMode);
        Assert.True(loaded.IsPaperTrading);
        Assert.Equal(8080, loaded.HostEndpoint.Port);
        Assert.Equal(5, loaded.TelemetryIntervalSeconds);
        Assert.False(File.Exists(filePath));

        var backups = Directory.GetFiles(tempDir.Path, "settings.json.corrupt.*.bak");
        Assert.Single(backups);
    }

    [Fact]
    public async Task InMemorySettingsStore_SupportsUpdateValidationFailureChangedEventsAndReset()
    {
        using var store = new InMemorySettingsStore<MoneyFlowSettings>(
            MoneyFlowSettings.CreateDefault,
            _normalizer,
            _validator,
            JsonSettingsSerializerOptions.Default);

        List<SettingsChangedEventArgs<MoneyFlowSettings>> events = [];
        store.Changed += (_, args) => events.Add(args);

        Assert.Equal(TradingMode.Paper, store.Current.TradingMode);

        var updated = await store.UpdateAsync(current => current with
        {
            HostEndpoint = current.HostEndpoint with { Host = "  127.0.0.1 ", Port = 8181 },
            TelemetryIntervalSeconds = 15
        });

        Assert.Equal(8181, updated.HostEndpoint.Port);
        Assert.Equal(15, store.Current.TelemetryIntervalSeconds);
        Assert.Single(events);
        Assert.Equal(8080, events[0].Previous.HostEndpoint.Port);
        Assert.Equal(8181, events[0].Current.HostEndpoint.Port);

        var ex = await Assert.ThrowsAsync<SettingsValidationException>(() =>
            store.UpdateAsync(current => current with
            {
                RiskLimits = current.RiskLimits with { MaxDailyLossPct = -0.10m },
                HostEndpoint = current.HostEndpoint with { Port = 0 }
            }));

        Assert.Contains(ex.Errors, e => e.PropertyName == "RiskLimits.MaxDailyLossPct");
        Assert.Contains(ex.Errors, e => e.PropertyName == "HostEndpoint.Port");
        Assert.Equal(8181, store.Current.HostEndpoint.Port);
        Assert.Single(events);

        // Unserializable inputs (undefined enum / non-finite double) also fail closed during snapshot cloning
        // without mutating store.Current or emitting Changed events.
        await Assert.ThrowsAsync<JsonException>(() =>
            store.SaveAsync(MoneyFlowSettings.CreateDefault() with { TradingMode = (TradingMode)999 }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.UpdateAsync(current => current with
            {
                RiskLimits = current.RiskLimits with { MinConfidence = double.NaN }
            }));
        Assert.Equal(8181, store.Current.HostEndpoint.Port);
        Assert.Equal(0.70, store.Current.RiskLimits.MinConfidence);
        Assert.Single(events);

        var reset = await store.ResetToDefaultsAsync();
        Assert.Equal(TradingMode.Paper, reset.TradingMode);
        Assert.Equal(8080, reset.HostEndpoint.Port);
        Assert.Equal(5, reset.TelemetryIntervalSeconds);
        Assert.Equal(2, events.Count);
    }

    private JsonFileSettingsStore<MoneyFlowSettings> CreateFileStore(string filePath, bool backupCorruptFiles = false) =>
        new(
            DefaultSettingsPathResolver.FromFilePath(filePath),
            MoneyFlowSettings.CreateDefault,
            _normalizer,
            _validator,
            new JsonFileSettingsStoreOptions
            {
                BackupCorruptFiles = backupCorruptFiles,
                SerializerOptions = JsonSettingsSerializerOptions.Default
            });

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"moneyflow-cfg-{Guid.NewGuid():N}");

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
