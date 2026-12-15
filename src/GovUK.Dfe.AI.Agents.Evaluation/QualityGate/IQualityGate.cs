namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Tests agents against the cases in the <c>TestCases</c> folder, grades each answer on its rubrics, and decides
/// whether they can be released. Each run costs model calls, so run it in a release pipeline, not on every build.
/// </summary>
public interface IQualityGate
{
    /// <summary>Tests every agent with a folder of cases. Release when <see cref="QualityGateReport.Passed"/>.</summary>
    Task<QualityGateReport> RunAsync(CancellationToken cancellationToken = default);

    /// <summary>Tests one agent.</summary>
    Task<QualityGateReport> RunAsync(string agentName, CancellationToken cancellationToken = default);
}
