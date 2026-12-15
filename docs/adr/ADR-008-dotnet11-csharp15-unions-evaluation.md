# ADR-008: Evaluate .NET 11 (STS) and C# 15 Unions for MONEYflow

- **Status:** Accepted (Spike #3)
- **Date:** 2026-12-15
- **Issue:** [ahuelsmann/MONEYflow#3](https://github.com/ahuelsmann/MONEYflow/issues/3)
- **Context:** Extends [ADR-03 (`specs/001-masterplan.md`)](../../specs/001-masterplan.md)

## 1. Decision

1. **Stay on `.NET 10 (LTS)` (`net10.0`)** across all 8 `src/dotnet/` assemblies, 4 test projects, `deploy/Dockerfile.host` (`sdk:10.0` / `aspnet:10.0`), and `.github/workflows/ci.yml` (`10.0.x`). **Defer** any `.NET 11 (STS)` runtime upgrade while MONEYflow is in Phase 4 paper-trading verification (4–8 week SPY benchmark).
2. **Prepare union-friendly closed result hierarchies in C# on `.NET 10` selectively at internal in-memory boundaries** (`sealed abstract record` + `sealed record` cases) where boolean flags, tuples, or exception-driven control flow currently obscure caller handling, while keeping wire/IPC (`MONEYflow.Domain`, `MONEYflow.NativeBridge`), PostgreSQL audit rows (`MONEYflow.Infrastructure`), and `MONEYflow.Risk` (`RiskDecision`, `100 %` Coverlet branch-coverage gate) flat and untouched.

---

## 2. Support Policy & Ecosystem Readiness (`.NET 10 LTS` vs. `.NET 11 STS`)

| Dimension | `.NET 10` (Current Baseline) | `.NET 11` (Evaluated Candidate) | Impact on MONEYflow |
| --- | --- | --- | --- |
| **Release & Support Window** | LTS (Nov 2025 – **2028-11-14**) | STS (2026-11-10 – **2028-11-14**, 24 mo) | **Zero EOL extension** over `.NET 10 LTS` |
| **Cross-Repo Alignment** | `net10.0` across all MONEYflow projects & sibling repos (`Nucleora`) | `net11.0` (`x86-64-v2` baseline) | Upgrading creates single-repo STS divergence |
| **EF Core / Npgsql** | `10.0.15` / `10.0.4` | `11.0.1` GA / `11.0.0` GA (NuGet verified) | NuGet packages are GA, no dependency block here |
| **ASP.NET Core Testing** | `Microsoft.AspNetCore.Mvc.Testing` `10.0.15` | `11.0.1` GA | Unblocked |
| **Test Runner & SDK** | `xunit` `2.9.3`, `xunit.runner.visualstudio` `3.1.4`/`3.1.5`, `Microsoft.NET.Test.Sdk` `17.14.1`/`18.12.0` | `xunit` stays `2.9.3` (`xunit.v3` `4.0.4` available), `Microsoft.NET.Test.Sdk` `18.13.0` | Minor test-stack churn (`xunit.v3` migration recommended before future upgrade) |
| **Coverage Gate (`Coverlet`)** | `coverlet.collector` `6.0.4` (`100 %` branch-rate on `MONEYflow.Risk`) | `6.0.4` reports `0/0` on `net11.0`; `10.1.1` reports `75 %` branch-rate on 2-case `union` switch | **CI Blocker** for `MONEYflow.Risk` `min_branch >= 1.0` gate |

### Baseline Validation (`.NET 10` on SDK `11.0.101`, `Release`)

Running `dotnet test MONEYflow.slnx -c Release` in this isolated checkout passed with zero failures:
- `MONEYflow.Risk.Tests`: **180 passed**, 0 failed, 0 skipped
- `MONEYflow.Execution.Tests`: **119 passed**, 0 failed, 0 skipped
- `MONEYflow.DecisionSwarm.Tests`: **125 passed**, 0 failed, 0 skipped
- `MONEYflow.Integration.Tests`: **63 passed**, 0 failed, 3 skipped (Linux-only `moneyflow-native` UDS binary & Postgres 17 E2E tests skipped on Windows when `MONEYFLOW_NATIVE_BIN` / `MONEYFLOW_TEST_POSTGRES_HOST` are unset)

---

## 3. Empirical C# 15 `union` Prototype Findings (`.NET SDK 11.0.101`, `LangVersion 15`)

Prototyping `public union RiskGateDecision(ApprovedRisk, RejectedRisk);` against `net11.0` surfaced four concrete engineering findings:

1. **Exhaustiveness & Lowering:**
   - The compiler emits a value-type wrapper (`IsValueType == true`, `[System.Runtime.CompilerServices.UnionAttribute]`, `object? Value`) and enforces compile-time exhaustiveness in `switch` expressions without a `_ =>` discard arm.
2. **Boxing vs. Zero-Allocation:**
   - Wrapping a `sealed record` (reference type) case in `RiskGateDecision` allocated **0 bytes** (`GC.GetAllocatedBytesForCurrentThread()` delta = `0 B` in `Release`).
   - Wrapping a `readonly record struct` case allocated **24 bytes** per wrap due to boxing into `object? Value`. Any high-frequency union in MONEYflow must therefore use reference-type case records (or custom zero-box `[Union]` structs).
3. **`default(Union)` Runtime Hazard:**
   - Because `union` lowers to a `struct`, `default(RiskGateDecision)` has `Value == null`. An exhaustive `switch` over `(ApprovedRisk, RejectedRisk)` compiles cleanly with zero warnings yet throws `SwitchExpressionException` at runtime if an uninitialized struct is ever evaluated.
4. **Coverlet `100 %` Branch-Coverage Gate Incompatibility:**
   - In `MONEYflow.Risk.Tests`, `PurityTests.cs` pins `<TargetFramework>net10.0</TargetFramework>` and `.github/workflows/ci.yml` enforces `branch-rate >= 1.0` via Coverlet (`specs/004-risk-guardrails.md` §1).
   - Testing `coverlet.collector 6.0.4` on `net11.0` emitted empty metrics (`line-rate="0"`, `branch-rate="0"`). Upgrading to `coverlet.collector 10.1.1` on a `net11.0` library with a 2-case `union` switch (100 % of cases exercised) produced `line-rate="1"` but **`branch-rate="0.75"`** (`condition-coverage="75% (3/4)"`) because the compiler-emitted `SwitchExpressionException` guard introduces an unreachable IL branch unless `default(T)` is explicitly tested.
5. **`System.Text.Json` Deserialization Gap:**
   - `JsonSerializer.Serialize(union)` writes the active case payload without a type discriminator. Calling `JsonSerializer.Deserialize<RiskGateDecision>(json)` throws `JsonException` (*"JSON value type 'Object' is ambiguous for union type ... Specify a custom type classifier to support deserialization."*). Wire and audit payloads (`IpcEnvelope<T>`, `FastPathResult`, `TradeProposal`, `DecisionDebateRow`, `RiskEvaluationRow`) must therefore remain flat DTOs or use explicit discriminators at serialization boundaries.

---

## 4. Concrete Union Candidates Identified in `src/dotnet/`

| Assembly / File | Current Type / Pattern | Current Ambiguity | Proposed Closed Result / Union (`C# 15` or `.NET 10` `abstract record`) | Keep Flat DTO? |
| --- | --- | --- | --- | --- |
| `MONEYflow.Risk/Contracts.cs` | `RiskDecision` (`bool Approved`, `IReadOnlyList<RiskViolation> Violations`, `int CalculatedQuantity`, `decimal? ClampedStopLossPct`, `decimal? ClampedTakeProfitPct`, `string? ClientOrderId`) | `Approved == true` implicitly guarantees non-null `ClientOrderId` and clamped bounds; `Approved == false` leaves `ClientOrderId` null and brackets optional. | `RiskGateDecision`: `ApprovedRisk(...)` \| `RejectedRisk(...)` (keeping `EffectiveTradingState` + full `Violations` audit list). | **Defer** in `MONEYflow.Risk` due to Coverlet `100 %` branch gate & `PurityTests` `net10.0` pin; map at host boundary if desired. |
| `MONEYflow.Execution/ExecutionModels.cs` | `PaperExecutionResult`, `BrokerSubmissionResult`, `BrokerOrderLookupResult`, `TradingStateReadResult` | Multiple overlapping flags (`IsSuccess`, `IsDuplicate`, `IsRetryable`, `ExecutionOutcomeStatus`) paired with nullable `Receipt`, `BrokerResult`, `FailureReason`. | `OrderExecutionOutcome` (`Submitted` \| `RejectedPreFlight` \| `DuplicateOrder` \| `FailedBroker`), `BrokerSubmissionOutcome`, `BrokerLookupOutcome`, `TradingStateOutcome` (`Active` \| `Halted` \| `Unreadable`). | Internal execution boundary (JSON audit persists flat `OrderRow` in `MONEYflow.Infrastructure`). **Strong immediate candidate** via closed `abstract record` on `.NET 10`. |
| `MONEYflow.DecisionSwarm/LlmContracts.cs`, `TieredLlmClient.cs`, `DecisionSwarmOrchestrator.cs` | `ILlmClient.CompleteJsonAsync` (`LlmCompletionResult` vs throwing `LlmException` / `LlmResponseFormatException`), `DecisionDebateOutcome`, `TradeProposal` | Expected transient provider failures (timeout/429/malformed JSON) use exception control flow (`IsTransient`), and `TradeAction.Hold` carries unused bracket fields. | `LlmCompletionOutcome` (`LlmSucceeded(LlmCompletionResult)` \| `LlmTransientFailure(string Reason)` \| `LlmTerminalFailure(string Reason)`); `TradeSignal` (`HoldSignal` \| `ActionableSignal`) for in-memory handoff. | Keep `JudgeJson` / `TradeProposal` schema flat for LLM structured JSON & `DecisionDebateRow` persistence. |
| `MONEYflow.NativeBridge/NativeResult.cs`, `MONEYflow.Domain/Contracts.cs` | `NativeResult<T>(T? Value, NativeFailure? Failure, IpcErrorCode? ErrorCode)` & `FastPathResult(..., bool PassToDecisionSwarm, DropReason? DropReason)` | `CheckHealthAsync` returns non-null `NativeHealth` AND `NativeFailure.NotReady`; `NativeBridgeClient` manually validates `!(PassToDecisionSwarm && (IsDuplicate \|\| DropReason.HasValue))`. | `NativeCallOutcome<T>` (`NativeOk(T)` \| `NativeNotReady(NativeHealth)` \| `NativeFailed(NativeFailure, IpcErrorCode?)`) and internal `MarketDataIngestionResult` (`PassedToSwarm` \| `Dropped` \| `FailClosed`). | **Keep `IpcEnvelope<T>` / `FastPathResult` wire DTO flat** for C++ `nlohmann::json` IPC (`specs/002-ipc-contract.md`). |
| `MONEYflow.Ingestion/MarketEventPipeline.cs` (`L433`), `PaperOrderAuditStore.cs`, `TradingStateStore.cs` | 6-tuple `(bool SnapshotAvailable, string? FailureReason, RiskProposal? Proposal, decimal EntryPrice, RiskDecision? Decision, int OpenLongQuantity)`, `RecentOrderAuditReadResult`, `TradingStateWriteResult` | Nullable tuple fields and `bool IsSuccess` + nullable error properties require defensive null-forgiving (`!`) in callers (`L380`, `L389`). | `ArmedRiskSnapshotOutcome` (`SnapshotUnavailable(string Reason)` \| `SnapshotEvaluated(...)`), `AuditReadOutcome`, `TradingStateWriteOutcome`. | Purely internal to `MONEYflow.Ingestion`; **ideal immediate cleanup** with closed `abstract record` on `.NET 10`. |

---

## 5. Upgrade Prerequisites (When Revisiting `.NET 11` or `.NET 12 LTS`)

Before bumping `<TargetFramework>` beyond `net10.0`:
1. Complete the Phase 4 live paper-trading benchmark window on `.NET 10 LTS` (`README.md`).
2. Verify `coverlet.collector` (or `Microsoft.Testing.Platform` code-coverage) handles C# 15 union switch lowering without false `< 100 %` branch-rate drops on `MONEYflow.Risk`, or adopt a non-union closed pattern in `MONEYflow.Risk`.
3. Migrate test projects from `xunit` `2.9.3` to `xunit.v3` (`4.x`) and align `Microsoft.NET.Test.Sdk` (`18.13.0+`) across all 4 test assemblies.
4. Update `tests/MONEYflow.Risk.Tests/PurityTests.cs`, `deploy/Dockerfile.host`, `.github/workflows/ci.yml`, and `specs/001`–`008` in a dedicated spec-first PR/slice, and re-verify live Linux UDS IPC (`moneyflow-native`) + PostgreSQL 17 integration tests in CI.
