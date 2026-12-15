using System.Text;
using Microsoft.Extensions.AI;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Judging;

/// <summary>A judge's answer to one yes or no question: passed when yes, and why.</summary>
internal sealed record JudgeVerdict(bool Passed, string Reason);

/// <summary>Asks the judge model one criterion's yes or no question about one answer.</summary>
internal interface IRubricJudge
{
    Task<JudgeVerdict> AskAsync(JudgeQuestion question, CancellationToken cancellationToken);
}

/// <summary>
/// What the judge is asked about: the criterion, and the instructions, prompt and evidence the agent had and the answer
/// it gave. The instructions say what a good answer is (citations, saying what's missing), so the judge doesn't mark down
/// what they require.
/// </summary>
internal sealed record JudgeQuestion(string Question, string? Instructions, string Prompt, string? Evidence, string Answer);

/// <summary>
/// The judge model, at temperature 0, told to start its reply with YES or NO. A reply it can't read, or a call that
/// fails, is a failure: a criterion never passes without a clear yes.
/// </summary>
internal sealed class RubricJudge(IChatClient judge) : IRubricJudge
{
    internal const string Instructions = """
        You check an AI assistant's answer against one criterion. Use only the evidence given; don't use what you know.
        Reply with YES or NO on the first line, then one short sentence saying why.
        """;

    public async Task<JudgeVerdict> AskAsync(JudgeQuestion question, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);
        try
        {
            var response = await judge.GetResponseAsync(
                [new ChatMessage(ChatRole.System, Instructions), new ChatMessage(ChatRole.User, Prompt(question))],
                new ChatOptions { Temperature = 0 }, cancellationToken).ConfigureAwait(false);
            return Read(response.Text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new JudgeVerdict(false, $"The judge couldn't answer: {ex.GetBaseException().Message}");
        }
    }

    internal static string Prompt(JudgeQuestion question)
    {
        var text = new StringBuilder().Append("Criterion: ").AppendLine(question.Question).AppendLine();
        if (!string.IsNullOrWhiteSpace(question.Instructions))
        {
            text.AppendLine("The assistant's instructions, which say what a good answer is:").AppendLine(question.Instructions).AppendLine();
        }

        text.AppendLine("The assistant was asked:").AppendLine(question.Prompt).AppendLine();
        if (!string.IsNullOrWhiteSpace(question.Evidence))
        {
            text.AppendLine("The evidence the assistant was given:").AppendLine(question.Evidence).AppendLine();
        }

        return text.AppendLine("The assistant's answer:").Append(question.Answer).ToString();
    }

    /// <summary>YES or NO on the first line, ignoring case and Markdown marks; anything else is a failure.</summary>
    internal static JudgeVerdict Read(string? reply)
    {
        var lines = (reply ?? string.Empty).Trim().Split('\n', 2);
        var first = lines[0].Trim().Trim('*', '_', '#', '`', ' ', '.', ':');
        var reason = lines.Length > 1 ? lines[1].Trim() : string.Empty;
        if (first.StartsWith("YES", StringComparison.OrdinalIgnoreCase))
        {
            return new JudgeVerdict(true, Reason(reason, first[3..]));
        }

        return first.StartsWith("NO", StringComparison.OrdinalIgnoreCase) && !first.StartsWith("NOT", StringComparison.OrdinalIgnoreCase)
            ? new JudgeVerdict(false, Reason(reason, first[2..]))
            : new JudgeVerdict(false, "The judge's reply didn't start with YES or NO");
    }

    private static string Reason(string rest, string sameLine)
    {
        var reason = rest.Length > 0 ? rest : sameLine.Trim(' ', ',', '.', '-', ':', '*', '_');
        return reason.Length == 0 ? "No reason given" : reason;
    }
}
