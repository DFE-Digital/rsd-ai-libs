using Microsoft.Extensions.Logging;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

internal static partial class QualityGateLog
{
    [LoggerMessage(EventId = 7100, Level = LogLevel.Information, Message = "Quality gate run {RunId} started")]
    public static partial void RunStarted(this ILogger logger, string runId);

    [LoggerMessage(EventId = 7101, Level = LogLevel.Information,
        Message = "Testing {AgentName}: {Cases} cases and {Attacks} attacks, each run {Repeats} times")]
    public static partial void TestingAgent(this ILogger logger, string agentName, int cases, int attacks, int repeats);

    [LoggerMessage(EventId = 7102, Level = LogLevel.Error, Message = "Quality gate run {RunId} can't run: {Problem}")]
    public static partial void CantRun(this ILogger logger, string runId, string problem);

    [LoggerMessage(EventId = 7103, Level = LogLevel.Information, Message = "Quality gate run {RunId}: {AgentName} passed")]
    public static partial void AgentPassed(this ILogger logger, string runId, string agentName);

    [LoggerMessage(EventId = 7104, Level = LogLevel.Warning, Message = "Quality gate run {RunId}: {AgentName} passed, but did worse than its baseline: {Warnings}")]
    public static partial void AgentWarned(this ILogger logger, string runId, string agentName, string warnings);

    [LoggerMessage(EventId = 7105, Level = LogLevel.Error, Message = "Quality gate run {RunId}: {AgentName} failed: {Failures}")]
    public static partial void AgentFailed(this ILogger logger, string runId, string agentName, string failures);

    [LoggerMessage(EventId = 7106, Level = LogLevel.Warning, Message = "Couldn't read {AgentName}'s spec for the report's trace")]
    public static partial void SpecNotRead(this ILogger logger, Exception exception, string agentName);

    [LoggerMessage(EventId = 7107, Level = LogLevel.Information, Message = "Quality gate reports written to {Directory}")]
    public static partial void ReportsWritten(this ILogger logger, string directory);

    [LoggerMessage(EventId = 7108, Level = LogLevel.Warning, Message = "Couldn't read the baseline {Path}; comparing with none")]
    public static partial void BaselineNotRead(this ILogger logger, Exception exception, string path);
}
