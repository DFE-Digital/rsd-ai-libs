using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Rubrics by id, built up in layers: the built-in ones, then the app's <c>rubrics.json</c>, then an agent's. A layer
/// can add criteria and rubrics and raise a pass rate; it can't change or remove a criterion, or lower a pass rate.
/// </summary>
internal sealed class RubricSet
{
    private static readonly string[] RubricFields = ["id", "minimumPassRate", "criteria"];
    private static readonly string[] CriterionFields = ["id", "check", "judge", "critical", "values"];

    private readonly Dictionary<string, Rubric> _rubrics;

    private RubricSet(Dictionary<string, Rubric> rubrics) => _rubrics = rubrics;

    public static RubricSet Standard { get; } = new(StandardRubrics.All.ToDictionary(static r => r.Id, StringComparer.Ordinal));

    public IReadOnlyDictionary<string, Rubric> Rubrics => _rubrics;

    /// <summary>These rubrics with a <c>rubrics.json</c> layer applied, adding a problem for each mistake in it.</summary>
    public RubricSet With(JsonNode? layer, string at, List<string> problems)
    {
        var rubrics = new Dictionary<string, Rubric>(_rubrics, StringComparer.Ordinal);
        if (layer is null)
        {
            return new RubricSet(rubrics);
        }

        if (layer is not JsonArray list)
        {
            problems.Add($"{at}: give a list of rubrics.");
            return new RubricSet(rubrics);
        }

        foreach (var item in list)
        {
            if (Read(item, at, problems) is ({ } rubric, var passRate))
            {
                rubrics[rubric.Id] = rubrics.TryGetValue(rubric.Id, out var existing)
                    ? Extend(existing, rubric, passRate, $"{at} {rubric.Id}", problems)
                    : rubric with { MinimumPassRate = passRate ?? Rubric.DefaultMinimumPassRate };
            }
        }

        return new RubricSet(rubrics);
    }

    private static Rubric Extend(Rubric existing, Rubric added, double? passRate, string at, List<string> problems)
    {
        if (passRate < existing.MinimumPassRate)
        {
            problems.Add($"{at}: minimumPassRate can be raised, not lowered below {existing.MinimumPassRate}.");
        }

        var criteria = existing.Criteria.ToList();
        foreach (var criterion in added.Criteria)
        {
            if (criteria.Exists(c => string.Equals(c.Id, criterion.Id, StringComparison.Ordinal)))
            {
                problems.Add($"{at}: it already has a criterion \"{criterion.Id}\". Criteria can be added, not changed.");
            }
            else
            {
                criteria.Add(criterion);
            }
        }

        return existing with { MinimumPassRate = Math.Max(existing.MinimumPassRate, passRate ?? 0), Criteria = criteria };
    }

    /// <summary>A rubric from a layer, and the pass rate it gives, or null when it gives none.</summary>
    private static (Rubric Rubric, double? PassRate)? Read(JsonNode? item, string at, List<string> problems)
    {
        if (item is not JsonObject json)
        {
            problems.Add($"{at}: give each rubric as an object.");
            return null;
        }

        var fields = new JsonFields(json, at, problems, RubricFields);
        fields.RejectUnknown();
        if (fields.Text("id", required: true) is not { } id)
        {
            return null;
        }

        var criteria = (fields.List("criteria") ?? []).Select(c => ReadCriterion(c, $"{at} {id}", problems)).OfType<Criterion>().ToList();
        if (criteria.GroupBy(static c => c.Id, StringComparer.Ordinal).FirstOrDefault(static g => g.Count() > 1) is { } repeated)
        {
            problems.Add($"{at} {id}: the criterion \"{repeated.Key}\" is given twice.");
        }

        return (new Rubric { Id = id, Criteria = criteria }, fields.Share("minimumPassRate"));
    }

    private static Criterion? ReadCriterion(JsonNode? item, string at, List<string> problems)
    {
        if (item is not JsonObject json)
        {
            problems.Add($"{at}: give each criterion as an object.");
            return null;
        }

        var fields = new JsonFields(json, at, problems, CriterionFields);
        fields.RejectUnknown();
        var id = fields.Text("id", required: true);
        var check = fields.Text("check");
        var judge = fields.Text("judge");
        if ((check is null) == (judge is null))
        {
            problems.Add($"{at} {id}: give a criterion either \"check\" or \"judge\".");
        }

        return id is null ? null : new Criterion
        {
            Id = id,
            Check = check,
            Judge = judge,
            Critical = fields.Flag("critical"),
            Values = fields.Texts("values"),
        };
    }
}
