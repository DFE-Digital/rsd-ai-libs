using GovUK.Dfe.AI.Agents.Builders.Interfaces;
using GovUK.Dfe.AI.Agents.Evaluation.Metrics;
using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.ValueObjects;
using Microsoft.Extensions.Logging;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

/// <summary>The app's agents and own checks, as <c>AddQualityGate</c> registered them.</summary>
internal sealed record QualityGateSetup(IReadOnlyList<AgentDefinition> Definitions, IReadOnlyCollection<string> OwnChecks)
{
    /// <summary>The fields each search index gives the agent, from <c>AiAgents:AISearch:Indexes</c>; empty without AISearch.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> ContentFieldsByIndex { get; init; } = new Dictionary<string, IReadOnlySet<string>>();
}

/// <summary>
/// Reads and checks the test files, sign-offs and guardrail before any model call, then tests each agent and writes the
/// reports. Everything it records carries the run's id.
/// </summary>
internal sealed class QualityGateRunner(
    QualityGateSettings settings,
    QualityGateSetup setup,
    Preconditions preconditions,
    AgentTester tester,
    IAgentSpecSnapshots snapshots,
    QualityGateMetrics metrics,
    ILogger<QualityGateRunner> logger) : IQualityGate
{
    public Task<QualityGateReport> RunAsync(CancellationToken cancellationToken = default) => RunCoreAsync(null, cancellationToken);

    public Task<QualityGateReport> RunAsync(string agentName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);
        return RunCoreAsync(agentName, cancellationToken);
    }

    private async Task<QualityGateReport> RunCoreAsync(string? only, CancellationToken cancellationToken)
    {
        var runId = Guid.CreateVersion7().ToString("N");
        var startedAt = preconditions.Now;
        using var metricsScope = metrics.Run(runId);
        using var snapshot = snapshots.BeginSnapshot();
        logger.RunStarted(runId);

        var suite = TestCaseFiles.Read(QualityGateSettings.InAppFolder(settings.TestCasesDirectory));
        var agents = suite.Agents.Where(a => only is null || string.Equals(a.AgentName, only, StringComparison.Ordinal)).ToList();
        var problems = FileProblems(suite, agents, only);
        if (problems.Count == 0)
        {
            problems.AddRange(await preconditions.ProblemsAsync(agents.SelectMany(static a => a.SignOffs), cancellationToken).ConfigureAwait(false));
        }

        var report = new QualityGateReport { RunId = runId, StartedAt = startedAt, Outcome = QualityGateOutcome.Fail, DataHash = suite.DataHash };
        if (problems.Count > 0)
        {
            problems.ForEach(problem => logger.CantRun(runId, problem));
            report = report with { Problems = problems };
        }
        else
        {
            var results = new List<AgentQualityReport>();
            foreach (var agent in agents)
            {
                var definition = setup.Definitions.First(d => string.Equals(d.Name, agent.AgentName, StringComparison.Ordinal));
                results.Add(await tester.TestAsync(runId, definition, agent, suite.Data, cancellationToken).ConfigureAwait(false));
            }

            report = report with { Agents = results, Outcome = results.Max(static r => r.Outcome) };
        }

        var directory = QualityGateReports.ReportsFolder(settings);
        await QualityGateReports.WriteAsync(report, directory, cancellationToken).ConfigureAwait(false);
        logger.ReportsWritten(directory);
        return report;
    }

    /// <summary>Problems with the test files and the agents they name, found before anything costs money.</summary>
    private List<string> FileProblems(TestSuite suite, List<AgentTests> agents, string? only)
    {
        List<string> problems =
        [
            .. suite.Problems,
            .. suite.CheckProblems(setup.OwnChecks),
            .. suite.FieldsTheIndexDoesNotGive(setup.ContentFieldsByIndex),
            .. TestSuite.CasesMissingSinceBaseline(QualityGateSettings.InAppFolder(settings.BaselinesDirectory), agents),
        ];
        if (only is not null && agents.Count == 0)
        {
            problems.Add($"There's no folder of test cases for \"{only}\".");
        }

        problems.AddRange(agents.Where(a => !setup.Definitions.Any(d => string.Equals(d.Name, a.AgentName, StringComparison.Ordinal)))
            .Select(static a => $"The folder \"{a.AgentName}\" isn't named after an agent added with AddAgents."));
        return problems;
    }
}
