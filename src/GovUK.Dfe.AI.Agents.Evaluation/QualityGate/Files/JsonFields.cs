using System.Text.Json;
using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Reads one object's fields from a test file, adding a problem for each field that's the wrong type or that the file
/// doesn't know, so a typo such as "mustinclude" is reported rather than ignored.
/// </summary>
internal sealed class JsonFields(JsonObject json, string at, List<string> problems, params string[] known)
{
    /// <summary>A string, or null when it's missing. A blank one is a problem when <paramref name="required"/>.</summary>
    public string? Text(string name, bool required = false)
    {
        var value = json[name];
        if (value is JsonValue text && text.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }

        if (value is not null || required)
        {
            problems.Add($"{at}: give \"{name}\" as text.");
        }

        return null;
    }

    /// <summary>A list of strings; empty when it's missing.</summary>
    public IReadOnlyList<string> Texts(string name)
    {
        if (json[name] is not { } value)
        {
            return [];
        }

        if (value is JsonArray items && items.All(static item => item is JsonValue text && text.TryGetValue<string>(out _)))
        {
            return [.. items.Select(static item => item!.GetValue<string>())];
        }

        problems.Add($"{at}: give \"{name}\" as a list of text.");
        return [];
    }

    public bool Flag(string name)
    {
        if (json[name] is not { } value)
        {
            return false;
        }

        if (value.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetValue<bool>();
        }

        problems.Add($"{at}: give \"{name}\" as true or false.");
        return false;
    }

    /// <summary>A number from 0 to 1, or null when it's missing.</summary>
    public double? Share(string name)
    {
        if (json[name] is not { } value)
        {
            return null;
        }

        if (value.GetValueKind() == JsonValueKind.Number && value.GetValue<double>() is >= 0 and <= 1 and var share)
        {
            return share;
        }

        problems.Add($"{at}: give \"{name}\" as a number from 0 to 1.");
        return null;
    }

    public JsonArray? List(string name)
    {
        var value = json[name];
        if (value is JsonArray list)
        {
            return list;
        }

        if (value is not null)
        {
            problems.Add($"{at}: give \"{name}\" as a list.");
        }

        return null;
    }

    /// <summary>Adds a problem for each field not in the known list.</summary>
    public void RejectUnknown()
    {
        foreach (var (name, _) in json.Where(field => !known.Contains(field.Key, StringComparer.Ordinal)))
        {
            problems.Add($"{at}: \"{name}\" isn't a field it can have. It can have: {string.Join(", ", known)}.");
        }
    }
}
