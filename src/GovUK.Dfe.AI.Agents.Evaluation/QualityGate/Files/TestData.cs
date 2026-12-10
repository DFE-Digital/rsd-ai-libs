using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// The records in <c>data.json</c>, by name: <c>{ "&lt;index&gt;": { "&lt;name&gt;": { "&lt;field&gt;": ... } } }</c>.
/// Names are unique across indexes, so a case gives a record by name alone.
/// </summary>
internal sealed class TestData
{
    private static readonly JsonSerializerOptions ValueOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<string, TestRecord> _records;

    private TestData(Dictionary<string, TestRecord> records) => _records = records;

    public static TestData Empty { get; } = new(new Dictionary<string, TestRecord>(StringComparer.Ordinal));

    /// <summary>A field's value as an agent reads it: text as it is, a JSON value compact, as search results give it.</summary>
    public static string Text(JsonNode? value)
        => value is JsonValue text && text.TryGetValue<string>(out var s) ? s : value?.ToJsonString(ValueOptions) ?? string.Empty;

    /// <summary>The records in <paramref name="root"/>, adding a problem for each one that isn't a record or repeats a name.</summary>
    public static TestData Read(JsonNode? root, string at, List<string> problems)
    {
        var records = new Dictionary<string, TestRecord>(StringComparer.Ordinal);
        if (root is not JsonObject indexes)
        {
            if (root is not null)
            {
                problems.Add($"{at}: give an object of indexes, each an object of records by name.");
            }

            return new TestData(records);
        }

        foreach (var (index, named) in indexes)
        {
            if (named is not JsonObject byName)
            {
                problems.Add($"{at} {index}: give an object of records by name.");
                continue;
            }

            foreach (var (name, fields) in byName)
            {
                Add(records, index, name, fields, $"{at} {index}/{name}", problems);
            }
        }

        return new TestData(records);
    }

    private static void Add(Dictionary<string, TestRecord> records, string index, string name, JsonNode? fields, string at,
        List<string> problems)
    {
        if (fields is not JsonObject record)
        {
            problems.Add($"{at}: give the record's fields as an object.");
        }
        else if (records.TryGetValue(name, out var other))
        {
            problems.Add($"{at}: the name \"{name}\" is also used in {other.Index}. Record names are unique across the file.");
        }
        else
        {
            records[name] = new TestRecord(name, index, record.DeepClone().AsObject());
        }
    }

    /// <summary>What's wrong with how a case uses a record: a name, or a field left out, that doesn't exist.</summary>
    public IEnumerable<string> Problems(RecordUse use, string at)
    {
        if (!_records.TryGetValue(use.Record, out var record))
        {
            yield return $"{at}: there's no record \"{use.Record}\" in {TestCaseFiles.DataFile}.";
            yield break;
        }

        foreach (var field in use.Without.Where(field => !record.Fields.ContainsKey(field)))
        {
            yield return $"{at}: \"{use.Record}\" has no field \"{field}\" to leave out.";
        }
    }

    /// <summary>The record as the case gives it: a copy, with its changes. Call only for a use with no <see cref="Problems"/>.</summary>
    public TestRecord Resolve(RecordUse use)
    {
        var record = _records[use.Record];
        var fields = record.Fields.DeepClone().AsObject();
        foreach (var (field, value) in use.With ?? [])
        {
            fields[field] = value?.DeepClone();
        }

        foreach (var field in use.Without)
        {
            fields.Remove(field);
        }

        return record with { Fields = fields };
    }
}
