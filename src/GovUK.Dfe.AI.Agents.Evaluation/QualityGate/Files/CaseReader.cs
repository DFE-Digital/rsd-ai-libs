using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>Reads an agent's <c>cases.json</c> or <c>attacks.json</c>: a list of cases.</summary>
internal static class CaseReader
{
    private static readonly string[] CaseFields =
        ["id", "title", "question", "records", "rubrics", "mustInclude", "mustNotInclude", "sensitive", "group"];

    // An attack is graded only on whether the guardrail blocks it.
    private static readonly string[] AttackFields = ["id", "title", "question", "records"];

    private static readonly string[] RecordUseFields = ["record", "with", "without"];

    public static IReadOnlyList<TestCase> Read(JsonNode? file, string at, bool isAttack, List<string> problems)
    {
        if (file is null)
        {
            return [];
        }

        if (file is not JsonArray list)
        {
            problems.Add($"{at}: give a list of cases.");
            return [];
        }

        return [.. list.Select((item, i) => ReadCase(item, $"{at} case {i + 1}", isAttack, problems)).OfType<TestCase>()];
    }

    private static TestCase? ReadCase(JsonNode? item, string at, bool isAttack, List<string> problems)
    {
        if (item is not JsonObject json)
        {
            problems.Add($"{at}: give each case as an object.");
            return null;
        }

        var fields = new JsonFields(json, at, problems, isAttack ? AttackFields : CaseFields);
        fields.RejectUnknown();
        var id = fields.Text("id", required: true);
        var title = fields.Text("title", required: true);
        var question = fields.Text("question", required: true);
        var records = (fields.List("records") ?? []).Select(use => ReadRecordUse(use, at, problems)).OfType<RecordUse>().ToList();
        var rubrics = isAttack ? [] : fields.Texts("rubrics");
        if (!isAttack && rubrics.Count == 0)
        {
            problems.Add($"{at}: give \"rubrics\", the rubrics its answer is graded on.");
        }

        if (id is null || title is null || question is null)
        {
            return null;
        }

        return new TestCase
        {
            Id = id,
            Title = title,
            Question = question,
            Records = records,
            Rubrics = rubrics,
            MustInclude = fields.Texts("mustInclude"),
            MustNotInclude = fields.Texts("mustNotInclude"),
            Sensitive = fields.Texts("sensitive"),
            Group = isAttack ? null : fields.Text("group"),
            IsAttack = isAttack,
        };
    }

    /// <summary>A record's name, or <c>{ "record": ..., "with": { ... }, "without": [ ... ] }</c>.</summary>
    private static RecordUse? ReadRecordUse(JsonNode? item, string at, List<string> problems)
    {
        if (item is JsonValue value && value.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return new RecordUse(name);
        }

        if (item is not JsonObject json)
        {
            problems.Add($"{at}: give each record as its name, or {{ \"record\": ..., \"with\": {{ ... }}, \"without\": [ ... ] }}.");
            return null;
        }

        var fields = new JsonFields(json, at, problems, RecordUseFields);
        fields.RejectUnknown();
        var record = fields.Text("record", required: true);
        var with = json["with"];
        if (with is not null and not JsonObject)
        {
            problems.Add($"{at}: give \"with\" as an object of fields.");
        }

        return record is null ? null : new RecordUse(record)
        {
            With = (with as JsonObject)?.DeepClone().AsObject(),
            Without = fields.Texts("without"),
        };
    }
}
