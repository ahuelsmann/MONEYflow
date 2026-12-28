using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MONEYflow.DecisionSwarm;
using MONEYflow.Domain;
using MONEYflow.Execution;
using Xunit.Abstractions;
using RiskInstrumentType = MONEYflow.Risk.InstrumentType;
using RiskMarketClock = MONEYflow.Risk.MarketClock;
using RiskOpenPosition = MONEYflow.Risk.OpenPosition;
using RiskPolicy = MONEYflow.Risk.RiskPolicy;
using RiskPortfolioSnapshot = MONEYflow.Risk.PortfolioSnapshot;
using RiskTradeAction = MONEYflow.Risk.TradeAction;
using RiskTradeProposal = MONEYflow.Risk.TradeProposal;
using RiskTradingState = MONEYflow.Risk.TradingState;
using RiskViolationCode = MONEYflow.Risk.RiskViolationCode;
using HardRiskManager = MONEYflow.Risk.HardRiskManager;
using ClientOrderIdGenerator = MONEYflow.Risk.ClientOrderIdGenerator;

namespace MONEYflow.Integration.Tests;

/// <summary>
/// Local deterministic replay verification for MONEYflow's decision -> risk -> execution-disabled path (MONEYflow #5).
/// Covers exactly two synthetic cases (one approved, one rejected with ordered reason codes), runs both twice
/// with identical fixed inputs/model responses/configuration, records structured replay evidence, and proves
/// zero outbound HTTP/broker calls with order submission disabled in Paper/Shadow mode.
/// </summary>
public sealed class DeterministicRiskReplayTests(ITestOutputHelper output)
{
    private const string ModelVersion = "replay-fixed-llm-v1+prompt-v3.0";
    private const string ConfigurationVersion = "replay-risk-policy-v1+paper-trading-disabled";

    private const string ApprovedCaseId = "replay-case-01-approved";
    private const string RejectedCaseId = "replay-case-02-rejected";

    /// <summary>Monday 2026-11-30 10:00 EST (UTC-5) == 15:00 UTC — inside US regular trading hours.</summary>
    private static readonly DateTimeOffset RegularSessionUtc = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    /// <summary>Saturday 2026-11-28 10:00 EST (UTC-5) == 15:00 UTC — outside US regular trading hours.</summary>
    private static readonly DateTimeOffset WeekendOutsideSessionUtc = new(2026, 11, 28, 15, 0, 0, TimeSpan.Zero);

    private static readonly string[] ExpectedRejectedReasonCodes =
    [
        nameof(RiskViolationCode.KillSwitchActive),
        nameof(RiskViolationCode.ConfidenceTooLow),
        nameof(RiskViolationCode.OutsideTradingHours),
        nameof(RiskViolationCode.TickerCooldownActive),
        nameof(RiskViolationCode.DuplicatePosition),
        nameof(RiskViolationCode.DailyLossLimitReached),
        nameof(RiskViolationCode.InvalidBracketBounds),
    ];

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    [Fact]
    public async Task DeterministicReplay_TwoSyntheticCases_RepeatIdenticallyWithZeroBrokerCalls()
    {
        var cases = new[]
        {
            BuildApprovedCase(),
            BuildRejectedCase(),
        };

        Assert.Equal(2, cases.Length);

        var run1 = new List<ReplayEvidenceRecord>(cases.Length);
        var run2 = new List<ReplayEvidenceRecord>(cases.Length);

        foreach (var replayCase in cases)
        {
            run1.Add(await ExecuteReplayCaseAsync(replayCase, CancellationToken.None));
            run2.Add(await ExecuteReplayCaseAsync(replayCase, CancellationToken.None));
        }

        // Verify Case 1: Risk-approved proposal with zero outbound broker calls.
        var approvedRun1 = run1[0];
        var approvedRun2 = run2[0];
        Assert.Equal(ApprovedCaseId, approvedRun1.CaseIdentifier);
        Assert.Equal(ModelVersion, approvedRun1.ModelVersion);
        Assert.Equal(ConfigurationVersion, approvedRun1.ConfigurationVersion);
        Assert.Equal("APPROVED", approvedRun1.Outcome);
        Assert.Empty(approvedRun1.OrderedReasonCodes);
        Assert.Equal(25, approvedRun1.CalculatedQuantity);
        Assert.NotNull(approvedRun1.ClientOrderId);
        Assert.Equal(
            ClientOrderIdGenerator.Create(
                cases[0].EventId,
                DecisionSwarmOrchestrator.CreateProposalId(cases[0].EventId, "v3.0"),
                "AAPL",
                RiskTradeAction.Buy,
                RegularSessionUtc),
            approvedRun1.ClientOrderId);
        Assert.Equal(nameof(ExecutionOutcomeStatus.RejectedPreFlight), approvedRun1.ExecutionStatus);
        Assert.Equal(nameof(ExecutionRejectionCode.TradingDisabled), approvedRun1.ExecutionRejectionCode);
        Assert.Equal(0, approvedRun1.OutboundBrokerCalls);

        // Verify Case 2: Risk-rejected proposal with exact ordered rejection reason codes and zero outbound broker calls.
        var rejectedRun1 = run1[1];
        var rejectedRun2 = run2[1];
        Assert.Equal(RejectedCaseId, rejectedRun1.CaseIdentifier);
        Assert.Equal(ModelVersion, rejectedRun1.ModelVersion);
        Assert.Equal(ConfigurationVersion, rejectedRun1.ConfigurationVersion);
        Assert.Equal("REJECTED", rejectedRun1.Outcome);
        Assert.Equal(ExpectedRejectedReasonCodes, rejectedRun1.OrderedReasonCodes);
        Assert.Null(rejectedRun1.ClientOrderId);
        Assert.Equal(nameof(ExecutionOutcomeStatus.RejectedPreFlight), rejectedRun1.ExecutionStatus);
        Assert.Equal(nameof(ExecutionRejectionCode.TradingDisabled), rejectedRun1.ExecutionRejectionCode);
        Assert.Equal(0, rejectedRun1.OutboundBrokerCalls);

        // Verify deterministic repeatability across Run 1 and Run 2 for both cases.
        AssertReplayRecordsIdentical(approvedRun1, approvedRun2);
        AssertReplayRecordsIdentical(rejectedRun1, rejectedRun2);

        // Emit and validate compact JSON evidence record containing all required fields.
        var artifact = new ReplayRunArtifact(
            ModelVersion,
            ConfigurationVersion,
            OrderSubmissionDisabled: true,
            TotalOutboundBrokerCalls: run1.Sum(r => r.OutboundBrokerCalls) + run2.Sum(r => r.OutboundBrokerCalls),
            Run1: run1,
            Run2: run2);

        var compactJson = JsonSerializer.Serialize(artifact, CompactJsonOptions);
        output.WriteLine(compactJson);

        var artifactPath = Path.Combine(AppContext.BaseDirectory, "deterministic-risk-replay-evidence.json");
        await File.WriteAllTextAsync(artifactPath, compactJson, CancellationToken.None);

        using var parsed = JsonDocument.Parse(compactJson);
        var root = parsed.RootElement;
        Assert.True(root.GetProperty("orderSubmissionDisabled").GetBoolean());
        Assert.Equal(0, root.GetProperty("totalOutboundBrokerCalls").GetInt32());

        foreach (var runProperty in new[] { "run1", "run2" })
        {
            var records = root.GetProperty(runProperty).EnumerateArray().ToArray();
            Assert.Equal(2, records.Length);

            foreach (var record in records)
            {
                Assert.False(string.IsNullOrWhiteSpace(record.GetProperty("caseIdentifier").GetString()));
                Assert.Equal(ModelVersion, record.GetProperty("modelVersion").GetString());
                Assert.Equal(ConfigurationVersion, record.GetProperty("configurationVersion").GetString());
                Assert.Contains(record.GetProperty("outcome").GetString(), new[] { "APPROVED", "REJECTED" });
                Assert.Equal(JsonValueKind.Array, record.GetProperty("orderedReasonCodes").ValueKind);
                Assert.Equal(0, record.GetProperty("outboundBrokerCalls").GetInt32());
            }

            Assert.Equal(ApprovedCaseId, records[0].GetProperty("caseIdentifier").GetString());
            Assert.Equal("APPROVED", records[0].GetProperty("outcome").GetString());
            Assert.Empty(records[0].GetProperty("orderedReasonCodes").EnumerateArray());

            Assert.Equal(RejectedCaseId, records[1].GetProperty("caseIdentifier").GetString());
            Assert.Equal("REJECTED", records[1].GetProperty("outcome").GetString());
            var serializedCodes = records[1].GetProperty("orderedReasonCodes")
                .EnumerateArray()
                .Select(static e => e.GetString()!)
                .ToArray();
            Assert.Equal(ExpectedRejectedReasonCodes, serializedCodes);
        }
    }

    private static async Task<ReplayEvidenceRecord> ExecuteReplayCaseAsync(
        ReplayCaseDefinition replayCase,
        CancellationToken cancellationToken)
    {
        var clock = new FixedTimeProvider(replayCase.EvaluationUtc);

        // 1. Decision stage: real DecisionSwarmOrchestrator backed by fixed, deterministic scripted model responses.
        var llmClient = new FixedReplayLlmClient(replayCase.FixedModelResponses, ModelVersion);
        var llmOptions = new LlmOptions
        {
            FastApiKey = "sk-replay-fast-fixed",
            JudgeApiKey = "sk-replay-judge-fixed",
            FastModel = "replay-fast-v1",
            JudgeModel = "replay-judge-v1",
        };
        var orchestrator = new DecisionSwarmOrchestrator(llmClient, llmOptions, timeProvider: clock);
        var debateOutcome = await orchestrator.EvaluateAsync(replayCase.DebateRequest, cancellationToken);

        Assert.False(debateOutcome.FallbackUsed);
        Assert.Null(debateOutcome.FailureReason);
        Assert.Equal(5, llmClient.TotalCalls);

        // 2. Risk stage: pure deterministic HardRiskManager evaluation against fixed recorded policy and snapshot.
        var riskProposal = ToRiskProposal(debateOutcome.Proposal);
        var riskDecision = HardRiskManager.Evaluate(
            riskProposal,
            replayCase.PortfolioSnapshot,
            new RiskMarketClock(replayCase.EvaluationUtc, IsUsMarketHoliday: false),
            replayCase.RiskPolicy);

        // 3. Execution stage: PaperExecutionEngine with order submission explicitly disabled (Paper/Shadow).
        var brokerHandler = new ZeroOutboundBrokerHttpHandler();
        using var httpClient = new HttpClient(brokerHandler);
        var paperOptions = new AlpacaPaperOptions
        {
            TradingEnabled = false,
            PaperMode = true,
            AllowShorting = false,
            BaseUrl = AlpacaPaperOptions.DefaultPaperBaseUrl,
            ApiKey = "PKREPLAYDISABLED0001",
            SecretKey = "SKREPLAYDISABLED0001",
            RequestTimeout = TimeSpan.FromSeconds(5),
        };
        var brokerClient = new AlpacaPaperBrokerClient(httpClient, paperOptions, timeProvider: clock);
        var executionEngine = new PaperExecutionEngine(
            paperOptions,
            new StaticTradingStateProvider(replayCase.PortfolioSnapshot.TradingState),
            brokerClient,
            clock);

        var executionRequest = PaperOrderExecutionRequest.FromRiskDecision(
            riskProposal,
            riskDecision,
            replayCase.PortfolioSnapshot.CurrentAskPrice);
        var executionResult = await executionEngine.ExecuteAsync(executionRequest, cancellationToken);

        Assert.False(executionResult.Executed);
        Assert.Equal(0, brokerHandler.CallCount);

        return new ReplayEvidenceRecord(
            CaseIdentifier: replayCase.CaseIdentifier,
            ModelVersion: ModelVersion,
            ConfigurationVersion: ConfigurationVersion,
            Outcome: riskDecision.Approved ? "APPROVED" : "REJECTED",
            OrderedReasonCodes: riskDecision.Violations.Select(static v => v.Code.ToString()).ToArray(),
            CalculatedQuantity: riskDecision.CalculatedQuantity,
            ClientOrderId: riskDecision.ClientOrderId,
            EffectiveTradingState: riskDecision.EffectiveTradingState.ToString(),
            ExecutionStatus: executionResult.Status.ToString(),
            ExecutionRejectionCode: executionResult.RejectionCode.ToString(),
            OutboundBrokerCalls: brokerHandler.CallCount);
    }

    private static ReplayCaseDefinition BuildApprovedCase()
    {
        const string eventId = "evt_replay_01_approved";
        var marketEvent = new MarketEvent(
            eventId,
            EventSource.AlpacaBenzinga,
            "Replay Synthetic Wire",
            RegularSessionUtc.AddMinutes(-5),
            "Apple reports synthetic Q4 beat with raised guidance",
            "Revenue and gross margin above synthetic consensus.",
            "Synthetic replay input for approved risk evaluation.",
            ["AAPL"]);

        var fastPath = new FastPathResult(
            eventId,
            false,
            "replay-hash-01",
            ["AAPL"],
            ["XLK"],
            new FinbertScores(0.92, 0.03, 0.05, 0.89),
            true,
            null,
            850);

        var quote = new MarketQuoteSnapshot("AAPL", 199.95m, 200.00m, 199.98m, 2.5, RegularSessionUtc);
        var request = new DecisionDebateRequest(marketEvent, fastPath, [], quote);

        var snapshot = new RiskPortfolioSnapshot(
            TradingState: RiskTradingState.Active,
            Equity: 100_000m,
            BuyingPower: 50_000m,
            DailyPnLPct: 0.0,
            CurrentAskPrice: 200.00m,
            TargetSector: "TECH",
            OpenPositions: [],
            PendingOrders: [],
            LastTradeTimesUtc: new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase));

        return new ReplayCaseDefinition(
            CaseIdentifier: ApprovedCaseId,
            EventId: eventId,
            EvaluationUtc: RegularSessionUtc,
            DebateRequest: request,
            FixedModelResponses: BuildFixedResponses(confidence: 0.80, stopLossPct: 0.03m, takeProfitPct: 0.06m),
            PortfolioSnapshot: snapshot,
            RiskPolicy: BuildRecordedRiskPolicy());
    }

    private static ReplayCaseDefinition BuildRejectedCase()
    {
        const string eventId = "evt_replay_02_rejected";
        var marketEvent = new MarketEvent(
            eventId,
            EventSource.AlpacaBenzinga,
            "Replay Synthetic Wire",
            WeekendOutsideSessionUtc.AddMinutes(-5),
            "Apple synthetic weekend rumor with weak conviction",
            "Synthetic weak signal outside market hours while halted.",
            "Synthetic replay input for rejected risk evaluation.",
            ["AAPL"]);

        var fastPath = new FastPathResult(
            eventId,
            false,
            "replay-hash-02",
            ["AAPL"],
            ["XLK"],
            new FinbertScores(0.55, 0.25, 0.20, 0.30),
            true,
            null,
            910);

        var quote = new MarketQuoteSnapshot("AAPL", 199.95m, 200.00m, 199.98m, 2.5, WeekendOutsideSessionUtc);
        var request = new DecisionDebateRequest(marketEvent, fastPath, [], quote);

        var snapshot = new RiskPortfolioSnapshot(
            TradingState: RiskTradingState.HaltedManual,
            Equity: 100_000m,
            BuyingPower: 50_000m,
            DailyPnLPct: -0.025,
            CurrentAskPrice: 200.00m,
            TargetSector: "TECH",
            OpenPositions: [new RiskOpenPosition("AAPL", "TECH", 10, 2_000m, 200m)],
            PendingOrders: [],
            LastTradeTimesUtc: new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase)
            {
                ["AAPL"] = WeekendOutsideSessionUtc.AddMinutes(-10),
            });

        return new ReplayCaseDefinition(
            CaseIdentifier: RejectedCaseId,
            EventId: eventId,
            EvaluationUtc: WeekendOutsideSessionUtc,
            DebateRequest: request,
            FixedModelResponses: BuildFixedResponses(confidence: 0.55, stopLossPct: 0.05m, takeProfitPct: 0.06m),
            PortfolioSnapshot: snapshot,
            RiskPolicy: BuildRecordedRiskPolicy());
    }

    private static RiskPolicy BuildRecordedRiskPolicy() => new()
    {
        AllowShorting = false,
        AllowedTickers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AAPL", "MSFT", "NVDA", "XLK",
        },
    };

    private static IReadOnlyDictionary<AgentRole, string> BuildFixedResponses(
        double confidence,
        decimal stopLossPct,
        decimal takeProfitPct) =>
        new Dictionary<AgentRole, string>
        {
            [AgentRole.FactAnalyst] =
                """{"isActionable":true,"eventCategory":"EARNINGS","summary":"Synthetic Apple replay event.","primaryTicker":"AAPL","instrumentType":"EQUITY","affectedTickers":["AAPL","XLK"],"noveltyScore":0.9,"reasoning":"Deterministic replay fixture."}""",
            [AgentRole.BullAgent] =
                """{"direction":"LONG","conviction":0.8,"keyArguments":["Synthetic catalyst"],"expectedHorizonHours":48,"priceConfirmationSupported":true}""",
            [AgentRole.BearAgent] =
                """{"counterConviction":0.3,"keyRisks":["Synthetic valuation risk"],"pricedInLikelihood":0.2,"whipsawRisk":"LOW"}""",
            [AgentRole.SoftRiskAgent] =
                """{"softVeto":false,"riskLevel":"LOW","flags":[],"recommendation":"Proceed to deterministic hard risk."}""",
            [AgentRole.JudgeAgent] =
                $$"""{"proposalId":"prop_replay_model","eventId":"evt_replay_model","action":"BUY","ticker":"AAPL","instrumentType":"EQUITY","confidence":{{confidence.ToString(CultureInfo.InvariantCulture)}},"expectedHorizonHours":48,"suggestedStopLossPct":{{stopLossPct.ToString(CultureInfo.InvariantCulture)}},"suggestedTakeProfitPct":{{takeProfitPct.ToString(CultureInfo.InvariantCulture)}},"rationale":"Deterministic replay judge output.","dissentSummary":"Bear noted synthetic valuation risk."}""",
        };

    private static RiskTradeProposal ToRiskProposal(TradeProposal proposal) => new(
        ProposalId: proposal.ProposalId,
        EventId: proposal.EventId,
        Action: proposal.Action switch
        {
            TradeAction.Buy => RiskTradeAction.Buy,
            TradeAction.Sell => RiskTradeAction.Sell,
            _ => RiskTradeAction.Hold,
        },
        Ticker: proposal.Ticker,
        InstrumentType: proposal.InstrumentType == InstrumentType.SectorEtf
            ? RiskInstrumentType.SectorEtf
            : RiskInstrumentType.Equity,
        Confidence: proposal.Confidence,
        ExpectedHorizonHours: proposal.ExpectedHorizonHours,
        SuggestedStopLossPct: proposal.SuggestedStopLossPct,
        SuggestedTakeProfitPct: proposal.SuggestedTakeProfitPct,
        Rationale: proposal.Rationale,
        DissentSummary: proposal.DissentSummary);

    private static void AssertReplayRecordsIdentical(ReplayEvidenceRecord first, ReplayEvidenceRecord second)
    {
        Assert.Equal(first.CaseIdentifier, second.CaseIdentifier);
        Assert.Equal(first.ModelVersion, second.ModelVersion);
        Assert.Equal(first.ConfigurationVersion, second.ConfigurationVersion);
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.OrderedReasonCodes, second.OrderedReasonCodes);
        Assert.Equal(first.CalculatedQuantity, second.CalculatedQuantity);
        Assert.Equal(first.ClientOrderId, second.ClientOrderId);
        Assert.Equal(first.EffectiveTradingState, second.EffectiveTradingState);
        Assert.Equal(first.ExecutionStatus, second.ExecutionStatus);
        Assert.Equal(first.ExecutionRejectionCode, second.ExecutionRejectionCode);
        Assert.Equal(first.OutboundBrokerCalls, second.OutboundBrokerCalls);
    }

    private sealed record ReplayCaseDefinition(
        string CaseIdentifier,
        string EventId,
        DateTimeOffset EvaluationUtc,
        DecisionDebateRequest DebateRequest,
        IReadOnlyDictionary<AgentRole, string> FixedModelResponses,
        RiskPortfolioSnapshot PortfolioSnapshot,
        RiskPolicy RiskPolicy);

    private sealed record ReplayEvidenceRecord(
        string CaseIdentifier,
        string ModelVersion,
        string ConfigurationVersion,
        string Outcome,
        IReadOnlyList<string> OrderedReasonCodes,
        int CalculatedQuantity,
        string? ClientOrderId,
        string EffectiveTradingState,
        string ExecutionStatus,
        string ExecutionRejectionCode,
        int OutboundBrokerCalls);

    private sealed record ReplayRunArtifact(
        string ModelVersion,
        string ConfigurationVersion,
        bool OrderSubmissionDisabled,
        int TotalOutboundBrokerCalls,
        IReadOnlyList<ReplayEvidenceRecord> Run1,
        IReadOnlyList<ReplayEvidenceRecord> Run2);

    private sealed class FixedReplayLlmClient(
        IReadOnlyDictionary<AgentRole, string> responses,
        string modelVersion) : ILlmClient
    {
        private int _totalCalls;

        public int TotalCalls => Volatile.Read(ref _totalCalls);

        public Task<LlmCompletionResult> CompleteJsonAsync(
            LlmCompletionRequest request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _totalCalls);
            return Task.FromResult(new LlmCompletionResult(
                responses[request.Role],
                75,
                25,
                100,
                modelVersion));
        }
    }

    private sealed class ZeroOutboundBrokerHttpHandler : HttpMessageHandler
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _callCount);
            throw new InvalidOperationException(
                $"Outbound broker HTTP call was unexpectedly attempted: {request.Method} {request.RequestUri}");
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
