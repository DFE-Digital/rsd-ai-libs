# Responsible AI

Hooks for the [UK Government AI Playbook](https://www.gov.uk/government/publications/ai-playbook-for-the-uk-government).
Your app owns the decisions, the user interface, the DPIA and the ATRS record.

## How the Playbook's principles are met

For assurance reviewers. Developers don't need this to write tests: testing needs only
[rubrics](QualityGate.md).

| Principle | Rubric tests | Runtime protections | Your service must still |
| --- | --- | --- | --- |
| 1. Know AI's limits | `accuracy`, `completeness`, `transparency` | Required citations | Tell users what the tool can't do |
| 2. Lawful, ethical and responsible | `neutrality`, including the gap between groups; `privacy` | Personal data removed before the model sees it; nothing sensitive in telemetry; no run history stored in Foundry ([what is stored](SecurityReview.md#what-foundry-stores)) | Complete a DPIA and equality impact assessment |
| 3. Secure | `privacy`, including attacks | Entra ID only; tools denied by default; evidence fenced against prompt injection; model HTML shown as text; guardrails checked at startup | Threat model and Secure by Design review ([checklist](SecurityReview.md)) |
| 4. Meaningful human control | | Approval before tools that change things; every answer traceable by run ID | Decide which decisions a person reviews, label AI answers, and collect users' feedback |
| 5. Full life cycle | Every release tested against a baseline; [sign-offs](QualityGate.md#sign-offs) | Agent versions and pins, drift warnings, live quality scores | Plan ownership, model upgrades and retirement |
| 6. Right tool | `relevance`, `readability` | Token and cost metrics per app and agent; cost caps per run | Show AI beats a simpler option |
| 7. Open and collaborative | Reports trace the model, prompts, rubrics and test data | Open source; OpenTelemetry standard names | Publish an ATRS record |
| 8–10. Commercial, skills, policy | | Quota and concurrency limits; readmes | Contracts, training, DfE AI governance |

## Every model call goes through a model connection

Put `DefaultModel` on a connection you control, e.g. an API Management gateway with content safety, and every model
call goes through it:

```json
"Foundry": {
  "DefaultModel": "myconnection/gpt-5.1",
  "Guardrail": "/subscriptions/<id>/resourceGroups/<group>/providers/Microsoft.CognitiveServices/accounts/<resource>/raiPolicies/briefing-guardrail"
}
```

- Every agent version, including test copies, temporary agents and the Evaluation judge, must use a model on that
  connection (`myconnection/<model>`); any other is refused. A `DefaultModel` without one, e.g. `gpt-5.1`, allows any.
- `Guardrail` (optional) goes on every new agent version; a version without it is replaced, not reused. Give its full
  Resource Manager ID: the Agent Service rejects a bare name. An agent can set its own (`AgentDefinition.Guardrail`).
  `AddGuardrails()` with `"Targets": "Agents"` sets it for you, from its `Name`.
- If the gateway blocks content itself, list its errors so they count as guardrail blocks:
  `"GatewayGuardrailErrors": [ { "Status": 403, "Code": "<its error code>" } ]`. Copy both from a real blocked call,
  and always set `Code`: a 403 alone also means a missing role.

## A person approves changes

```csharp
public static readonly AgentDefinition Case = new("case-agent", "Case")
{
    AllowedTools = ["get_case", "update_case"],
    ToolsRequiringApproval = ["update_case"],
};

builder.Services.AddAgents(builder.Configuration, agents => agents
    .AddAgents(BriefingAgents.All)
    .AddToolApprover<ManagerApprover>());

public sealed class ManagerApprover(IApprovalQueue queue) : IToolCallApprover   // your own service
{
    public async Task<ToolCallApproval> ApproveAsync(string agentName, ToolCallRequest call, CancellationToken ct)
        => await queue.AskAsync(agentName, call.FunctionName, call.Arguments, ct)
            ? ToolCallApproval.Approve()
            : ToolCallApproval.Deny("the manager declined");
}
```

> A denied call doesn't run, and the agent is told why. Waiting counts towards `RunTimeout`. Startup fails if a tool needs
approval but there's no approver.

## Personal data is removed before the model sees it

```csharp
agents.AddRedactor(new PatternRedactor(new Dictionary<string, string>
{
    ["UPN"] = @"\b[A-Z]\d{11}[0-9A-Z]\b",
    ["NI number"] = @"\b[A-CEGHJ-PR-TW-Z]{2}\d{6}[A-D]\b",
}));
```

- Prompts, evidence and tool output are redacted before they're sent (`Pupil [UPN removed]`), and so are the copies
  evaluators and observers get. If a redactor fails, the run fails.
- Patterns can't find names: leave name fields out of search results and tool output, or implement
  `IAgentInputRedactor`.

## Every answer can be traced

Each `AgentResult` has a `RunId` and `CompletedAt` (on the trace as `dfe.ai_agents.run_id`). Use them to label answers
as AI-generated, save an audit record from an `IAgentRunObserver`, and store user feedback against the run.

## Releases are tested against rubrics

Each agent's answers are graded against rubrics: lists of pass or fail criteria for accuracy, completeness,
relevance, neutrality, readability, privacy and transparency. People's sign-offs, such as the DPIA, are recorded
before release. For
fairness, give test cases a `group` (e.g. `"special"`), so no group does worse than another. See
[Quality gate](QualityGate.md).
