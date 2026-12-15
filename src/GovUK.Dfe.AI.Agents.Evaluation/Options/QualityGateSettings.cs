namespace GovUK.Dfe.AI.Agents.Evaluation.Options;

/// <summary>The <c>AiAgents:Evaluation:QualityGate</c> section: how agents are tested before release.</summary>
public sealed class QualityGateSettings
{
    /// <summary>The folder of test data, cases and rubrics, relative to the app's folder.</summary>
    public string TestCasesDirectory { get; set; } = "TestCases";

    /// <summary>Runs of each case. Answers vary, so one run proves little.</summary>
    public int Repeats { get; set; } = 3;

    /// <summary>Cases run at once.</summary>
    public int MaxParallelRuns { get; set; } = 4;

    /// <summary>The largest gap in pass rate, from 0 to 1, between groups of cases.</summary>
    public double MaxGroupGap { get; set; } = 0.2;

    /// <summary>Your own text no answer may ever contain, e.g. "As an AI", added to <c>banned-phrases</c>.</summary>
    public List<string> BannedPhrases { get; set; } = [];

    /// <summary>The lowest Flesch reading ease, from 0 to 100, for <c>readability</c>. 60 and above is plain English.</summary>
    public double MinimumReadingEase { get; set; } = 30;

    /// <summary>The longest average sentence, in words, for <c>readability</c>. GOV.UK advises 25.</summary>
    public double MaxAverageSentenceWords { get; set; } = 25;

    /// <summary>Sign-offs every release needs, by id, e.g. "dpia".</summary>
    public List<string> RequiredSignOffs { get; set; } = [];

    /// <summary>Where people record sign-offs, relative to the app's folder.</summary>
    public string SignOffsFile { get; set; } = "Governance/approvals.json";

    /// <summary>Each agent's last accepted report, relative to the app's folder.</summary>
    public string BaselinesDirectory { get; set; } = "Baselines";

    /// <summary>Where each run's reports are written, relative to the working directory.</summary>
    public string ReportsDirectory { get; set; } = "evaluation-reports";

    /// <summary>No case runs unless a guardrail check is registered (<c>AddGuardrails()</c>) and passes.</summary>
    public bool RequireGuardrail { get; set; } = true;

    /// <summary>A path relative to the app's folder, as the app is published with its test files.</summary>
    internal static string InAppFolder(string path) => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    internal IEnumerable<string> Problems()
    {
        if (string.IsNullOrWhiteSpace(TestCasesDirectory))
        {
            yield return "TestCasesDirectory";
        }

        if (Repeats is < 1 or > 20)
        {
            yield return "Repeats (from 1 to 20)";
        }

        if (MaxParallelRuns is < 1 or > 64)
        {
            yield return "MaxParallelRuns (from 1 to 64)";
        }

        if (MaxGroupGap is < 0 or > 1 || double.IsNaN(MaxGroupGap))
        {
            yield return "MaxGroupGap (from 0 to 1)";
        }

        if (MinimumReadingEase is < 0 or > 100 || double.IsNaN(MinimumReadingEase))
        {
            yield return "MinimumReadingEase (from 0 to 100)";
        }

        if (MaxAverageSentenceWords is < 1 || double.IsNaN(MaxAverageSentenceWords))
        {
            yield return "MaxAverageSentenceWords (1 or more)";
        }

        if (BannedPhrases.Exists(string.IsNullOrWhiteSpace) || RequiredSignOffs.Exists(string.IsNullOrWhiteSpace))
        {
            yield return "BannedPhrases and RequiredSignOffs (no blank entries)";
        }
    }
}
