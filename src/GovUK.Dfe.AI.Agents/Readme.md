# GovUK.Dfe.AI.Agents

Run Azure AI Foundry agents from .NET. Every run is checked, size-limited and concurrency-limited, and records its
tokens and cost. Run history stays in your app; agent definitions and versions are stored in Foundry.

## Packages

Install core, plus only the add-ons you need.

| Package                                                                                                                               | Adds                                          | Register with             |
| ------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------- | ------------------------- |
| `GovUK.Dfe.AI.Agents`                                                                                                                 | Agents, runs, answer checks, limits, telemetry | `AddAgents(...)`          |
| [`GovUK.Dfe.AI.Agents.Mcp`](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/src/GovUK.Dfe.AI.Agents.Mcp/Readme.md)               | Tools from your own MCP servers               | `.AddMcpServers()`        |
| [`GovUK.Dfe.AI.Agents.AISearch`](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/src/GovUK.Dfe.AI.Agents.AISearch/Readme.md)     | Evidence from Azure AI Search, with citations | `.AddAISearch()`          |
| [`GovUK.Dfe.AI.Agents.Evaluation`](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/src/GovUK.Dfe.AI.Agents.Evaluation/Readme.md) | Testing before release, and live scoring      | `.AddQualityGate()`       |
| [`GovUK.Dfe.AI.Agents.Guardrails`](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/src/GovUK.Dfe.AI.Agents.Guardrails/Readme.md) | Foundry guardrails on your models or agents   | `.AddGuardrails()`        |

## What you need

- .NET 10.
- An Azure AI Foundry project with a model deployment, or a connection to one, e.g. `myconnection/gpt-5.1`.
- An identity with **Foundry User** on the project: the app's managed identity (recommended) or a service principal.
  See [Access](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Access.md).
- Application Insights or another OpenTelemetry backend: startup fails unless token usage is recorded.

## Quick start

### 1. Install

```sh
dotnet add package GovUK.Dfe.AI.Agents
dotnet add package Azure.Monitor.OpenTelemetry.AspNetCore
```

### 2. Configure

```json
{
  "AiAgents": {
    "ApplicationName": "briefing-tool",
    "Foundry": {
      "Endpoint": "https://<resource>.services.ai.azure.com/api/projects/<project>",
      "DefaultModel": "<connection>/gpt-5.1"
    },
    "PromptFiles": {
      "SystemPrompts": { "Ofsted": "Prompts/Ofsted.md", "Synthesis": "Prompts/Synthesis.md" }
    }
  }
}
```

Set each prompt file to _Copy to output directory_. Every other setting has a default:
see [Settings](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Settings.md).

### 3. Register

```csharp
builder.Services.AddAgents(builder.Configuration, agents => agents
    .AddAgents(BriefingAgents.All)
    .UseCredential(new ManagedIdentityCredential()));   // in Azure; DefaultAzureCredential locally

builder.Services.AddOpenTelemetry()
    .UseAzureMonitor()
    .WithTracing(t => t.AddSource(AgentTelemetry.SourceName))    // GovUK.Dfe.AI.Agents.Diagnostics
    .WithMetrics(m => m.AddMeter(AgentTelemetry.SourceName));
```

A missing or invalid setting fails startup with one error listing every problem.

### 4. Define agents

```csharp
public sealed record OfstedFindings(string Rating, IReadOnlyList<string> Strengths);

public static class BriefingAgents
{
    public static readonly AgentDefinition Ofsted = new("ofsted-agent", SystemPromptKey: "Ofsted")
    {
        OutputSchema = AgentOutputSchema.For<OfstedFindings>("ofsted_findings"),   // optional typed answer
    };

    public static readonly AgentDefinition Synthesis = new("synthesis-agent", "Synthesis");

    public static AgentDefinition[] All => [Ofsted, Synthesis];
}
```

### 5. Run

```csharp
public sealed class BriefingService(IAgentService agents)
{
    public async Task<string> CreateAsync(string urn, string report, CancellationToken ct)
    {
        var ofsted = await agents.RunAsync(BriefingAgents.Ofsted, $"Summarise the latest inspection for URN {urn}.",
            evidence: report, cancellationToken: ct);
        var findings = ofsted.ReadOutputAs<OfstedFindings>();

        var briefing = await agents.RunAsync(BriefingAgents.Synthesis, $"Write a briefing. Rating: {findings.Rating}.",
            evidence: ofsted.Output, cancellationToken: ct);
        return briefing.Output!;
    }
}
```

Put instructions in the prompt, and anything untrusted (documents, search results, other agents' answers) in
`evidence`: it's fenced as data, so it can't act as an instruction.

## Running agents

| `IAgentService`              | Use for                                     | When an agent fails                                   |
| ---------------------------- | ------------------------------------------- | ----------------------------------------------------- |
| `RunAsync`                   | One agent                                   | Throws                                                |
| `RunStreamingAsync`          | One agent, its answer shown as it's written | Throws at the end                                     |
| `RunParallelAsync`           | Independent agents                          | It gets a fallback result; the others carry on        |
| `RunSequentialAsync`         | A chain, e.g. draft then review             | It gets a fallback; the next gets the last good answer |
| `ProvisionAsync`             | A [provisioning job](#environments-and-versions) | Throws                                           |

`results.ToTokenUsageSummary()` totals tokens and cost.

| `AgentDefinition`          | Meaning                                                                                       |
| -------------------------- | --------------------------------------------------------------------------------------------- |
| `Name`                     | The agent's name in Foundry, unique per app                                                   |
| `SystemPromptKey`          | Its key under `PromptFiles:SystemPrompts`                                                     |
| `IsManagedAgent`           | `true` (default): kept and reused. `false`: created and deleted on every run                  |
| `AllowedTools`             | The only tools it may call. Empty (default): none                                             |
| `ToolsRequiringApproval`   | Tools that run only once a person approves ([how](#a-person-approves-tool-calls))             |
| `OutputSchema`             | A strict JSON schema for a typed answer, read with `ReadOutputAs<T>()`                        |
| `Validate`                 | An [answer check](#answer-checks)                                                             |
| `RequiredCitations`        | `true` (default): the model must cite numbered evidence, and readers see links to the sources |
| `PresentOutput`            | [Checked as users see it](#checked-as-users-see-it)                                           |

**Streaming:** `await foreach (var update in agents.RunStreamingAsync(...))` gives `update.Text` as it's written and
`update.Result` last. Checks run at the end, so a failed check throws with no retry: discard what you showed.

**Tools:** implement `IAgentToolProvider` and add it with `agents.AddTools(...)`; your app runs the calls with its own
credential, so Foundry never sees a tool's address or credential. For MCP servers, use the Mcp add-on.

| Also available                 | How                                                                                                            |
| ------------------------------ | -------------------------------------------------------------------------------------------------------------- |
| Web search                     | `agents.AddTools("news-agent", new WebSearchToolProvider())`; `WebSearchLocation.ForCity(town)` for another place |
| A one-off agent                | `IAgentRuntimeService.RunEphemeralAsync(new AgentSpec { ... }, prompt)`, deleted after its run                  |
| Clean up after a crash         | `runtime.DeleteOrphanedEphemeralAgentsAsync(TimeSpan.FromMinutes(30), ct)` on a schedule; needs `RunTimeout`   |
| Agents built in code           | Subclass `ManagedAgentProviderBase`, add with `agents.AddAgentProvider<T>()`                                    |
| User prompt templates          | `PromptFiles:UserPrompts` with `{{Name}}` placeholders, filled by `IPromptTemplateBuilder.Build("Key", values)`; values aren't fenced |
| Cost per run                   | `"Pricing": { "Models": { "gpt-5.1": { "CostPer1kTokensInput": 0.001, "CostPer1kTokensOutput": 0.008 } } }`, then `result.Cost` |

## Answer checks

`Validate` returns why an answer is wrong, or `null` if it's fine. A failed answer is sent back once with the reason;
if it fails again, the run fails.

```csharp
Validate = r => r.ReadOutputAs<OfstedFindings>().Rating is "Outstanding" or "Good" or "Requires improvement" or "Inadequate"
    ? null : "Rating must be an Ofsted grade.",
```

Every answer is also cleaned so it's safe to show as Markdown or HTML: images become their alt text, HTML the model
writes is shown as text, and links without a full `https://` address become text.

### Checked as users see it

If your app changes the answer before showing it, e.g. removes a marker, give that step as `PresentOutput`:

```csharp
PresentOutput = BriefingPresenter.AsShown,
```

The quality gate and live scoring then grade what users read. A run still returns the raw answer.

## Testing agents

Test agents before release with the Evaluation add-on. See
[Quality gate](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/QualityGate.md).

In unit tests, substitute `IAgentService`:

```csharp
agents.RunAsync(BriefingAgents.Ofsted, Arg.Any<string>(), Arg.Any<AgentEvidence?>(), Arg.Any<CancellationToken>())
    .Returns(new AgentResult { AgentName = "ofsted-agent", Output = """{"rating":"Good","strengths":[]}""" });
```

Tests that start the host set `"RequireTokenUsageTelemetry": false`.

## Protections

### Model connection

Set `Foundry:DefaultModel` to a model on a connection you control, e.g. behind an API Management gateway with content
safety. Every agent and judge must then use that connection; any other model is refused.

### A person approves tool calls

```csharp
AllowedTools = ["get_case", "update_case"],
ToolsRequiringApproval = ["update_case"],

agents.AddToolApprover<ManagerApprover>();   // your IToolCallApprover: Approve() or Deny("why")
```

A denied call doesn't run, and the agent is told why. Startup fails if a tool needs approval but there's no approver.

### Personal data removed before the model sees it

```csharp
agents.AddRedactor(new PatternRedactor(new Dictionary<string, string> { ["UPN"] = @"\b[A-Z]\d{11}[0-9A-Z]\b" }));
```

The prompt, evidence and tool output are redacted before they're sent. Patterns can't find names: leave name fields
out of evidence, or implement `IAgentInputRedactor`.

### Every answer traceable

Each `AgentResult` has a `RunId` (also on the trace) and `CompletedAt`. Use them to label answers as AI-generated,
keep an audit record with an `IAgentRunObserver`, and store users' feedback.

## Environments and versions

- **A Foundry project per environment (simplest):** each environment builds its own agent versions.
- **One shared project:** staging and production pin the tested version, e.g. `"VersionPins": { "ofsted-agent": "3" }`.
- **Centrally managed agents:** a provisioning job calls `agents.ProvisionAsync(...)`, and each app lists the versions
  it runs under `ExternallyManagedAgents`.

## More

| Topic                                     | See                                                                                                      |
| ----------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| Every setting and its default             | [Settings](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Settings.md)                        |
| Limits, concurrency and rate limits       | [Limits](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Limits.md)                            |
| Metrics, traces, cost and queries         | [Telemetry](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Telemetry.md)                      |
| Credentials and roles                     | [Access](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Access.md)                            |
| What Foundry stores, and the security review | [Security review](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/SecurityReview.md)        |
| Steps to put an agent live                | [Ship an agent](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/ShipAnAgent.md)                |
