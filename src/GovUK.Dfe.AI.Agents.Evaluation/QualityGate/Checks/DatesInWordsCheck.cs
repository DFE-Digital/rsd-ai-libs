using System.Text.RegularExpressions;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;

/// <summary>
/// Dates and academic years are written in words, never as the records store them: "2023-03-14" as "14 March 2023",
/// and "202324" as "2023/24". The stored forms are found in the case's records, so no case has to list them; one the
/// case's <c>mustInclude</c> gives is allowed. Nothing to check when the records have no dates or years.
/// </summary>
internal sealed partial class DatesInWordsCheck : IAnswerCheck
{
    public string Name => CheckNames.DatesInWords;

    public IReadOnlyList<string>? Check(AnswerCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var storedForms = context.Records.SelectMany(static record => record.Fields)
            .SelectMany(static field => StoredDatesAndYears($"\"{field.Key}\": {TestEvidence.Text(field.Value)}"))
            .Where(stored => !context.Case.MustInclude.Any(expected => expected.Contains(stored, StringComparison.Ordinal)))
            .ToHashSet(StringComparer.Ordinal);
        if (storedForms.Count == 0)
        {
            return null;
        }

        return [.. storedForms.Where(stored => context.Answer.Contains(stored, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(static stored => $"Gives {stored} as the records store it, not in words")];
    }

    /// <summary>Every date ("2023-03-14") and academic year ("202324") in <paramref name="recordText"/>, as stored.</summary>
    private static IEnumerable<string> StoredDatesAndYears(string recordText)
        => StoredDateRegex().Matches(recordText).Concat(StoredAcademicYearRegex().Matches(recordText))
            .Select(static match => match.Groups["value"].Value);

    // Not between word boundaries: a timestamp's date ("2025-03-03T09:30:00Z") is followed by a letter, and is stored too.
    [GeneratedRegex(@"(?<![\d-])(?<value>\d{4}-\d{2}-\d{2})(?![\d-])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StoredDateRegex();

    // An academic year's value ("academic_year": "202324"), or a key in results given by year ({"202324": {...}}).
    [GeneratedRegex(@"""academic_year"":\s*""?(?<value>\d{6})""?|""(?<value>\d{6})""\s*:", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StoredAcademicYearRegex();
}
