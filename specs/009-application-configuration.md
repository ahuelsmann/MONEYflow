# Spec 009 — Typed Application Configuration (`Nucleora.Configuration`)

## 1. Overview

`MONEYflow` uses **`Nucleora.Configuration` (`0.1.0`)** as its shared typed JSON settings store foundation for application-level runtime settings (`MoneyFlowSettings`), while keeping:
- Secrets (`ALPACA_API_KEY`, `ALPACA_SECRET_KEY`, `X_BEARER_TOKEN`, `FINNHUB_API_KEY`, `LLM_*_API_KEY`, `POSTGRES_PASSWORD`) strictly in `.env` / environment variables (`AGENTS.md` §3.8).
- `MONEYflow.Risk` strictly pure with zero NuGet/project dependencies and 100 % branch coverage (`AGENTS.md` §3.1).

## 2. Settings Model (`MONEYflow.Domain`)

`MoneyFlowSettings` captures core non-secret runtime settings:

- `SchemaVersion` (`int`, default `1`, `>= 1`)
- `TradingMode` (`TradingMode`, default `TradingMode.Paper` — **never** `Live`)
  - Serialized strictly as `"Paper"` / `"Live"` via `TradingModeJsonConverter`; integer values and unknown mode strings fail deserialization and trigger fail-closed fallback.
- `RiskLimits` (`RiskLimitsSettings`)
  - `MaxOpenPositions` (default `5`, `1..100`)
  - `MaxDailyLossPct` (default `0.02m`, `(0, 1]`)
  - `MaxPositionEquityPct` (default `0.05m`, `(0, 1]`, `<= MaxSectorExposurePct`)
  - `MaxSectorExposurePct` (default `0.25m`, `(0, 1]`)
  - `MinOrderNotionalUsd` (default `100m`, `> 0`)
  - `CooldownMinutes` (default `60`, `0..1440`)
  - `MinConfidence` (default `0.70`, `[0, 1]`, finite)
  - `AllowShorting` (default `false`, Long-Only default)
- `HostEndpoint` (`HostEndpointSettings`)
  - `Scheme` (default `"http"`, `"http"` or `"https"`)
  - `Host` (default `"127.0.0.1"`, valid hostname / IP)
  - `Port` (default `8080`, `1..65535`)
  - `NativeSocketPath` (default `"/run/moneyflow/native.sock"`, non-empty, no NUL bytes)
- `Llm` (`LlmSettings`)
  - `FastProvider` (default `"openai_compatible"`), `FastModel` (default `"gpt-4o-mini"`), `FastBaseUrl` (`null` or `https`/loopback `http`), `FastTimeoutSeconds` (`8`, `1..120`)
  - `JudgeProvider` (default `"anthropic"`), `JudgeModel` (default `"claude-sonnet-4-5"`), `JudgeBaseUrl` (`null` or `https`/loopback `http`), `JudgeTimeoutSeconds` (`20`, `1..300`)
- `TelemetryIntervalSeconds` (`int`, default `5`, `1..3600`)

## 3. Pipeline & Host DI (`MONEYflow.Host`)

- `MoneyFlowSettingsNormalizer : ISettingsNormalizer<MoneyFlowSettings>` trims strings, normalizes scheme/provider casing, and collapses blank optional base URLs to `null` without masking invalid numeric or enum bounds.
- `MoneyFlowSettingsValidator : ISettingsValidator<MoneyFlowSettings>` enforces fail-closed validation across every section:
  - Direct `Validate(...)` calls return `SettingsValidationResult` errors for all invalid domain values (including undefined `TradingMode` values and non-finite `MinConfidence`).
  - Through `ISettingsStore<MoneyFlowSettings>.SaveAsync` / `UpdateAsync`, `Nucleora.Configuration` isolates snapshots via `System.Text.Json` prior to normalization/validation: serializable domain violations throw `SettingsValidationException`, while unserializable values (undefined `TradingMode` via `TradingModeJsonConverter`, non-finite `double` such as `double.NaN`) fail closed during snapshot cloning (`JsonException` / `ArgumentException`) without mutating `Current` or persisted state.
- `AddMoneyFlowConfiguration(IConfiguration)` registers:
  - `ISettingsNormalizer<MoneyFlowSettings>`
  - `ISettingsValidator<MoneyFlowSettings>`
  - `ISettingsPathResolver` (`MONEYflow:SettingsPath` / `MONEYFLOW_SETTINGS_PATH`, or `DefaultSettingsPathResolver.ForApplication("MONEYflow", "settings.json")`)
  - `ISettingsStore<MoneyFlowSettings>` (`JsonFileSettingsStore<MoneyFlowSettings>` with `BackupCorruptFiles = true`)
  - `MoneyFlowSettingsStartupHostedService` calling `LoadAsync` on host start so corrupt/invalid files fall back safely to `TradingMode.Paper` defaults without mutating existing `IConfiguration` bindings.
