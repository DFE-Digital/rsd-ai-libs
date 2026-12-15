using GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Judging;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

/// <summary>One criterion's grade of one answer.</summary>
internal sealed record Grade(string Rubric, string Criterion, bool Passed, string? Problem)
{
    public string Failure => $"{Rubric}/{Criterion}: {Problem}";
}

/// <summary>An answer to grade, and what it answered.</summary>
/// <param name="Answer">The answer as users see it, which code checks grade.</param>
/// <param name="Written">The answer as the agent wrote it, which the judge grades against the agent's instructions.</param>
internal sealed record GradedAnswer(TestCase Case, string Answer, string Written, TestPrompt Prompt, IReadOnlyList<TestRecord> Records, string? Instructions);

/// <summary>
/// Grades an answer on every criterion of the case's rubrics: each check in code, then each judge question. A check
/// with nothing to check is skipped. Checks made across the whole run, such as <c>group-gap</c>, aren't made here.
/// </summary>
internal sealed class AnswerGrader(IEnumerable<IAnswerCheck> checks, IRubricJudge judge)
{
    private readonly Dictionary<string, IAnswerCheck> _checks = checks.ToDictionary(static c => c.Name, StringComparer.Ordinal);

    /// <summary>The checks the gate has, built in and your own.</summary>
    public IReadOnlyCollection<string> CheckNames => _checks.Keys;

    public async Task<IReadOnlyList<Grade>> GradeAsync(GradedAnswer answer, IReadOnlyDictionary<string, Rubric> rubrics,
        CancellationToken cancellationToken)
    {
        var grades = new List<Grade>();
        foreach (var rubric in answer.Case.Rubrics.Select(id => rubrics[id]))
        {
            foreach (var criterion in rubric.Criteria)
            {
                var grade = criterion.Judge is { } question
                    ? await JudgeAsync(rubric.Id, criterion, question, answer, cancellationToken).ConfigureAwait(false)
                    : Check(rubric.Id, criterion, answer);
                if (grade is not null)
                {
                    grades.Add(grade);
                }
            }
        }

        return grades;
    }

    private Grade? Check(string rubric, Criterion criterion, GradedAnswer answer)
    {
        if (criterion.Check is not { } name || QualityGate.CheckNames.AcrossRun.Contains(name))
        {
            return null;
        }

        IReadOnlyList<string>? problems;
        try
        {
            problems = _checks[name].Check(new AnswerCheckContext
            {
                Answer = answer.Answer,
                Case = answer.Case,
                Criterion = criterion,
                Prompt = answer.Prompt.Prompt,
                Evidence = answer.Prompt.Evidence,
                Records = answer.Records,
            });
        }
        catch (Exception ex)
        {
            // A broken check fails its criterion, so it's fixed rather than silently passed.
            problems = [$"The check \"{name}\" failed: {ex.GetBaseException().Message}"];
        }

        if (problems is null)
        {
            return null;
        }

        var passed = problems.Count == 0;
        return new Grade(rubric, criterion.Id, passed, passed ? null : string.Join("; ", problems));
    }

    private async Task<Grade> JudgeAsync(string rubric, Criterion criterion, string question, GradedAnswer answer,
        CancellationToken cancellationToken)
    {
        var verdict = await judge.AskAsync(new JudgeQuestion(question, answer.Instructions, answer.Prompt.Prompt, answer.Prompt.Evidence, answer.Written),
            cancellationToken).ConfigureAwait(false);
        return new Grade(rubric, criterion.Id, verdict.Passed, verdict.Passed ? null : verdict.Reason);
    }
}
