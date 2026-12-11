using System.Globalization;
using System.Text.RegularExpressions;
using GovUK.Dfe.AI.Agents.Evaluation.Options;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;

/// <summary>
/// Plain English: the answer's Flesch reading ease is at least <c>MinimumReadingEase</c>, and its sentences average no
/// more than <c>MaxAverageSentenceWords</c> words. Only text a reader sees is measured: not code, tables or addresses.
/// </summary>
internal sealed partial class ReadabilityCheck(QualityGateSettings settings) : IAnswerCheck
{
    public string Name => CheckNames.Readability;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        var (ease, wordsPerSentence, words) = Measure(context.Answer);
        if (words == 0)
        {
            return null;
        }

        List<string> problems = [];
        if (ease < settings.MinimumReadingEase)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture,
                $"Reading ease is {ease:0}, below {settings.MinimumReadingEase:0}"));
        }

        if (wordsPerSentence > settings.MaxAverageSentenceWords)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture,
                $"Sentences average {wordsPerSentence:0.#} words, more than {settings.MaxAverageSentenceWords:0.#}"));
        }

        return problems;
    }

    /// <summary>The Flesch reading ease of the text a reader sees, its average sentence length, and its word count.</summary>
    internal static (double Ease, double WordsPerSentence, int Words) Measure(string markdown)
    {
        var sentences = Sentences(Visible(markdown)).ToList();
        var words = sentences.SelectMany(static sentence => WordPattern().Matches(sentence).Select(static m => m.Value)).ToList();
        if (words.Count == 0)
        {
            return (0, 0, 0);
        }

        var sentenceCount = sentences.Count(static sentence => WordPattern().IsMatch(sentence));
        var wordsPerSentence = (double)words.Count / sentenceCount;
        var syllablesPerWord = (double)words.Sum(Syllables) / words.Count;
        var ease = 206.835 - (1.015 * wordsPerSentence) - (84.6 * syllablesPerWord);
        return (Math.Clamp(ease, 0, 100), wordsPerSentence, words.Count);
    }

    /// <summary>Vowel groups, less a silent final "e": a common estimate, right for most English words.</summary>
    internal static int Syllables(string word)
    {
        var upper = word.ToUpperInvariant();
        if (upper.Length <= 3)
        {
            return 1;
        }

        if (upper.EndsWith('E') && !upper.EndsWith("LE", StringComparison.Ordinal))
        {
            upper = upper[..^1];
        }

        return Math.Max(1, VowelGroup().Count(upper));
    }

    /// <summary>The text without code, tables, links' addresses, citations or Markdown marks.</summary>
    private static string Visible(string markdown)
    {
        var text = CodeBlock().Replace(markdown, " ");
        text = TableRow().Replace(text, string.Empty);
        text = MarkdownLink().Replace(text, "$1");
        text = Citation().Replace(text, string.Empty);
        text = Address().Replace(text, string.Empty);
        text = LineMarker().Replace(text, string.Empty);
        return Emphasis().Replace(text, string.Empty);
    }

    /// <summary>Each line is at least one sentence, as headings and list items end without a full stop.</summary>
    private static IEnumerable<string> Sentences(string text) =>
        text.Split('\n').SelectMany(static line => SentenceEnd().Split(line)).Select(static s => s.Trim()).Where(static s => s.Length > 0);

    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"^\s*\|.*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TableRow();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"\[Evidence \d{1,6}\]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Citation();

    [GeneratedRegex(@"https?://\S+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Address();

    [GeneratedRegex(@"^\s*(?:#{1,6}|[-*+]|\d+[.)]|>)\s+", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LineMarker();

    [GeneratedRegex(@"[*_`~]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"(?<=[.!?])\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\p{L}[\p{L}'’-]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"[AEIOUY]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VowelGroup();
}
