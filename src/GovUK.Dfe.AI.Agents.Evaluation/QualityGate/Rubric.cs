namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>What a good answer is: a list of criteria, each passing or failing.</summary>
public sealed record Rubric
{
    /// <summary>The pass rate a rubric has when none is given.</summary>
    public const double DefaultMinimumPassRate = 0.9;

    /// <summary>The lowest pass rate a rubric, or a criterion that isn't critical, can be given, and only with a sign-off.</summary>
    public const double LowestPassRate = 0.8;

    /// <summary>The lowest pass rate a critical criterion can be given, and only with a sign-off.</summary>
    public const double LowestCriticalPassRate = 0.95;

    /// <summary>E.g. "accuracy". A built-in rubric's id adds criteria to it.</summary>
    public required string Id { get; init; }

    /// <summary>
    /// The share of graded runs, from 0 to 1, in which each non-critical criterion must pass. A critical criterion must
    /// pass in every run.
    /// </summary>
    public double MinimumPassRate { get; init; } = DefaultMinimumPassRate;

    /// <summary>The sign-off, in <c>Governance/approvals.json</c>, that approves a pass rate below the default.</summary>
    public string? SignOff { get; init; }

    /// <summary>Its criteria.</summary>
    public IReadOnlyList<Criterion> Criteria { get; init; } = [];
}

/// <summary>One pass or fail test of an answer: a check in code, or a yes or no question for the judge.</summary>
public sealed record Criterion
{
    /// <summary>Unique within its rubric, e.g. "figures-in-evidence".</summary>
    public required string Id { get; init; }

    /// <summary>The name of the check in code, built in or your own (<see cref="IAnswerCheck.Name"/>).</summary>
    public string? Check { get; init; }

    /// <summary>A question about the answer for the judge model, where yes means it passes.</summary>
    public string? Judge { get; init; }

    /// <summary>True: one failure in any run fails the gate, unless <see cref="MinimumPassRate"/> lowers its bar.</summary>
    public bool Critical { get; init; }

    /// <summary>
    /// Its own pass rate, from 0 to 1, in place of its rubric's (or of 1 for a critical criterion); null to use that.
    /// </summary>
    public double? MinimumPassRate { get; init; }

    /// <summary>The sign-off, in <c>Governance/approvals.json</c>, that approves its own pass rate below the default.</summary>
    public string? SignOff { get; init; }

    /// <summary>Values for the check, e.g. the headings <c>required-sections</c> looks for.</summary>
    public IReadOnlyList<string> Values { get; init; } = [];
}
