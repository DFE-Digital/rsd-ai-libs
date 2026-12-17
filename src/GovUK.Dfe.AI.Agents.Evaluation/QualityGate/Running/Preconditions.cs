using GovUK.Dfe.AI.Agents.Evaluation.Options;
using GovUK.Dfe.AI.Agents.Extensibility.Interfaces;

namespace GovUK.Dfe.AI.Agents.Evaluation.QualityGate.Running;

/// <summary>
/// What must be true before any case runs: every required sign-off, and every one approving a lowered pass rate, is
/// given, and the guardrail is in place.
/// </summary>
internal sealed class Preconditions(QualityGateSettings settings, IEnumerable<IGuardrailCheck> guardrails, TimeProvider time)
{
    internal const string NoGuardrail = "No guardrail check is registered: add AddGuardrails(), or set RequireGuardrail to false.";

    /// <summary>Now, from the app's clock, so tests can set it.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    public async Task<IReadOnlyList<string>> ProblemsAsync(IEnumerable<string> passRateSignOffs, CancellationToken cancellationToken)
    {
        var required = settings.RequiredSignOffs.Concat(passRateSignOffs).Distinct(StringComparer.Ordinal).ToList();
        var signOffs = SignOffs.Problems(QualityGateSettings.InAppFolder(settings.SignOffsFile), required,
            DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        return signOffs.Count > 0 ? signOffs : await GuardrailProblemsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Every guardrail check's problems; one that can't run is a problem too, so a release never skips it.</summary>
    private async Task<IReadOnlyList<string>> GuardrailProblemsAsync(CancellationToken cancellationToken)
    {
        var checks = guardrails.ToList();
        if (checks.Count == 0)
        {
            return settings.RequireGuardrail ? [NoGuardrail] : [];
        }

        var problems = new List<string>();
        foreach (var check in checks)
        {
            try
            {
                problems.AddRange(await check.CheckAsync(cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                problems.Add($"The guardrail check {check.Name} couldn't run: {ex.GetBaseException().Message}");
            }
        }

        return problems;
    }
}
