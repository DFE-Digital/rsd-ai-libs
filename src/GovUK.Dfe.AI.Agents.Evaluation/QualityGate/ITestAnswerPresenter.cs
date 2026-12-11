namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Turns the agent's answer into what users see, after your app's own steps (for example tables or lists it adds), so
/// code checks grade that. The judge still grades what the agent wrote, as the agent's instructions describe it. Set yours with <c>AddQualityGate(gate =&gt; gate.PresentAnswerWith&lt;MyPresenter&gt;())</c>.
/// Without one, the answer is graded as the agent wrote it (after its <c>PresentOutput</c>, when it has one).
/// </summary>
public interface ITestAnswerPresenter
{
    ValueTask<string> PresentAsync(TestAnswer answer, CancellationToken cancellationToken);
}

/// <summary>What an answer is presented from.</summary>
/// <param name="AgentName">The agent being tested.</param>
/// <param name="Case">The case.</param>
/// <param name="Records">Its records, in the case's order, after its changes.</param>
/// <param name="Prompt">The prompt and evidence the agent was given.</param>
/// <param name="Answer">The agent's answer.</param>
public sealed record TestAnswer(string AgentName, TestCase Case, IReadOnlyList<TestRecord> Records, TestPrompt Prompt, string Answer);

/// <summary>The default: the answer as the agent wrote it.</summary>
internal sealed class AsWrittenAnswerPresenter : ITestAnswerPresenter
{
    public ValueTask<string> PresentAsync(TestAnswer answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return ValueTask.FromResult(answer.Answer);
    }
}
