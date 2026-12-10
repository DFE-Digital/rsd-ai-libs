using Azure.AI.Extensions.OpenAI;
using GovUK.Dfe.AI.Agents.Builders;
using GovUK.Dfe.AI.Agents.Diagnostics.Interfaces;
using GovUK.Dfe.AI.Agents.Evaluation.Clients;
using GovUK.Dfe.AI.Agents.Evaluation.Metrics;
using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Checks;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Judging;
using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;
using GovUK.Dfe.AI.Agents.Extensibility;
using GovUK.Dfe.AI.Agents.Extensibility.Interfaces;
using GovUK.Dfe.AI.Agents.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

// In Microsoft.Extensions.DependencyInjection, as Microsoft recommends for libraries' Add... methods.
namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Adds the quality gate to <c>AddAgents</c>, set up under <c>AiAgents:Evaluation:QualityGate</c>.</summary>
public static class QualityGateExtensions
{
    private const string EvaluationSection = "Evaluation";
    private const string QualityGateSection = "QualityGate";

    /// <summary>The judge agent's name, when the judge runs as an agent.</summary>
    internal const string JudgePurpose = "quality-gate";

    /// <summary>
    /// Adds <see cref="IQualityGate"/>: it tests the agents against the cases in <c>TestCases</c>, grades each answer on its
    /// rubrics with checks in code and the judge model (<c>AiAgents:Evaluation:JudgeModel</c>, default
    /// <c>Foundry:DefaultModel</c>), and decides whether they can be released.
    /// </summary>
    /// <param name="configure">Adds your own checks and prompt builder.</param>
    public static AgentsBuilder AddQualityGate(this AgentsBuilder agents, Action<QualityGateBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(agents);

        var builder = new QualityGateBuilder(agents.Services);
        configure?.Invoke(builder);
        return agents.AddPackage(new QualityGatePackage());
    }

    private sealed class QualityGatePackage : IAgentsPackage
    {
        public string Name => "QualityGate";

        public void Register(AgentsPackageContext context)
        {
            var evaluation = context.Section.GetSection(EvaluationSection);
            var judgeSettings = evaluation.Get<EvaluationSettings>() ?? new EvaluationSettings();
            var settings = evaluation.GetSection(QualityGateSection).Get<QualityGateSettings>() ?? new QualityGateSettings();
            var foundry = context.Options.Foundry;
            List<string> problems =
            [
                .. judgeSettings.Problems(needsJudge: true, foundry).Select(static p => $"{EvaluationSection}:{p}"),
                .. settings.Problems().Select(static p => $"{EvaluationSection}:{QualityGateSection}:{p}"),
            ];
            problems.ForEach(context.ReportProblem);
            if (problems.Count > 0)
            {
                return;
            }

            var services = context.Services;
            var judgeModel = judgeSettings.JudgeModelFor(foundry)!;
            var asAgent = foundry.ModelConnection is not null;
            services.AddSingleton(settings);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<ITestPromptBuilder, EvidencePromptBuilder>();
            services.AddSingleton<IRubricJudge>(sp => new RubricJudge(asAgent
                ? new AgentJudgeChatClient(sp.GetRequiredService<IAgentRunnerService>(), judgeModel, [JudgePurpose])
                : new FoundryJudgeChatClient(sp.GetRequiredService<ProjectOpenAIClient>(), judgeModel, sp.GetService<IModelCallTelemetry>())));
            services.AddSingleton(sp => new AnswerGrader(
                [.. BuiltInChecks.Create(settings), .. sp.GetServices<IAnswerCheck>()], sp.GetRequiredService<IRubricJudge>()));
            services.AddSingleton(sp => new QualityGateSetup(context.Definitions,
                [.. sp.GetServices<IAnswerCheck>().Select(static c => c.Name)]));
            services.AddSingleton<QualityGateMetrics>();
            services.AddSingleton<CaseRunner>();
            services.AddSingleton<AgentTester>();
            services.AddSingleton<Preconditions>();
            services.AddSingleton<IQualityGate, QualityGateRunner>();
        }
    }
}

/// <summary>Sets up <c>AddQualityGate</c>: your own checks and prompt builder.</summary>
public sealed class QualityGateBuilder
{
    internal QualityGateBuilder(IServiceCollection services) => Services = services;

    /// <summary>The app's services.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Adds your own check, which rubrics name by its <see cref="IAnswerCheck.Name"/>.</summary>
    public QualityGateBuilder AddCheck<TCheck>() where TCheck : class, IAnswerCheck
    {
        Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAnswerCheck, TCheck>());
        return this;
    }

    /// <summary>Builds each case's prompt and evidence as your app does, so the gate tests what users get.</summary>
    public QualityGateBuilder BuildPromptWith<TBuilder>() where TBuilder : class, ITestPromptBuilder
    {
        Services.Replace(ServiceDescriptor.Singleton<ITestPromptBuilder, TBuilder>());
        return this;
    }
}
