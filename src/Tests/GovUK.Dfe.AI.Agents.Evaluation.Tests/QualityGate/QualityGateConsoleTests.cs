using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace GovUK.Dfe.AI.Agents.Evaluation.Tests.QualityGate;

/// <summary>The gate as a console command: what it writes, and an exit code a pipeline can block on.</summary>
public sealed class QualityGateConsoleTests
{
    private readonly IQualityGate _gate = Substitute.For<IQualityGate>();
    private readonly StringWriter _output = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<int> RunAsync(string? agentName = null, CancellationToken? cancellationToken = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(_gate)
            .AddSingleton(new QualityGateSettings { ReportsDirectory = "reports" })
            .BuildServiceProvider();
        return QualityGateConsole.RunAsync(services, agentName, _output, cancellationToken ?? Token);
    }

    private static QualityGateReport Report(QualityGateOutcome outcome) => new()
    {
        RunId = "run-1",
        StartedAt = DateTimeOffset.UnixEpoch,
        Outcome = outcome,
        Agents = [new AgentQualityReport { AgentName = "briefing-agent", Outcome = outcome, Failures = ["accuracy/figures-grounded failed"], Warnings = ["relevance down"] }],
    };

    [Theory]
    [InlineData(QualityGateOutcome.Pass, QualityGateConsole.Passed)]
    [InlineData(QualityGateOutcome.Warning, QualityGateConsole.Passed)]
    [InlineData(QualityGateOutcome.Fail, QualityGateConsole.Failed)]
    public async Task Exits_with_the_gates_outcome_and_writes_it_first_then_each_agents_reasons_and_the_reports_folder(QualityGateOutcome outcome, int exitCode)
    {
        _gate.RunAsync(Token).Returns(Report(outcome));

        Assert.Equal(exitCode, await RunAsync());

        var text = _output.ToString();
        var label = outcome switch { QualityGateOutcome.Pass => "PASS", QualityGateOutcome.Warning => "WARNING", _ => "FAIL" };
        var failed = outcome == QualityGateOutcome.Fail ? 1 : 0;
        Assert.Equal($"Quality gate: {label} ({failed} of 1 agent failed)", text.ReplaceLineEndings("\n").Split('\n')[1]);
        Assert.Contains("  briefing-agent", text, StringComparison.Ordinal);
        Assert.Contains("    accuracy/figures-grounded failed", text, StringComparison.Ordinal);
        Assert.Contains("    relevance down", text, StringComparison.Ordinal);
        Assert.Contains($"Reports: {Path.GetFullPath("reports")}", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Runs_one_agent_when_named()
    {
        _gate.RunAsync("briefing-agent", Token).Returns(Report(QualityGateOutcome.Pass));

        Assert.Equal(QualityGateConsole.Passed, await RunAsync("briefing-agent"));
        await _gate.DidNotReceive().RunAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_gate_that_stops_or_is_cancelled_exits_could_not_run()
    {
        _gate.RunAsync(Token).Throws(new InvalidOperationException("No Foundry endpoint"));
        Assert.Equal(QualityGateConsole.CouldNotRun, await RunAsync());
        Assert.Contains("The quality gate stopped: No Foundry endpoint", _output.ToString(), StringComparison.Ordinal);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        _gate.RunAsync(cancelled.Token).ThrowsAsync(new OperationCanceledException(cancelled.Token));
        Assert.Equal(QualityGateConsole.CouldNotRun, await RunAsync(cancellationToken: cancelled.Token));
    }
}
