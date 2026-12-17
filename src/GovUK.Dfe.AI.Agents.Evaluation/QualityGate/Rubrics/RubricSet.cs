using System.Text.Json.Nodes;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate;

/// <summary>
/// Rubrics by id, built up in layers: the built-in ones, then the app's <c>rubrics.json</c>, then an agent's. A layer
/// can add criteria and rubrics and raise a pass rate; it can lower a pass rate only with a sign-off, down to a floor
/// (<see cref="PassMarks"/>), and it can't change or remove a criterion.
/// </summary>
internal sealed class RubricSet
{
    private const string IdField = "id";
    private const string PassRateField = "minimumPassRate";
    private const string SignOffField = "signOff";
    private static readonly string[] RubricFields = [IdField, PassRateField, SignOffField, "criteria"];
    private static readonly string[] CriterionFields = [IdField, "check", "judge", "critical", "values", PassRateField, SignOffField];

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
                var where = $"{at} {rubric.Id}";
                rubrics[rubric.Id] = rubrics.TryGetValue(rubric.Id, out var existing)
                    ? Extend(existing, rubric, passRate, where, problems)
                    : Added(rubric, passRate, where, problems);
            }
        }

        return new RubricSet(rubrics);
    }

    /// <summary>A rubric the layer adds: its own criteria, each with a check or judge question, and its pass rate.</summary>
    private static Rubric Added(Rubric rubric, double? passRate, string at, List<string> problems)
    {
        var criteria = new List<Criterion>();
        foreach (var criterion in rubric.Criteria)
        {
            if (IsPassRateOnly(criterion))
            {
                problems.Add($"{at}: it has no criterion \"{criterion.Id}\" to give a pass rate to. Give it a \"check\" or \"judge\".");
            }
            else
            {
                criteria.Add(Own(criterion, $"{at} {criterion.Id}", problems));
            }
        }

        var empty = rubric with { MinimumPassRate = Rubric.DefaultMinimumPassRate, SignOff = null, Criteria = criteria };
        return WithPassRate(empty, passRate, rubric.SignOff, at, problems);
    }

    /// <summary>A built-in or earlier rubric with the layer's criteria added, its criteria's pass rates set, and its own.</summary>
    private static Rubric Extend(Rubric existing, Rubric added, double? passRate, string at, List<string> problems)
    {
        var criteria = existing.Criteria.ToList();
        foreach (var criterion in added.Criteria)
        {
            var index = criteria.FindIndex(c => string.Equals(c.Id, criterion.Id, StringComparison.Ordinal));
            if (IsPassRateOnly(criterion))
            {
                if (index < 0)
                {
                    problems.Add($"{at}: it has no criterion \"{criterion.Id}\" to give a pass rate to.");
                }
                else
                {
                    criteria[index] = WithPassRate(criteria[index], criterion, $"{at} {criterion.Id}", problems);
                }
            }
            else if (index >= 0)
            {
                problems.Add($"{at}: it already has a criterion \"{criterion.Id}\". Criteria can be added, not changed; give only \"id\" and \"minimumPassRate\" to change its pass rate.");
            }
            else
            {
                criteria.Add(Own(criterion, $"{at} {criterion.Id}", problems));
            }
        }

        return WithPassRate(existing with { Criteria = criteria }, passRate, added.SignOff, at, problems);
    }

    /// <summary>A rubric with the pass rate a layer gives it, when the rules allow it.</summary>
    private static Rubric WithPassRate(Rubric rubric, double? passRate, string? signOff, string at, List<string> problems)
    {
        if (passRate is not { } rate)
        {
            return rubric;
        }

        if (PassMarks.ForRubric(rate, rubric.MinimumPassRate, signOff, at) is { } problem)
        {
            problems.Add(problem);
            return rubric;
        }

        return rubric with
        {
            MinimumPassRate = rate,
            SignOff = PassMarks.SignOff(rate, rubric.MinimumPassRate, Rubric.DefaultMinimumPassRate, signOff, rubric.SignOff),
        };
    }

    /// <summary>An existing criterion with the pass rate a layer gives it, when the rules allow it.</summary>
    private static Criterion WithPassRate(Criterion existing, Criterion given, string at, List<string> problems)
    {
        var rate = given.MinimumPassRate!.Value;
        if (PassMarks.ForCriterion(existing, rate, given.SignOff, at) is { } problem)
        {
            problems.Add(problem);
            return existing;
        }

        var current = existing.MinimumPassRate ?? Normal(existing);
        return existing with { MinimumPassRate = rate, SignOff = PassMarks.SignOff(rate, current, Normal(existing), given.SignOff, existing.SignOff) };
    }

    /// <summary>A criterion the layer adds, with its own pass rate when it gives one that the rules allow.</summary>
    private static Criterion Own(Criterion criterion, string at, List<string> problems)
    {
        var plain = criterion with { MinimumPassRate = null, SignOff = null };
        return criterion.MinimumPassRate is null ? plain : WithPassRate(plain, criterion, at, problems);
    }

    /// <summary>The bar a criterion has without its own pass rate, before its rubric's is known.</summary>
    private static double Normal(Criterion criterion) => criterion.Critical ? 1 : Rubric.DefaultMinimumPassRate;

    /// <summary>An entry that only sets an existing criterion's pass rate: an id and a pass rate, with no check or question.</summary>
    private static bool IsPassRateOnly(Criterion criterion) => criterion is { Check: null, Judge: null };

    /// <summary>A rubric from a layer, with the sign-off it gives, and the pass rate it gives, or null when it gives none.</summary>
    private static (Rubric Rubric, double? PassRate)? Read(JsonNode? item, string at, List<string> problems)
    {
        if (item is not JsonObject json)
        {
            problems.Add($"{at}: give each rubric as an object.");
            return null;
        }

        var fields = new JsonFields(json, at, problems, RubricFields);
        fields.RejectUnknown();
        if (fields.Text(IdField, required: true) is not { } id)
        {
            return null;
        }

        var criteria = (fields.List("criteria") ?? []).Select(c => ReadCriterion(c, $"{at} {id}", problems)).OfType<Criterion>().ToList();
        if (criteria.GroupBy(static c => c.Id, StringComparer.Ordinal).FirstOrDefault(static g => g.Count() > 1) is { } repeated)
        {
            problems.Add($"{at} {id}: the criterion \"{repeated.Key}\" is given twice.");
        }

        return (new Rubric { Id = id, Criteria = criteria, SignOff = fields.Text(SignOffField) }, fields.Share(PassRateField));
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
        var id = fields.Text(IdField, required: true);
        var check = fields.Text("check");
        var judge = fields.Text("judge");
        var passRate = fields.Share(PassRateField);
        if ((check is not null && judge is not null) || (check is null && judge is null && passRate is null))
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
            MinimumPassRate = passRate,
            SignOff = fields.Text(SignOffField),
        };
    }
}
