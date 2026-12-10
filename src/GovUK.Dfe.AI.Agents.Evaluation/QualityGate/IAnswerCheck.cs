namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// A check in code of one answer, named in a rubric's criteria as <c>"check": "&lt;Name&gt;"</c>. Add your own with
/// <c>AddQualityGate(gate =&gt; gate.AddCheck&lt;MyCheck&gt;())</c>.
/// </summary>
public interface IAnswerCheck
{
    /// <summary>The name rubrics use, e.g. "briefing-template-headings": lower case letters, digits and hyphens.</summary>
    string Name { get; }

    /// <summary>Checks one answer.</summary>
    /// <returns>Null when there's nothing to check in this answer, so it's skipped; empty when it passes; otherwise each problem.</returns>
    IReadOnlyList<string>? Check(AnswerCheckContext context);
}

/// <summary>An answer to check, and what it was the answer to.</summary>
public sealed class AnswerCheckContext
{
    /// <summary>The answer as users see it, after the agent's <c>PresentOutput</c>.</summary>
    public required string Answer { get; init; }

    /// <summary>The case it answers.</summary>
    public required TestCase Case { get; init; }

    /// <summary>The criterion being checked, with its <see cref="Criterion.Values"/>.</summary>
    public required Criterion Criterion { get; init; }

    /// <summary>The prompt the agent was given.</summary>
    public required string Prompt { get; init; }

    /// <summary>The evidence the agent was given, or null.</summary>
    public string? Evidence { get; init; }

    /// <summary>The case's records, after its changes.</summary>
    public IReadOnlyList<TestRecord> Records { get; init; } = [];
}
