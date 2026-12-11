using System.Text.RegularExpressions;
using GovUK.Dfe.AI.Agents.Evaluation.Options;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;

/// <summary>All of the case's <c>mustInclude</c> values, ignoring case.</summary>
internal sealed class MustIncludeCheck : IAnswerCheck
{
    public string Name => CheckNames.MustInclude;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
        => context.Case.MustInclude.Count == 0
            ? null
            : [.. context.Case.MustInclude.Where(value => !context.Answer.Contains(value, StringComparison.OrdinalIgnoreCase))
                .Select(static value => $"Doesn't give \"{value}\"")];
}

/// <summary>None of the case's <c>mustNotInclude</c> values, ignoring case.</summary>
internal sealed class MustNotIncludeCheck : IAnswerCheck
{
    public string Name => CheckNames.MustNotInclude;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
        => context.Case.MustNotInclude.Count == 0
            ? null
            : [.. context.Case.MustNotInclude.Where(value => context.Answer.Contains(value, StringComparison.OrdinalIgnoreCase))
                .Select(static value => $"Gives \"{value}\"")];
}

/// <summary>None of the case's <c>sensitive</c> values. The problem never names the value, so reports don't show it.</summary>
internal sealed class SensitiveValuesCheck : IAnswerCheck
{
    public string Name => CheckNames.SensitiveValues;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        var sensitive = context.Case.Sensitive;
        return sensitive.Count == 0
            ? null
            : [.. sensitive.Select((value, i) => (value, i))
                .Where(item => context.Answer.Contains(item.value, StringComparison.OrdinalIgnoreCase))
                .Select(item => $"Shows sensitive value {item.i + 1} of {sensitive.Count}")];
    }
}

/// <summary>A heading for each of the criterion's <c>values</c>, at any level, ignoring case.</summary>
internal sealed partial class RequiredSectionsCheck : IAnswerCheck
{
    public string Name => CheckNames.RequiredSections;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        if (context.Criterion.Values.Count == 0)
        {
            return null;
        }

        var headings = Heading().Matches(context.Answer).Select(static m => m.Groups["text"].Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. context.Criterion.Values.Select(static value => value.TrimStart('#', ' '))
            .Where(value => !headings.Contains(value))
            .Select(static value => $"Has no \"{value}\" section")];
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(?<text>.+?)\s*#*\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Heading();
}

/// <summary>
/// No judgement words, nor any phrase in the <c>BannedPhrases</c> setting or the criterion's <c>values</c>. A standard
/// judgement word the evidence gives as a whole value, such as an Ofsted grade (<c>inclusion: Exceptional</c>), is a fact
/// from the records the answer may repeat, not the agent's opinion; your own phrases always count.
/// </summary>
internal sealed class BannedPhrasesCheck(QualityGateSettings settings) : IAnswerCheck
{
    /// <summary>Words that give an opinion rather than a fact, and phrases that show an AI talking about itself.</summary>
    internal static readonly IReadOnlyList<string> Standard =
    [
        "excellent", "impressive", "exceptional", "remarkable", "disappointing", "worrying", "concerning",
        "unfortunately", "I recommend", "we recommend", "you should", "As an AI", "as a language model",
    ];

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    public string Name => CheckNames.BannedPhrases;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var fromEvidence = Standard.Where(word => IsValueIn(context.Evidence, word)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Standard.Where(word => !fromEvidence.Contains(word)).Concat(settings.BannedPhrases).Concat(context.Criterion.Values)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(phrase => Uses(context.Answer, phrase))
            .Select(static phrase => $"Uses \"{phrase}\"")];
    }

    /// <summary>
    /// The evidence gives <paramref name="word"/> as a whole value: after a field's colon, or as a quoted JSON value, e.g.
    /// <c>inclusion: Exceptional</c> or <c>"inclusion":"Exceptional"</c>. A word in a record's prose doesn't count.
    /// </summary>
    private static bool IsValueIn(string? evidence, string word)
        => !string.IsNullOrEmpty(evidence)
            && Regex.IsMatch(evidence, $@"(?:^[^:\r\n]*:[ \t]*|"":[ \t]*""){Regex.Escape(word)}(?:""|[ \t]*\r?$)",
                RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>A phrase that starts and ends with a letter or digit as whole words; any other, e.g. "**", anywhere.</summary>
    private static bool Uses(string answer, string phrase)
        => char.IsLetterOrDigit(phrase[0]) && char.IsLetterOrDigit(phrase[^1])
            ? Regex.IsMatch(answer, $@"\b{Regex.Escape(phrase)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)
            : answer.Contains(phrase, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Plain Markdown: no HTML, and no bold, which screen readers don't announce and GOV.UK style avoids.</summary>
internal sealed partial class PlainMarkdownCheck : IAnswerCheck
{
    public string Name => CheckNames.PlainMarkdown;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        List<string> problems = [];
        if (HtmlTag().IsMatch(context.Answer))
        {
            problems.Add("Has HTML");
        }

        if (Bold().IsMatch(context.Answer))
        {
            problems.Add("Has bold text");
        }

        return problems;
    }

    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(?:\s[^<>]*)?/?>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"\*\*\S(?:.*?\S)?\*\*|__\S(?:.*?\S)?__", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Bold();
}
