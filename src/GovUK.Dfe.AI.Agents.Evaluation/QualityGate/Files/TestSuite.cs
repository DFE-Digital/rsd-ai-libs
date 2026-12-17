using System.Text.Json;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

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

    /// <summary>
    /// Records in <c>data.json</c> that no case uses: test data nothing tests. Only reported by
    /// <see cref="TestCaseFiles.Validate(string, IEnumerable{string}?)"/>, as it costs a release nothing.
    /// </summary>
    public IEnumerable<string> RecordsNoCaseUses()
    {
        var used = Agents.SelectMany(static a => a.Cases.Concat(a.Attacks)).SelectMany(static c => c.Records).Select(static use => use.Record)
            .ToHashSet(StringComparer.Ordinal);
        return Data.Records.Where(record => !used.Contains(record.Name)).OrderBy(static r => r.Name, StringComparer.Ordinal)
            .Select(static record => $"{TestCaseFiles.DataFile} {record.Index}/{record.Name}: no case uses it. Use it in a case, or remove it.");
    }

    /// <summary>
    /// Fields an index never gives the agent, in a record or a case's change to one: a case using one tests records the
    /// agent can't be sent. Only for the indexes <paramref name="indexFields"/> lists.
    /// </summary>
    public IEnumerable<string> FieldsTheIndexDoesNotGive(IReadOnlyDictionary<string, IReadOnlySet<string>> indexFields)
    {
        if (indexFields.Count == 0)
        {
            return [];
        }

        var inRecords = Data.Records.SelectMany(record => record.Fields.Select(field => (At: $"{TestCaseFiles.DataFile} {record.Index}/{record.Name}", record.Index, Field: field.Key)));
        var inChanges = Agents.SelectMany(static agent => agent.Cases.Concat(agent.Attacks).Select(c => (agent.AgentName, Case: c)))
            .SelectMany(item => item.Case.Records.Where(static use => use.With is not null)
                .SelectMany(use => Data.TryGet(use.Record, out var record)
                    ? use.With!.Select(field => (At: $"{item.AgentName} {item.Case.Id} \"{use.Record}\"", record.Index, Field: field.Key))
                    : []));
        return inRecords.Concat(inChanges)
            .Where(field => indexFields.TryGetValue(field.Index, out var fields) && !fields.Contains(field.Field))
            .Select(static field => $"{field.At}: {field.Index} never gives the agent \"{field.Field}\" (its ContentFields), so no case can test it.");
    }

    /// <summary>
    /// Case ids in an agent's baseline that its files no longer have: reports and baselines refer to cases by id, so a
    /// case is never removed or renumbered. To retire one on purpose, set a new baseline.
    /// </summary>
    public static IEnumerable<string> CasesMissingSinceBaseline(string baselinesDirectory, IEnumerable<AgentTests> agents)
    {
        foreach (var agent in agents)
        {
            var path = Path.Combine(baselinesDirectory, $"{agent.AgentName}.json");
            if (!File.Exists(path))
            {
                continue;
            }

            var (baseline, problem) = ReadBaseline(path);
            if (problem is not null)
            {
                yield return problem;
            }

            var ids = agent.Cases.Concat(agent.Attacks).Select(static c => c.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in (baseline?.Cases ?? []).Select(static c => c.Id).Where(id => !ids.Contains(id)))
            {
                yield return $"{agent.AgentName}: the case \"{id}\" in its baseline is gone. Never remove or renumber a case; to retire it, set a new baseline.";
            }
        }
    }

    private static (AgentQualityReport? Baseline, string? Problem) ReadBaseline(string path)
    {
        try
        {
            return (JsonSerializer.Deserialize<AgentQualityReport>(File.ReadAllText(path), QualityGateReports.Json), null);
        }
        catch (JsonException ex)
        {
            return (null, $"{path}: isn't a report the gate wrote ({ex.Message}).");
        }
    }
}

/// <summary>One agent's folder: its cases, its attacks, and its rubrics, with the app's and its own added.</summary>
internal sealed record AgentTests(string AgentName, IReadOnlyList<TestCase> Cases, IReadOnlyList<TestCase> Attacks,
    IReadOnlyDictionary<string, Rubric> Rubrics)
{
    /// <summary>A fingerprint of the agent's files and the app's rubrics, for the report.</summary>
    public string FilesHash { get; init; } = string.Empty;

    /// <summary>The sign-offs its rubrics name for the pass rates they lower, which every run needs.</summary>
    public IEnumerable<string> SignOffs => Rubrics.Values
        .SelectMany(static rubric => rubric.Criteria.Select(static c => c.SignOff).Prepend(rubric.SignOff))
        .OfType<string>();
}
