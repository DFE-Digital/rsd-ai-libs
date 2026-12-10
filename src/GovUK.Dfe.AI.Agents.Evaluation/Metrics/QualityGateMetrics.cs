using GovUK.Dfe.AI.Agents.Diagnostics;
using GovUK.Dfe.AI.Agents.Diagnostics.Interfaces;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

namespace GovUK.Dfe.AI.Agents.Evaluation.Metrics;

/// <summary>The quality gate's metric and tag names, for dashboards and alerts.</summary>
public static class QualityGateTelemetry
{
    /// <summary>Agents through the gate, by outcome: pass, warning or fail.</summary>
    public const string AgentsMetric = "dfe.ai_agents.quality_gate.agents";

    /// <summary>Case runs, by case, group and outcome: passed, failed, or blocked_by_guardrail.</summary>
    public const string CaseRunsMetric = "dfe.ai_agents.quality_gate.case_runs";

    /// <summary>Each criterion's pass rate in a run, from 0 to 1, by rubric and criterion.</summary>
    public const string PassRateMetric = "dfe.ai_agents.quality_gate.pass_rate";

    public const string RunIdTag = "dfe.ai_agents.quality_gate.run_id";
    public const string OutcomeTag = "dfe.ai_agents.quality_gate.outcome";
    public const string CaseTag = "dfe.ai_agents.quality_gate.case";
    public const string GroupTag = "dfe.ai_agents.quality_gate.group";
    public const string RubricTag = "dfe.ai_agents.quality_gate.rubric";
    public const string CriterionTag = "dfe.ai_agents.quality_gate.criterion";
}

/// <summary>Records the gate's metrics with <see cref="IAgentMetrics"/>, tagged with the app, agent and run.</summary>
internal sealed class QualityGateMetrics(IAgentMetrics metrics)
{
    private static readonly AgentCounter Agents = new(QualityGateTelemetry.AgentsMetric, "Agents through the quality gate, by outcome.");

    private static readonly AgentCounter CaseRuns = new(QualityGateTelemetry.CaseRunsMetric,
        "Quality gate case runs, by case, group and outcome.", "{run}");

    private static readonly AgentHistogram PassRates = new(QualityGateTelemetry.PassRateMetric, "1",
        "A criterion's pass rate in a quality gate run, by rubric and criterion.");

    public void Agent(string agentName, QualityGateOutcome outcome)
        => metrics.Count(Agents, agentName, Tag(QualityGateTelemetry.OutcomeTag, outcome.ToString().ToLowerInvariant()));

    public void CaseRun(string agentName, CaseResult testCase, string outcome)
        => metrics.Count(CaseRuns, agentName,
            Tag(QualityGateTelemetry.CaseTag, testCase.Id),
            Tag(QualityGateTelemetry.GroupTag, testCase.Group ?? string.Empty),
            Tag(QualityGateTelemetry.OutcomeTag, outcome));

    public void PassRate(string agentName, string rubric, CriterionResult criterion)
        => metrics.Record(PassRates, agentName, criterion.PassRate,
            Tag(QualityGateTelemetry.RubricTag, rubric), Tag(QualityGateTelemetry.CriterionTag, criterion.Id));

    /// <summary>Every metric recorded until it's disposed carries the run's id.</summary>
    public IDisposable Run(string runId) => metrics.BeginScope(Tag(QualityGateTelemetry.RunIdTag, runId));

    private static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);
}
