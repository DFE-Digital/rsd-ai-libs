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
    private const string SearchIndexesSection = "AISearch:Indexes";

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

    /// <summary>The fields each search index gives the agent (<c>AISearch:Indexes</c>), for the indexes that list them.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlySet<string>> ContentFieldsByIndex(IConfiguration agentsSection)
        => agentsSection.GetSection(SearchIndexesSection).GetChildren()
            .Select(static index => (Name: index["Name"], Fields: index.GetSection("ContentFields").Get<string[]>() ?? []))
            .Where(static index => !string.IsNullOrWhiteSpace(index.Name) && index.Fields.Length > 0)
            .GroupBy(static index => index.Name!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => (IReadOnlySet<string>)g.SelectMany(static i => i.Fields).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);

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
            services.TryAddScoped<ITestPromptBuilder, EvidencePromptBuilder>();
            services.TryAddScoped<ITestAnswerPresenter, AsWrittenAnswerPresenter>();
            services.AddSingleton<IRubricJudge>(sp => new RubricJudge(asAgent
                ? new AgentJudgeChatClient(sp.GetRequiredService<IAgentRunnerService>(), judgeModel, [JudgePurpose])
                : new FoundryJudgeChatClient(sp.GetRequiredService<ProjectOpenAIClient>(), judgeModel, sp.GetService<IModelCallTelemetry>())));
            services.AddScoped(sp => new AnswerGrader(
                [.. BuiltInChecks.Create(settings), .. sp.GetServices<IAnswerCheck>()], sp.GetRequiredService<IRubricJudge>()));
            services.AddSingleton(sp => new QualityGateSetup(context.Definitions, OwnCheckNames(sp))
            {
                ContentFieldsByIndex = ContentFieldsByIndex(context.Section),
            });
            services.AddSingleton<QualityGateMetrics>();
            services.AddScoped<CaseRunner>();
            services.AddSingleton<AgentTester>();
            services.AddSingleton<Preconditions>();
            services.AddSingleton<IQualityGate, QualityGateRunner>();
        }

        // The app's checks are scoped, so their names are read in a scope of their own.
        private static List<string> OwnCheckNames(IServiceProvider services)
        {
            using var scope = services.CreateScope();
            return [.. scope.ServiceProvider.GetServices<IAnswerCheck>().Select(static c => c.Name)];
        }
    }
}

/// <summary>Sets up <c>AddQualityGate</c>: your own checks and prompt builder.</summary>
public sealed class QualityGateBuilder
{
    internal QualityGateBuilder(IServiceCollection services) => Services = services;

    /// <summary>The app's services.</summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// Adds your own check, which rubrics name by its <see cref="IAnswerCheck.Name"/>. It's scoped: each run gets its own,
    /// so it can use your scoped services.
    /// </summary>
    public QualityGateBuilder AddCheck<TCheck>() where TCheck : class, IAnswerCheck
    {
        Services.TryAddEnumerable(ServiceDescriptor.Scoped<IAnswerCheck, TCheck>());
        return this;
    }

    /// <summary>
    /// Builds each case's prompt and evidence as your app does, so the gate tests what users get. It's scoped: each case
    /// gets its own, so it can use your scoped services.
    /// </summary>
    public QualityGateBuilder BuildPromptWith<TBuilder>() where TBuilder : class, ITestPromptBuilder
    {
        Services.Replace(ServiceDescriptor.Scoped<ITestPromptBuilder, TBuilder>());
        return this;
    }

    /// <summary>
    /// Turns each answer into what users see, after your app's own steps, so code checks grade that (the judge grades what
    /// the agent wrote, against its instructions). It's
    /// scoped: each run gets its own, so it can use your scoped services.
    /// </summary>
    public QualityGateBuilder PresentAnswerWith<TPresenter>() where TPresenter : class, ITestAnswerPresenter
    {
        Services.Replace(ServiceDescriptor.Scoped<ITestAnswerPresenter, TPresenter>());
        return this;
    }
}
