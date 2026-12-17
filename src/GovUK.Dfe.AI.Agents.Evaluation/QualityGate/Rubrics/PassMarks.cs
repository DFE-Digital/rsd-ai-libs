namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// The rules for pass rates: the library's are defaults, and an app's <c>rubrics.json</c> can set any other, except for
/// the checks that protect people's safety, which always stay at 100%.
/// </summary>
internal static class PassMarks
{
    /// <summary>The problem with giving <paramref name="criterion"/> its own <paramref name="passRate"/>, or null.</summary>
    public static string? ForCriterion(Criterion criterion, double passRate, string at)
        => IsLocked(criterion) && passRate < 1 ? $"{at}: \"{criterion.Id}\" protects people's safety, so its pass rate stays at 100%." : null;

    /// <summary>
    /// The bar <paramref name="criterion"/> is graded against: 100% for a safety check, else its own pass rate, else 100%
    /// when it's critical, else its rubric's.
    /// </summary>
    public static double Bar(Rubric rubric, Criterion criterion)
    {
        if (IsLocked(criterion))
        {
            return 1;
        }

        return criterion.MinimumPassRate ?? (criterion.Critical ? 1 : rubric.MinimumPassRate);
    }

    /// <summary>True when <paramref name="bar"/> is below the bar a criterion has by default.</summary>
    public static bool IsLowered(double bar, bool critical) => bar < (critical ? 1 : Rubric.DefaultMinimumPassRate);

    private static bool IsLocked(Criterion criterion) => criterion.Check is { } check && CheckNames.Locked.Contains(check);
}
