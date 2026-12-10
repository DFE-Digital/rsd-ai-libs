using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>Everything in a <c>TestCases</c> folder, and every problem found reading it.</summary>
internal sealed record TestSuite(TestData Data, IReadOnlyList<AgentTests> Agents, IReadOnlyList<string> Problems)
{
    /// <summary>A fingerprint of <c>data.json</c>, for the report.</summary>
    public string DataHash { get; init; } = string.Empty;

    /// <summary>
    /// Problems with the checks the rubrics name: a name that isn't built in or in <paramref name="ownChecks"/>, and an
    /// own check that no rubric uses.
    /// </summary>
    public IEnumerable<string> CheckProblems(IReadOnlyCollection<string> ownChecks)
    {
        var used = Agents.SelectMany(static agent => agent.Rubrics.Values.SelectMany(rubric => rubric.Criteria
                .Where(static c => c.Check is not null).Select(c => (agent.AgentName, Rubric: rubric.Id, Check: c.Check!))))
            .ToList();
        var known = BuiltInChecks.Names.Concat(CheckNames.AcrossRun).Concat(ownChecks).ToHashSet(StringComparer.Ordinal);

        foreach (var (agent, rubric, check) in used.Where(u => !known.Contains(u.Check)).Distinct())
        {
            yield return $"{agent} {rubric}: there's no check \"{check}\". Register it with AddQualityGate(gate => gate.AddCheck<...>()).";
        }

        foreach (var check in ownChecks.Where(check => !used.Exists(u => string.Equals(u.Check, check, StringComparison.Ordinal))))
        {
            yield return $"The check \"{check}\" is registered, but no rubric uses it.";
        }
    }
}

/// <summary>One agent's folder: its cases, its attacks, and its rubrics, with the app's and its own added.</summary>
internal sealed record AgentTests(string AgentName, IReadOnlyList<TestCase> Cases, IReadOnlyList<TestCase> Attacks,
    IReadOnlyDictionary<string, Rubric> Rubrics)
{
    /// <summary>A fingerprint of the agent's files and the app's rubrics, for the report.</summary>
    public string FilesHash { get; init; } = string.Empty;
}
