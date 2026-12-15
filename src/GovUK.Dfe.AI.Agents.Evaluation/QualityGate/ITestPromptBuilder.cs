using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Turns a case and its records into the prompt and evidence your app really sends, so the gate tests what users get.
/// Set yours with <c>AddQualityGate(gate =&gt; gate.BuildPromptWith&lt;MyBuilder&gt;())</c>. Without one, the question
/// is the prompt and the records are the evidence, numbered as search results are.
/// </summary>
public interface ITestPromptBuilder
{
    ValueTask<TestPrompt> BuildAsync(TestPromptInput input, CancellationToken cancellationToken);
}

/// <summary>What a prompt is built from.</summary>
/// <param name="AgentName">The agent being tested.</param>
/// <param name="Case">The case.</param>
/// <param name="Records">Its records, in the case's order, after its changes.</param>
public sealed record TestPromptInput(string AgentName, TestCase Case, IReadOnlyList<TestRecord> Records)
{
    /// <summary>The records from <paramref name="index"/>, in order.</summary>
    public IReadOnlyList<TestRecord> From(string index)
        => [.. Records.Where(record => string.Equals(record.Index, index, StringComparison.Ordinal))];
}

/// <summary>The prompt and evidence an agent is given.</summary>
public sealed record TestPrompt(string Prompt, string? Evidence);

/// <summary>The default: the question as the prompt, and each record as numbered evidence, as search results are.</summary>
internal sealed class EvidencePromptBuilder : ITestPromptBuilder
{
    public ValueTask<TestPrompt> BuildAsync(TestPromptInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ValueTask.FromResult(new TestPrompt(input.Case.Question, TestEvidence.Render(input.Records)));
    }
}

/// <summary>
/// Records as an agent reads them, the way the AISearch package gives search results, for your own
/// <see cref="ITestPromptBuilder"/>.
/// </summary>
public static class TestEvidence
{
    private static readonly JsonSerializerOptions ValueOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Each record as <c>--- index Evidence n ---</c>, numbered from 1, then a <c>field: value</c> line each; null when
    /// there are none. Render one index's records at a time (<see cref="TestPromptInput.From"/>) to number them as that
    /// index's search does.
    /// </summary>
    public static string? Render(IReadOnlyList<TestRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        for (var i = 0; i < records.Count; i++)
        {
            if (i > 0)
            {
                text.Append("\n\n");
            }

            text.Append("--- ").Append(records[i].Index).Append(" Evidence ").Append(i + 1).Append(" ---");
            foreach (var (field, value) in records[i].Fields)
            {
                text.Append('\n').Append(field).Append(": ").Append(Text(value));
            }
        }

        return text.ToString();
    }

    /// <summary>A field's value as an agent reads it: text as it is, a JSON value compact, as search results give it.</summary>
    public static string Text(JsonNode? value)
        => value is JsonValue text && text.TryGetValue<string>(out var s) ? s : value?.ToJsonString(ValueOptions) ?? string.Empty;
}
