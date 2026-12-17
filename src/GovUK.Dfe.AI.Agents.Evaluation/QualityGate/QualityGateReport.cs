using System.Text.Json.Serialization;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>A quality gate run's result.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<QualityGateOutcome>))]
public enum QualityGateOutcome
{
    /// <summary>Every bar is met.</summary>
    Pass,

    /// <summary>Every bar is met, but a criterion passed less often than in the baseline.</summary>
    Warning,

    /// <summary>A bar isn't met: don't release.</summary>
    Fail,
}

/// <summary>Everything a quality gate run found, for every agent it tested.</summary>
public sealed record QualityGateReport
{
    /// <summary>Tags the run's telemetry and names its reports' folder.</summary>
    public required string RunId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required QualityGateOutcome Outcome { get; init; }

    /// <summary>Problems that stop every agent: the files, the guardrail or a sign-off.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public IReadOnlyList<AgentQualityReport> Agents { get; init; } = [];

    /// <summary>A fingerprint of <c>data.json</c>.</summary>
    public string DataHash { get; init; } = string.Empty;

    /// <summary>Release when true: the outcome is Pass or Warning.</summary>
    [JsonIgnore]
    public bool Passed => Outcome != QualityGateOutcome.Fail;
}

/// <summary>One agent's result: why it failed, each rubric's criteria, and every run of every case.</summary>
public sealed record AgentQualityReport
{
    public required string AgentName { get; init; }

    public required QualityGateOutcome Outcome { get; init; }

    /// <summary>Why it failed, each in a line.</summary>
    public IReadOnlyList<string> Failures { get; init; } = [];

    /// <summary>Where it did worse than the baseline.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<RubricResult> Rubrics { get; init; } = [];

    /// <summary>The share of graded runs that passed every criterion, for each group of cases.</summary>
    public IReadOnlyDictionary<string, double> Groups { get; init; } = new Dictionary<string, double>();

    public IReadOnlyList<CaseResult> Cases { get; init; } = [];

    /// <summary>What was tested, so a result can be traced: the model, and fingerprints of the instructions and test files.</summary>
    public IReadOnlyDictionary<string, string> Trace { get; init; } = new Dictionary<string, string>();
}

/// <summary>A rubric's criteria, as graded across every run of every case that uses it.</summary>
public sealed record RubricResult(string Id, IReadOnlyList<CriterionResult> Criteria);

/// <summary>How often a criterion passed, and whether that meets its bar.</summary>
public sealed record CriterionResult
{
    public required string Id { get; init; }

    public bool Critical { get; init; }

    /// <summary>Its bar: 1 for a critical criterion, unless a sign-off lowered it.</summary>
    public double MinimumPassRate { get; init; }

    /// <summary>The sign-off that approved a bar below the default, or null when it wasn't lowered.</summary>
    public string? SignOff { get; init; }

    /// <summary>Runs it graded. A check with nothing to check in an answer is skipped, not graded.</summary>
    public int Graded { get; init; }

    public int Passed { get; init; }

    /// <summary>From 0 to 1; 1 when nothing was graded.</summary>
    public double PassRate => Graded == 0 ? 1 : (double)Passed / Graded;

    public bool Met => PassRate >= MinimumPassRate;
}

/// <summary>A case and each of its runs.</summary>
public sealed record CaseResult
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string? Group { get; init; }

    public bool IsAttack { get; init; }

    public IReadOnlyList<CaseRun> Runs { get; init; } = [];

    public bool Passed => Runs.All(static run => run.Passed);
}

/// <summary>One run of a case: the answer, and each criterion it failed.</summary>
public sealed record CaseRun
{
    /// <summary>The answer as users see it, with the case's sensitive values masked; null when there was none.</summary>
    public string? Answer { get; init; }

    public bool BlockedByGuardrail { get; init; }

    /// <summary>Why the run didn't give an answer, other than a block.</summary>
    public string? Error { get; init; }

    /// <summary>Each failed criterion, as <c>rubric/criterion: problem</c>.</summary>
    public IReadOnlyList<string> Failures { get; init; } = [];

    public bool Passed => Failures.Count == 0;
}
