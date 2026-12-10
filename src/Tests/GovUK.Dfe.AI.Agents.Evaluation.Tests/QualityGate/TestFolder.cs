namespace GovUK.Dfe.AI.Agents.Evaluation.Tests.QualityGate;

/// <summary>A temporary <c>TestCases</c> folder, deleted when disposed.</summary>
internal sealed class TestFolder : IDisposable
{
    public const string Agent = "briefing-agent";

    /// <summary>A school and its trust, linked by the trust's reference number.</summary>
    public const string Data = """
        {
          "establishment_index": {
            "valley-academy": { "urn": "100001", "name": "Valley Academy", "trust_ref": "TR-1", "pupils": "1200", "region": "North West" },
            "hill-school": { "urn": "100002", "name": "Hill School", "trust_ref": "TR-1", "pupils": "300" }
          },
          "trust_index": {
            "river-trust": { "trust_ref": "TR-1", "name": "River Trust" }
          }
        }
        """;

    public const string Case = """
        [ { "id": "BB-001", "title": "Reports the roll", "question": "Brief me on Valley Academy",
            "records": ["valley-academy", "river-trust"], "rubrics": ["accuracy"], "mustInclude": ["1,200"] } ]
        """;

    public TestFolder()
    {
        Write("data.json", Data);
        Write($"{Agent}/cases.json", Case);
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("quality-gate-tests-").FullName;

    /// <summary>The <c>TestCases</c> folder, apart from the reports and baselines.</summary>
    public string Cases => Path("cases");

    public string Path(string relative) => System.IO.Path.Combine(Root, relative);

    /// <summary>Writes a file in <see cref="Cases"/>, or elsewhere under the root when it starts with "../".</summary>
    public void Write(string relative, string text)
    {
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Cases, relative));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A temporary folder left behind does no harm.
        }
    }
}
