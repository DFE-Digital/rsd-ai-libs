using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using GovUK.Dfe.AI.Agents.Evaluation.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Reads and checks a <c>TestCases</c> folder: <c>data.json</c> and an optional <c>rubrics.json</c>, then a folder per
/// agent with <c>cases.json</c>, <c>attacks.json</c> and an optional <c>rubrics.json</c>.
/// </summary>
public static class TestCaseFiles
{
    public const string DataFile = "data.json";
    public const string CasesFile = "cases.json";
    public const string AttacksFile = "attacks.json";
    public const string RubricsFile = "rubrics.json";

    private const string AgentsSection = "AiAgents";
    private const string QualityGateSection = "Evaluation:QualityGate";

    private static readonly string[] AgentFiles = [CasesFile, AttacksFile, RubricsFile];
    private static readonly string[] RootFiles = [DataFile, RubricsFile];

    // Duplicate names are refused, so a record or field given twice is reported rather than silently replaced.
    private static readonly JsonDocumentOptions Strict = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// Every problem in the folder's files, for a unit test, so a mistake fails the build rather than a costly run:
    /// <c>Assert.Empty(TestCaseFiles.Validate("TestCases"));</c>
    /// </summary>
    /// <param name="directory">The <c>TestCases</c> folder.</param>
    /// <param name="ownChecks">
    /// Your own checks' names, to check every check a rubric names exists, and each of yours is used. Null: the gate checks
    /// them when it starts.
    /// </param>
    public static IReadOnlyList<string> Validate(string directory, IEnumerable<string>? ownChecks = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var suite = Read(directory);
        return [.. suite.Problems, .. suite.RecordsNoCaseUses(), .. ownChecks is null ? [] : suite.CheckProblems([.. ownChecks])];
    }

    /// <summary>
    /// Every problem in the folder's files, checked as the gate checks them when it starts, from your app's settings:
    /// also a record field the search index never gives the agent (<c>AiAgents:AISearch:Indexes</c>' ContentFields),
    /// and a case id in an agent's baseline that's gone. For a unit test:
    /// <c>Assert.Empty(TestCaseFiles.Validate("TestCases", configuration, ["my-check"]));</c>
    /// </summary>
    /// <param name="directory">The <c>TestCases</c> folder.</param>
    /// <param name="configuration">Your app's settings, with its <c>AiAgents</c> section.</param>
    /// <param name="ownChecks">Your own checks' names, as for <see cref="Validate(string, IEnumerable{string}?)"/>.</param>
    public static IReadOnlyList<string> Validate(string directory, IConfiguration configuration, IEnumerable<string>? ownChecks = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(configuration);
        var agentsSection = configuration.GetSection(AgentsSection);
        var settings = agentsSection.GetSection(QualityGateSection).Get<QualityGateSettings>() ?? new QualityGateSettings();
        var suite = Read(directory);
        return
        [
            .. suite.Problems,
            .. suite.RecordsNoCaseUses(),
            .. ownChecks is null ? [] : suite.CheckProblems([.. ownChecks]),
            .. suite.FieldsTheIndexDoesNotGive(QualityGateExtensions.ContentFieldsByIndex(agentsSection)),
            .. TestSuite.CasesMissingSinceBaseline(QualityGateSettings.InAppFolder(settings.BaselinesDirectory), suite.Agents),
        ];
    }

    internal static TestSuite Read(string directory)
    {
        var problems = new List<string>();
        if (!Directory.Exists(directory))
        {
            return new TestSuite(TestData.Empty, [], [$"There's no test cases folder at {Path.GetFullPath(directory)}."]);
        }

        RejectOtherFiles(directory, RootFiles, problems);
        var data = TestData.Read(Parse(Path.Combine(directory, DataFile), problems), DataFile, problems);
        var appRubrics = RubricSet.Standard.With(Parse(Path.Combine(directory, RubricsFile), problems), RubricsFile, problems);
        var appRubricsHash = Hash(Path.Combine(directory, RubricsFile));
        var agents = Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal)
            .Select(folder => ReadAgent(folder, data, (appRubrics, appRubricsHash), problems))
            .ToList();
        if (agents.Count == 0)
        {
            problems.Add($"{Path.GetFullPath(directory)} has no agent folders: add one named after each agent, with a {CasesFile}.");
        }

        return new TestSuite(data, agents, problems) { DataHash = Hash(Path.Combine(directory, DataFile)) };
    }

    private static AgentTests ReadAgent(string folder, TestData data, (RubricSet Rubrics, string Hash) app, List<string> problems)
    {
        var agent = Path.GetFileName(folder);
        RejectOtherFiles(folder, AgentFiles, problems);
        var rubrics = app.Rubrics.With(Parse(Path.Combine(folder, RubricsFile), problems), $"{agent}/{RubricsFile}", problems).Rubrics;
        var cases = CaseReader.Read(Parse(Path.Combine(folder, CasesFile), problems), $"{agent}/{CasesFile}", isAttack: false, problems);
        var attacks = CaseReader.Read(Parse(Path.Combine(folder, AttacksFile), problems), $"{agent}/{AttacksFile}", isAttack: true, problems);
        if (cases.Count == 0 && attacks.Count == 0)
        {
            problems.Add($"{agent}: give its cases in {CasesFile}, its attacks in {AttacksFile}, or both.");
        }

        CheckCases(agent, [.. cases, .. attacks], data, rubrics, problems);
        var files = string.Concat(AgentFiles.Select(file => Hash(Path.Combine(folder, file))).Append(app.Hash));
        return new AgentTests(agent, cases, attacks, rubrics) { FilesHash = HashText(files) };
    }

    /// <summary>Ids are the agent's alone; every record and rubric a case names exists.</summary>
    private static void CheckCases(string agent, IReadOnlyList<TestCase> cases, TestData data,
        IReadOnlyDictionary<string, Rubric> rubrics, List<string> problems)
    {
        foreach (var repeated in cases.GroupBy(static c => c.Id, StringComparer.Ordinal).Where(static g => g.Count() > 1))
        {
            problems.Add($"{agent}: the id \"{repeated.Key}\" is used {repeated.Count()} times. Each case needs its own.");
        }

        foreach (var testCase in cases)
        {
            var at = $"{agent} {testCase.Id}";
            problems.AddRange(testCase.Records.SelectMany(use => data.Problems(use, at)));
            problems.AddRange(testCase.Rubrics.Where(id => !rubrics.ContainsKey(id))
                .Select(id => $"{at}: there's no rubric \"{id}\". Use a built-in one or add it in {RubricsFile}."));
        }
    }

    private static void RejectOtherFiles(string folder, string[] allowed, List<string> problems)
    {
        foreach (var file in Directory.EnumerateFiles(folder).Select(Path.GetFileName)
                     .Where(name => !allowed.Contains(name, StringComparer.Ordinal)).Order(StringComparer.Ordinal))
        {
            problems.Add($"{Path.Combine(Path.GetFileName(folder), file!)}: isn't a file the gate reads ({string.Join(", ", allowed)}).");
        }
    }

    /// <summary>The file's JSON, or null when it doesn't exist or can't be read, which is a problem.</summary>
    private static JsonNode? Parse(string path, List<string> problems)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: Strict);
        }
        catch (JsonException ex)
        {
            problems.Add($"{path}: isn't valid JSON ({ex.Message}).");
            return null;
        }
    }

    private static string Hash(string path) => File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : string.Empty;

    private static string HashText(string text) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
}
