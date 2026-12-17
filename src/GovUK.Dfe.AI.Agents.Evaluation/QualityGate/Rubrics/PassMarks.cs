namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// The rules for setting a pass rate in <c>rubrics.json</c>: a team can raise one, or lower one down to its floor; the
/// checks that protect people's safety stay at 100%.
/// </summary>
internal static class PassMarks
{
    /// <summary>The problem with giving a rubric <paramref name="passRate"/> when it has <paramref name="current"/>, or null.</summary>
    public static string? ForRubric(double passRate, string at)
        => Problem(passRate, Rubric.LowestPassRate, at);

    /// <summary>The problem with giving <paramref name="criterion"/> its own <paramref name="passRate"/>, or null.</summary>
    public static string? ForCriterion(Criterion criterion, double passRate, string at)
    {
        if (criterion.Check is { } check && CheckNames.Locked.Contains(check))
        {
            return passRate < 1 ? $"{at}: \"{criterion.Id}\" protects people's safety, so its pass rate stays at 100%." : null;
        }

        var lowest = criterion.Critical ? Rubric.LowestCriticalPassRate : Rubric.LowestPassRate;
        return Problem(passRate, lowest, at);
    }

    /// <summary>True when <paramref name="bar"/> is below the bar a criterion has by default.</summary>
    public static bool IsLowered(double bar, bool critical) => bar < (critical ? 1 : Rubric.DefaultMinimumPassRate);

    private static string? Problem(double passRate, double lowest, string at)
        => passRate < lowest ? $"{at}: minimumPassRate can't be lowered below {Percent(lowest)}." : null;

    private static string Percent(double share) => Running.QualityGateReports.Percent(share);
}
