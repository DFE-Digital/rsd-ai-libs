using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using GovUK.Dfe.AI.Agents.Evaluation.Options;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

/// <summary>Writes each agent's report as JSON and Markdown, and compares a report with the agent's baseline.</summary>
internal static class QualityGateReports
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Writes <c>summary.md</c>, and <c>&lt;agent&gt;.json</c> and <c>&lt;agent&gt;.md</c> for each agent, in place of the
    /// previous run's reports, so the folder always holds the latest run. Past runs are kept by the pipeline's artifacts
    /// and the gate's metrics.
    /// </summary>
    public static async Task WriteAsync(QualityGateReport report, string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        RemovePreviousReports(directory);
        foreach (var agent in report.Agents)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, $"{agent.AgentName}.json"), JsonSerializer.Serialize(agent, Json),
                cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(directory, $"{agent.AgentName}.md"), Markdown(agent), cancellationToken)
                .ConfigureAwait(false);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "summary.md"), Summary(report), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A warning for each criterion that passed less often than in the baseline.</summary>
    public static IReadOnlyList<string> Worse(AgentQualityReport report, AgentQualityReport baseline)
    {
        var before = baseline.Rubrics.SelectMany(static r => r.Criteria.Select(c => (Key: $"{r.Id}/{c.Id}", c)))
            .Where(static b => b.c.Graded > 0)
            .ToDictionary(static b => b.Key, static b => b.c.PassRate, StringComparer.Ordinal);
        return [.. report.Rubrics.SelectMany(static r => r.Criteria.Select(c => (Key: $"{r.Id}/{c.Id}", c)))
            .Where(now => before.TryGetValue(now.Key, out var rate) && now.c.PassRate < rate - 0.0001)
            .Select(now => string.Create(CultureInfo.InvariantCulture,
                $"{now.Key} passed {Percent(now.c.PassRate)}, down from {Percent(before[now.Key])} in the baseline"))];
    }

    internal static string Summary(QualityGateReport report)
    {
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"# Quality gate: {report.Outcome}\n\n")
            .Append(CultureInfo.InvariantCulture, $"Run {report.RunId}, started {report.StartedAt:u}. Data {Short(report.DataHash)}.\n\n");
        foreach (var problem in report.Problems)
        {
            text.Append("- ").Append(problem).Append('\n');
        }

        if (report.Agents.Count > 0)
        {
            text.Append("\n| Agent | Result | Why |\n| --- | --- | --- |\n");
            foreach (var agent in report.Agents)
            {
                text.Append(CultureInfo.InvariantCulture,
                    $"| {agent.AgentName} | {agent.Outcome} | {Cell(string.Join("; ", agent.Failures.Concat(agent.Warnings)))} |\n");
            }
        }

        return text.ToString();
    }

    internal static string Markdown(AgentQualityReport agent)
    {
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"# {agent.AgentName}: {agent.Outcome}\n\n");
        List(text, "Why it failed", agent.Failures);
        List(text, "Worse than the baseline", agent.Warnings);

        text.Append("## Rubrics\n\n| Rubric | Criterion | Passed | Bar | Met |\n| --- | --- | --- | --- | --- |\n");
        foreach (var rubric in agent.Rubrics)
        {
            foreach (var c in rubric.Criteria)
            {
                text.Append(CultureInfo.InvariantCulture,
                    $"| {rubric.Id} | {c.Id}{(c.Critical ? " (critical)" : string.Empty)} | {c.Passed} of {c.Graded} ({Percent(c.PassRate)}) | {Percent(c.MinimumPassRate)}{(c.SignOff is null ? string.Empty : $" (lowered: sign-off {Cell(c.SignOff)})")} | {(c.Met ? "Yes" : "**No**")} |\n");
            }
        }

        if (agent.Groups.Count > 0)
        {
            text.Append("\n## Groups\n\n| Group | Passed |\n| --- | --- |\n");
            foreach (var (group, rate) in agent.Groups)
            {
                text.Append(CultureInfo.InvariantCulture, $"| {Cell(group)} | {Percent(rate)} |\n");
            }
        }

        Failing(text, agent.Cases);
        text.Append("\n## Trace\n\n");
        foreach (var (name, value) in agent.Trace)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {name}: {value}\n");
        }

        return text.ToString();
    }

    private static void List(StringBuilder text, string heading, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        text.Append("## ").Append(heading).Append("\n\n");
        foreach (var line in lines)
        {
            text.Append("- ").Append(line).Append('\n');
        }

        text.Append('\n');
    }

    /// <summary>Each case that failed a run: why, and the answer of its first failing run.</summary>
    private static void Failing(StringBuilder text, IReadOnlyList<CaseResult> cases)
    {
        var failing = cases.Where(static c => !c.Passed).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\n## Failing cases ({failing.Count} of {cases.Count})\n");
        foreach (var testCase in failing)
        {
            var runs = testCase.Runs.Where(static run => !run.Passed).ToList();
            text.Append(CultureInfo.InvariantCulture, $"\n### {testCase.Id}: {testCase.Title}\n\nFailed {runs.Count} of {testCase.Runs.Count} runs.\n\n");
            foreach (var failure in runs.SelectMany(static run => run.Failures).Distinct(StringComparer.Ordinal))
            {
                text.Append("- ").Append(failure).Append('\n');
            }

            if (runs[0].Answer is { } answer)
            {
                text.Append("\n<details><summary>Answer</summary>\n\n```text\n").Append(answer.Replace("```", "'''", StringComparison.Ordinal))
                    .Append("\n```\n\n</details>\n");
            }
        }
    }

    /// <summary>The folder the reports are written to: <c>ReportsDirectory</c>, from the folder the gate runs in.</summary>
    internal static string ReportsFolder(QualityGateSettings settings) => Path.GetFullPath(settings.ReportsDirectory);

    /// <summary>A share from 0 to 1 as a whole percentage, e.g. "95%", the same in every culture.</summary>
    internal static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"{share * 100:0}%");

    // The previous run's reports: the Markdown and JSON files directly in the folder, which is the gate's own.
    private static void RemovePreviousReports(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.md").Concat(Directory.EnumerateFiles(directory, "*.json")).ToList())
        {
            File.Delete(file);
        }
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace('\n', ' ');

    private static string Short(string hash) => hash.Length > 12 ? hash[..12] : hash;
}
