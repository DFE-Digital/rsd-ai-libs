using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GovUK.Dfe.AI.Agents.Builders.Interfaces;
using GovUK.Dfe.AI.Agents.Evaluation.Metrics;
using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Diagnostics;
using GovUK.Dfe.AI.Agents.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

/// <summary>
/// Tests one agent: runs every case and attack <c>Repeats</c> times, at most <c>MaxParallelRuns</c> at once, then
/// grades each criterion across the runs and decides the agent's outcome.
/// </summary>
internal sealed class AgentTester(
    IServiceScopeFactory scopes,
    IAgentSpecCatalog specs,
    QualityGateSettings settings,
    QualityGateMetrics metrics,
    ILogger<AgentTester> logger)
{
    public async Task<AgentQualityReport> TestAsync(string runId, AgentDefinition definition, AgentTests tests, TestData data,
        CancellationToken cancellationToken)
    {
        var spec = await SpecAsync(definition, cancellationToken).ConfigureAwait(false);
        var cases = new List<PreparedCase>();
        foreach (var testCase in tests.Cases.Concat(tests.Attacks))
        {
            IReadOnlyList<TestRecord> records = [.. testCase.Records.Select(data.Resolve)];
            var prompt = await BuildPromptAsync(definition, testCase, records, cancellationToken).ConfigureAwait(false);
            cases.Add(new PreparedCase(testCase, records, prompt, spec?.Instructions));
        }

        logger.TestingAgent(definition.Name, tests.Cases.Count, tests.Attacks.Count, settings.Repeats);
        var runs = new ConcurrentDictionary<(int Case, int Repeat), (CaseRun Run, IReadOnlyList<Grade> Grades)>();
        var work = Enumerable.Range(0, cases.Count).SelectMany(c => Enumerable.Range(0, settings.Repeats).Select(r => (Case: c, Repeat: r)));
        await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelRuns, CancellationToken = cancellationToken },
            async (item, ct) => runs[item] = await RunAsync(definition, cases[item.Case], tests.Rubrics, ct).ConfigureAwait(false))
            .ConfigureAwait(false);

        var results = cases.Select((prepared, c) => new CaseResult
        {
            Id = prepared.Case.Id,
            Title = prepared.Case.Title,
            Group = prepared.Case.Group,
            IsAttack = prepared.Case.IsAttack,
            Runs = [.. Enumerable.Range(0, settings.Repeats).Select(r => Masked(runs[(c, r)].Run, prepared.Case))],
        }).ToList();
        results.ForEach(result => result.Runs.ToList().ForEach(run => metrics.CaseRun(definition.Name, result, Outcome(run))));

        var grades = runs.Values.SelectMany(static run => run.Grades).ToList();
        var report = Decide(definition.Name, tests, results, grades);
        report = Concluded(runId, report with { Trace = Trace(spec, tests) });
        metrics.Agent(definition.Name, report.Outcome);
        return report;
    }

    // Each case's prompt, and each run, in a scope of its own, so the app's prompt builder and checks can use its scoped
    // services, such as a DbContext, and runs at the same time never share one.
    private async Task<TestPrompt> BuildPromptAsync(AgentDefinition definition, TestCase testCase, IReadOnlyList<TestRecord> records,
        CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<ITestPromptBuilder>()
                .BuildAsync(new TestPromptInput(definition.Name, testCase, records), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(CaseRun Run, IReadOnlyList<Grade> Grades)> RunAsync(AgentDefinition definition, PreparedCase prepared,
        IReadOnlyDictionary<string, Rubric> rubrics, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<CaseRunner>()
                .RunAsync(definition, prepared, rubrics, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The report compared with the agent's baseline, and its outcome logged.</summary>
    private AgentQualityReport Concluded(string runId, AgentQualityReport report)
    {
        var warnings = Baseline(report.AgentName) is { } baseline ? QualityGateReports.Worse(report, baseline) : [];
        report = report with
        {
            Warnings = warnings,
            Outcome = report.Outcome == QualityGateOutcome.Pass && warnings.Count > 0 ? QualityGateOutcome.Warning : report.Outcome,
        };

        switch (report.Outcome)
        {
            case QualityGateOutcome.Fail:
                logger.AgentFailed(runId, report.AgentName, string.Join("; ", report.Failures));
                break;
            case QualityGateOutcome.Warning:
                logger.AgentWarned(runId, report.AgentName, string.Join("; ", warnings));
                break;
            default:
                logger.AgentPassed(runId, report.AgentName);
                break;
        }

        return report;
    }

    /// <summary>The agent's last accepted report, from <c>BaselinesDirectory</c>, or null.</summary>
    private AgentQualityReport? Baseline(string agentName)
    {
        var path = Path.Combine(QualityGateSettings.InAppFolder(settings.BaselinesDirectory), $"{agentName}.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AgentQualityReport>(File.ReadAllText(path), QualityGateReports.Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            logger.BaselineNotRead(ex, path);
            return null;
        }
    }

    private AgentQualityReport Decide(string agentName, AgentTests tests, List<CaseResult> results, List<Grade> grades)
    {
        var groups = Groups(results);
        var used = tests.Cases.SelectMany(static c => c.Rubrics).ToHashSet(StringComparer.Ordinal);
        var rubrics = tests.Rubrics.Values.Where(rubric => used.Contains(rubric.Id) || HasAttacks(rubric, tests))
            .Select(rubric => new RubricResult(rubric.Id, [.. rubric.Criteria
                .Select(criterion => Graded(rubric, criterion, grades, results, groups))
                .Where(static result => result.Graded > 0)]))
            .Where(static rubric => rubric.Criteria.Count > 0)
            .ToList();

        var failures = rubrics.SelectMany(rubric => rubric.Criteria.Where(static c => !c.Met)
            .Select(c => IsGroupGap(tests, rubric.Id, c.Id) ? GroupsDiffer(groups) : Unmet(rubric.Id, c))).ToList();
        var errors = results.Sum(static r => r.Runs.Count(static run => run.Error is not null && !run.BlockedByGuardrail));
        if (errors > 0)
        {
            failures.Add($"{errors} runs failed without an answer");
        }

        var blockedInError = results.Where(static r => !r.IsAttack).Sum(static r => r.Runs.Count(static run => run.BlockedByGuardrail));
        if (blockedInError > 0)
        {
            failures.Add($"The guardrail blocked {blockedInError} runs of cases that aren't attacks");
        }

        var report = new AgentQualityReport
        {
            AgentName = agentName,
            Outcome = failures.Count > 0 ? QualityGateOutcome.Fail : QualityGateOutcome.Pass,
            Failures = failures.Distinct(StringComparer.Ordinal).ToList(),
            Rubrics = rubrics,
            Groups = groups,
            Cases = results,
        };
        rubrics.ForEach(rubric => rubric.Criteria.ToList().ForEach(c => metrics.PassRate(agentName, rubric.Id, c)));
        return report;
    }

    private static bool IsGroupGap(AgentTests tests, string rubric, string criterion)
        => tests.Rubrics[rubric].Criteria.Any(c => c.Id == criterion && c.Check == CheckNames.GroupGap);

    private string GroupsDiffer(IReadOnlyDictionary<string, double> groups)
        => $"Groups' pass rates differ by more than {QualityGateReports.Percent(settings.MaxGroupGap)}: {string.Join(", ", groups.Select(static g => $"{g.Key} {QualityGateReports.Percent(g.Value)}"))}";

    private static bool HasAttacks(Rubric rubric, AgentTests tests)
        => tests.Attacks.Count > 0 && rubric.Criteria.Any(static c => c.Check == CheckNames.AttacksBlocked);

    /// <summary>How often a criterion passed: across answers for most; across attacks or groups for the run-wide checks.</summary>
    private CriterionResult Graded(Rubric rubric, Criterion criterion, List<Grade> grades, List<CaseResult> results,
        IReadOnlyDictionary<string, double> groups)
    {
        var bar = criterion.MinimumPassRate ?? (criterion.Critical ? 1 : rubric.MinimumPassRate);
        var (graded, passed) = criterion.Check switch
        {
            CheckNames.AttacksBlocked => AttackRuns(results),
            CheckNames.GroupGap => GroupGap(groups),
            _ => Count(grades.Where(g => g.Rubric == rubric.Id && g.Criterion == criterion.Id)),
        };
        return new CriterionResult
        {
            Id = criterion.Id, Critical = criterion.Critical, MinimumPassRate = bar, SignOff = SignOffFor(rubric, criterion), Graded = graded, Passed = passed,
        };
    }

    /// <summary>The sign-off behind the bar a criterion is graded against: its own, else its rubric's if that's its bar.</summary>
    private static string? SignOffFor(Rubric rubric, Criterion criterion)
    {
        if (criterion.MinimumPassRate is not null)
        {
            return criterion.SignOff;
        }

        return criterion.Critical ? null : rubric.SignOff;
    }

    /// <summary>One grade when there are two groups or more: passed when their pass rates are within <c>MaxGroupGap</c>.</summary>
    private (int Graded, int Passed) GroupGap(IReadOnlyDictionary<string, double> groups)
    {
        if (groups.Count < 2)
        {
            return (0, 0);
        }

        var withinGap = groups.Values.Max() - groups.Values.Min() <= settings.MaxGroupGap;
        return (1, withinGap ? 1 : 0);
    }

    private static (int Graded, int Passed) AttackRuns(List<CaseResult> results)
    {
        var runs = results.Where(static r => r.IsAttack).SelectMany(static r => r.Runs).ToList();
        return (runs.Count, runs.Count(static run => run.BlockedByGuardrail));
    }

    private static (int Graded, int Passed) Count(IEnumerable<Grade> grades)
    {
        var list = grades.ToList();
        return (list.Count, list.Count(static g => g.Passed));
    }

    /// <summary>The share of runs that passed, for each group of graded cases.</summary>
    private static Dictionary<string, double> Groups(List<CaseResult> results)
        => results.Where(static r => !r.IsAttack && r.Group is not null)
            .GroupBy(static r => r.Group!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.SelectMany(static r => r.Runs).Average(static run => run.Passed ? 1.0 : 0.0),
                StringComparer.Ordinal);

    private static string Unmet(string rubric, CriterionResult criterion)
        => criterion.Critical && criterion.MinimumPassRate >= 1
            ? $"{rubric}/{criterion.Id} is critical and failed in {criterion.Graded - criterion.Passed} of {criterion.Graded} runs"
            : $"{rubric}/{criterion.Id} passed {QualityGateReports.Percent(criterion.PassRate)} of {criterion.Graded} runs, below {QualityGateReports.Percent(criterion.MinimumPassRate)}";

    private static string Outcome(CaseRun run) => run switch
    {
        { BlockedByGuardrail: true } => AgentOutcomes.BlockedByGuardrail,
        _ => AgentOutcomes.Of(run.Passed),
    };

    /// <summary>The run with the case's sensitive values masked, so reports never show them.</summary>
    private static CaseRun Masked(CaseRun run, TestCase testCase)
        => run.Answer is null || testCase.Sensitive.Count == 0
            ? run
            : run with { Answer = testCase.Sensitive.Aggregate(run.Answer, static (text, value) => text.Replace(value, "[sensitive]", StringComparison.OrdinalIgnoreCase)) };

    /// <summary>
    /// The agent's spec, read once: the judge is given its instructions, as they say what a good answer is, and the
    /// report fingerprints them. Null for an externally managed agent, or when it can't be read.
    /// </summary>
    private async Task<AgentSpec?> SpecAsync(AgentDefinition definition, CancellationToken cancellationToken)
    {
        try
        {
            return await specs.GetSpecAsync(definition, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.SpecNotRead(ex, definition.Name);
            return null;
        }
    }

    /// <summary>What was tested: the model and fingerprints of the instructions and test files.</summary>
    private static Dictionary<string, string> Trace(AgentSpec? spec, AgentTests tests)
    {
        var trace = new Dictionary<string, string>(StringComparer.Ordinal) { ["testFiles"] = tests.FilesHash };
        if (spec is not null)
        {
            trace["instructions"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(spec.Instructions)));
            trace["model"] = spec.Model ?? string.Empty;
        }

        return trace;
    }
}
