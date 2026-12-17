namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// The rules for setting a pass rate in <c>rubrics.json</c>: anyone can raise one; lowering one needs a sign-off and
/// can't go below the floor; the checks that protect people's safety stay at 100%.
/// </summary>
internal static class PassMarks
{
    /// <summary>The problem with giving a rubric <paramref name="passRate"/> when it has <paramref name="current"/>, or null.</summary>
    public static string? ForRubric(double passRate, double current, string? signOff, string at)
        => Problem(passRate, current, Rubric.LowestPassRate, signOff, at);

    /// <summary>The problem with giving <paramref name="criterion"/> its own <paramref name="passRate"/>, or null.</summary>
    public static string? ForCriterion(Criterion criterion, double passRate, string? signOff, string at)
    {
        if (criterion.Check is { } check && CheckNames.Locked.Contains(check))
        {
            return passRate < 1 ? $"{at}: \"{criterion.Id}\" protects people's safety, so its pass rate stays at 100%." : null;
        }

        var current = criterion.MinimumPassRate ?? (criterion.Critical ? 1 : Rubric.DefaultMinimumPassRate);
        var lowest = criterion.Critical ? Rubric.LowestCriticalPassRate : Rubric.LowestPassRate;
        return Problem(passRate, current, lowest, signOff, at);
    }

    /// <summary>
    /// The sign-off a lowered pass rate carries: the one given when <paramref name="passRate"/> lowers it, otherwise the
    /// one it had while it stays below <paramref name="normal"/>.
    /// </summary>
    public static string? SignOff(double passRate, double current, double normal, string? given, string? had)
    {
        if (passRate < current)
        {
            return given;
        }

        return passRate < normal ? had : null;
    }

    private static string? Problem(double passRate, double current, double lowest, string? signOff, string at)
    {
        if (passRate >= current)
        {
            return null;
        }

        if (passRate < lowest)
        {
            return $"{at}: minimumPassRate can't be lowered below {Percent(lowest)}.";
        }

        return signOff is null
            ? $"{at}: minimumPassRate can be lowered below {Percent(current)} only with a \"signOff\", the id of a sign-off in Governance/approvals.json."
            : null;
    }

    private static string Percent(double share) => Running.QualityGateReports.Percent(share);
}
