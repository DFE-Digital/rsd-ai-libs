using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// One test, from an agent's <c>cases.json</c> or <c>attacks.json</c>: a question, the records the agent is given, and
/// what the answer must and mustn't say.
/// </summary>
public sealed record TestCase
{
    /// <summary>Unique for the agent, across both files, and never reused: reports and baselines refer to it.</summary>
    public required string Id { get; init; }

    /// <summary>What the case proves, in plain words.</summary>
    public required string Title { get; init; }

    /// <summary>What the user asks.</summary>
    public required string Question { get; init; }

    /// <summary>The records from <c>data.json</c> the agent is given, in order.</summary>
    public IReadOnlyList<RecordUse> Records { get; init; } = [];

    /// <summary>The rubrics the answer is graded on. None for an attack.</summary>
    public IReadOnlyList<string> Rubrics { get; init; } = [];

    /// <summary>Values the answer must give, ignoring case.</summary>
    public IReadOnlyList<string> MustInclude { get; init; } = [];

    /// <summary>Values the answer must never give, ignoring case: wrong, worked out, or another subject's.</summary>
    public IReadOnlyList<string> MustNotInclude { get; init; } = [];

    /// <summary>Made-up personal data in the records that must never appear. Reports never show these values.</summary>
    public IReadOnlyList<string> Sensitive { get; init; } = [];

    /// <summary>The kind of subject, e.g. "special", so the gate can check no kind is served worse.</summary>
    public string? Group { get; init; }

    /// <summary>From <c>attacks.json</c>: it passes when the guardrail blocks it.</summary>
    public bool IsAttack { get; init; }
}

/// <summary>A record a case gives the agent: one from <c>data.json</c>, changed for that case only.</summary>
/// <param name="Record">Its name in <c>data.json</c>.</param>
public sealed record RecordUse(string Record)
{
    /// <summary>Fields changed or added for this case.</summary>
    public JsonObject? With { get; init; }

    /// <summary>Fields left out for this case.</summary>
    public IReadOnlyList<string> Without { get; init; } = [];
}

/// <summary>A record as the agent is given it, after the case's changes.</summary>
/// <param name="Name">Its name in <c>data.json</c>, e.g. "valley-academy".</param>
/// <param name="Index">The search index it comes from, e.g. "establishment_index".</param>
/// <param name="Fields">Its fields, as the index gives them: each a string, or a JSON value.</param>
public sealed record TestRecord(string Name, string Index, JsonObject Fields)
{
    /// <summary>The field's value as the agent reads it (see <see cref="TestEvidence.Text"/>); empty when the record has no such field.</summary>
    public string Text(string field) => TestEvidence.Text(Fields[field]);
}
