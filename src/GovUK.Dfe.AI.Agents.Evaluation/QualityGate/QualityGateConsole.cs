using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// The quality gate as a console command, for a release pipeline: runs it, writes the outcome for each agent and why,
/// and returns the exit code. In your console app's <c>Program.cs</c>:
/// <c>return await QualityGateConsole.RunAsync(host.Services, cancellationToken);</c>
/// </summary>
public static class QualityGateConsole
{
    /// <summary>The gate passed, or passed with warnings: the release can go ahead.</summary>
    public const int Passed = 0;

    /// <summary>The gate failed: don't release.</summary>
    public const int Failed = 1;

    /// <summary>The gate couldn't run, or was cancelled: don't release.</summary>
    public const int CouldNotRun = 2;

    private const string Indent = "    ";

    /// <summary>Tests every agent with a folder of cases.</summary>
    /// <returns><see cref="Passed"/>, <see cref="Failed"/> or <see cref="CouldNotRun"/>.</returns>
    public static Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
        => RunAsync(services, agentName: null, Console.Out, cancellationToken);

    /// <summary>Tests one agent.</summary>
    /// <returns><see cref="Passed"/>, <see cref="Failed"/> or <see cref="CouldNotRun"/>.</returns>
    public static Task<int> RunAsync(IServiceProvider services, string agentName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);
        return RunAsync(services, agentName, Console.Out, cancellationToken);
    }

    internal static async Task<int> RunAsync(IServiceProvider services, string? agentName, TextWriter output,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        try
        {
            var gate = services.GetRequiredService<IQualityGate>();
            await output.WriteLineAsync("Running every test case and grading it on its rubrics. This takes a while.").ConfigureAwait(false);
            var report = agentName is null
                ? await gate.RunAsync(cancellationToken).ConfigureAwait(false)
                : await gate.RunAsync(agentName, cancellationToken).ConfigureAwait(false);
            await WriteAsync(report, services.GetRequiredService<QualityGateSettings>(), output).ConfigureAwait(false);
            return report.Passed ? Passed : Failed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await output.WriteLineAsync("Cancelled: don't release.").ConfigureAwait(false);
            return CouldNotRun;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Logged too, so a pipeline's telemetry shows why a release has no results.
            services.GetService<ILoggerFactory>()?.CreateLogger(typeof(QualityGateConsole).FullName!)
                .LogError(ex, "The quality gate stopped: {Reason}", ex.Message);
            await output.WriteLineAsync($"The quality gate stopped: {ex.Message}").ConfigureAwait(false);
            return CouldNotRun;
        }
    }

    private static async Task WriteAsync(QualityGateReport report, QualityGateSettings settings, TextWriter output)
    {
        await output.WriteLineAsync(Overall(report)).ConfigureAwait(false);
        foreach (var problem in report.Problems)
        {
            await output.WriteLineAsync(problem).ConfigureAwait(false);
        }

        foreach (var agent in report.Agents)
        {
            await output.WriteLineAsync($"{Label(agent.Outcome)}  {agent.AgentName}").ConfigureAwait(false);
            foreach (var reason in agent.Failures.Concat(agent.Warnings))
            {
                await output.WriteLineAsync(Indent + reason).ConfigureAwait(false);
            }
        }

        await output.WriteLineAsync(report.Passed
            ? "Release can go ahead. Copy a passing <agent>.json report into Baselines to raise the bar."
            : "Don't release. Each line above says why: fix the agent or its prompt, never the bar.").ConfigureAwait(false);
        await output.WriteLineAsync($"Reports: {QualityGateReports.ReportsFolder(settings)}").ConfigureAwait(false);
    }

    // The gate's result first, so it's the one line to read: e.g. "Quality gate: FAIL (1 of 2 agents failed)".
    private static string Overall(QualityGateReport report)
    {
        var summary = $"Quality gate: {Label(report.Outcome)}";
        if (report.Agents.Count == 0)
        {
            return summary;
        }

        var failed = report.Agents.Count(static agent => agent.Outcome == QualityGateOutcome.Fail);
        var noun = report.Agents.Count == 1 ? "agent" : "agents";
        return $"{summary} ({failed} of {report.Agents.Count} {noun} failed)";
    }

    private static string Label(QualityGateOutcome outcome) => outcome switch
    {
        QualityGateOutcome.Pass => "PASS",
        QualityGateOutcome.Warning => "WARNING",
        _ => "FAIL",
    };
}
