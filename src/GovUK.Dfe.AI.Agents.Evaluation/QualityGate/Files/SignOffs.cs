using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Reads <c>Governance/approvals.json</c>: <c>{ "signOffs": [ { "id", "approvedBy", "role", "approvedOn", "expiresOn",
/// "evidence" } ] }</c>, and finds each required sign-off that's missing, incomplete or expired.
/// </summary>
internal static class SignOffs
{
    private static readonly string[] Fields = ["id", "approvedBy", "role", "approvedOn", "expiresOn", "evidence"];

    public static IReadOnlyList<string> Problems(string path, IReadOnlyCollection<string> required, DateOnly today)
    {
        if (required.Count == 0)
        {
            return [];
        }

        if (!File.Exists(path))
        {
            return [$"Sign-offs {string.Join(", ", required)} are required, but there's no {path}."];
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            return [$"{path}: isn't valid JSON ({ex.Message})."];
        }

        var given = (root?["signOffs"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(static s => !string.IsNullOrWhiteSpace(Text(s, "id")))
            .GroupBy(static s => Text(s, "id")!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.Last(), StringComparer.Ordinal);
        return [.. required.Select(id => given.TryGetValue(id, out var signOff) ? Problem(id, signOff, today) : $"Sign-off \"{id}\" isn't in {path}.")
            .OfType<string>()];
    }

    private static string? Problem(string id, JsonObject signOff, DateOnly today)
    {
        var missing = Fields.Where(field => string.IsNullOrWhiteSpace(Text(signOff, field))).ToList();
        if (missing.Count > 0)
        {
            return $"Sign-off \"{id}\" has no {string.Join(", ", missing)}.";
        }

        if (!DateOnly.TryParseExact(Text(signOff, "expiresOn"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expires))
        {
            return $"Sign-off \"{id}\": give expiresOn as yyyy-MM-dd.";
        }

        return expires < today ? $"Sign-off \"{id}\" expired on {expires:yyyy-MM-dd}." : null;
    }

    private static string? Text(JsonObject signOff, string field)
        => signOff[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
