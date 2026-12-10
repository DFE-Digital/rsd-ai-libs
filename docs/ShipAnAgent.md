# Ship an agent

From an empty project to an agent in production that is protected, tested against rubrics and watched for quality.
Follow the five steps in order; each links to the detail.

| Step | You end up with | Package |
| --- | --- | --- |
| [1. Build](#1-build) | An agent that answers from evidence, with checked, cited answers | Core |
| [2. Protect](#2-protect) | Harmful content, attacks and personal data stopped before and after the model | Guardrails, core |
| [3. Prove](#3-prove) | Test cases graded against rubrics, and a decision: Pass, Warning or Fail | Evaluation |
| [4. Release](#4-release) | A pipeline that deploys only what passed, with sign-offs on record | Evaluation |
| [5. Watch](#5-watch) | Live quality scores, blocks and cost, with alerts | Core, Evaluation |

The [production checklist](#production-checklist) at the end lists what must be true before go-live.

## Before you start

| You need | Who sets it up | Details |
| --- | --- | --- |
| A Foundry project per environment, with a model deployment or connection | Platform team | [Core readme](../src/GovUK.Dfe.AI.Agents/Readme.md#what-you-need) |
| A managed identity for the app, with **Foundry User** on the project | Platform team | [Access](Access.md#roles) |
| Application Insights | Platform team | Startup fails unless token usage is recorded |
| A guardrail, created once by a provisioning job or Bicep | Platform team | [Guardrails readme](../src/GovUK.Dfe.AI.Agents.Guardrails/Readme.md#apply-once-check-everywhere) |
| A DPIA started, and a named Senior Responsible Owner | Service owner | Needed before release, not before building |

## 1. Build

```sh
dotnet add package GovUK.Dfe.AI.Agents
dotnet add package Azure.Monitor.OpenTelemetry.AspNetCore
```

```csharp
public static class MyAgents
{
    public static readonly AgentDefinition Ofsted = new("ofsted-agent", SystemPromptKey: "Ofsted");
    public static AgentDefinition[] All => [Ofsted];
}

builder.Services.AddAgents(builder.Configuration, agents => agents.AddAgents(MyAgents.All));

var result = await agents.RunAsync(MyAgents.Ofsted, "Summarise the latest inspection.", evidence: report, cancellationToken: ct);
```

Three rules make everything later work:

- **Instructions in `prompt`, untrusted material in `evidence`.** Documents, search results and other agents' answers
  go in evidence, where they're fenced as data. Never paste them into the prompt.
- **Keep citations on** (`RequiredCitations`, the default) when the agent answers from evidence: readers see where each
  fact came from, and the tests check it.
- **Check what you can in code** with `Validate` or an `OutputSchema`. A wrong answer gets one retry, then the run fails.

Full set up, streaming, tools and settings: [core readme](../src/GovUK.Dfe.AI.Agents/Readme.md).

## 2. Protect

Each risk has one control that stops it. Turn on every row that applies to your agent:

| Risk | Stopped by | Turn on |
| --- | --- | --- |
| Harmful content, jailbreaks in the question | Foundry guardrail | `.AddGuardrails()` with `AiAgents:Guardrails` |
| Instructions planted in evidence | Prompt Shields scan | `"ScanEvidence": true` |
| Instructions planted in tool output | Prompt Shields scan | `"ScanToolOutput": true` (agents with tools) |
| Your own blocked terms, e.g. code names, case references | Blocklists | `"Blocklists"`, and `"CheckBlocklists": true` |
| Personal data reaching the model | Redaction | `agents.AddRedactor(new PatternRedactor(...))` |
| An agent changing data on its own | Human approval | `ToolsRequiringApproval` and `.AddToolApprover<T>()` |
| An agent calling tools it shouldn't | Tools denied by default | List only what it needs in `AllowedTools` |
| Unsafe HTML, images or links in answers | Answer cleaning | Always on |
| Runaway cost or load | Limits | `MaxOutputTokensPerRun`, `MaxRunsPerInstance`, `RunTimeout` |

```json
"AiAgents": {
  "Guardrails": {
    "SubscriptionId": "<subscription id>",
    "ResourceGroup": "<resource group>",
    "Name": "my-service-guardrail",
    "Deployment": "gpt-5.1",
    "ScanEvidence": true,
    "ScanToolOutput": true,
    "CheckBlocklists": true,
    "Blocklists": {
      "pupil-ids": { "Patterns": [ "\\b[A-Z]\\d{11}[0-9A-Z]\\b" ] }
    }
  }
}
```

- **Fails closed:** if the guardrail is missing or weakened, startup fails; if input can't be scanned, the run fails
  rather than sending it.
- **One list of sensitive data:** put personal data patterns in `Blocklists`, and the guardrail blocks them at
  runtime. Use `AddRedactor` with the same patterns to remove them from input before the model sees it. The tests'
  `privacy` rubric checks no answer contains personal data.
- **Names can't be found by patterns:** leave name fields out of search results and tool output.

Details: [Guardrails readme](../src/GovUK.Dfe.AI.Agents.Guardrails/Readme.md),
[Responsible AI](ResponsibleAI.md), [Security review](SecurityReview.md).

## 3. Prove

A control you haven't tested isn't a control. **Follow [Quality gate](QualityGate.md)**: it's everything you need.
In short:

1. Put made-up records in `TestCases/data.json`.
2. Write each agent's `cases.json` (questions, with the rubrics to grade them on) and `attacks.json`.
3. Add a small console project, e.g. `MyService.AgentTests`, that calls `AddQualityGate()` and `IQualityGate.RunAsync`.
4. Check your files in a unit test: `Assert.Empty(TestCaseFiles.Validate("TestCases"));`

If the agent calls tools, also prove `ScanToolOutput` with a test tool that returns a planted instruction, and record
it in the [security sign-off](SecurityReview.md#sign-off-checklist) (check 5.2).

When a run fails, read the reasons in `evaluation-reports/<run id>/<agent>.md`. **Fix the agent, not the bar.**

## 4. Release

### Pipeline

Run the tests before deploying, and make deployment depend on them:

```yaml
agent-tests:
  environment: ai-evaluation
  steps:
    - run: dotnet run -c Release --project src/MyService.AgentTests
    - uses: actions/upload-artifact@v4
      if: always()
      with: { name: agent-tests, path: evaluation-reports/, retention-days: 400 }
deploy:
  needs: agent-tests   # a failed run never deploys
```

### Sign-offs

Reviews that can't be automated, e.g. the DPIA and the [security sign-off](SecurityReview.md#sign-off-checklist),
are recorded by a person in `Governance/approvals.json`, kept in the repository and protected with CODEOWNERS. List
them in `RequiredSignOffs`, and the run fails until each is recorded with its evidence. Format:
[Sign-offs](QualityGate.md#sign-offs).

### After the first good release

Copy its report into `Baselines/` in a pull request. Every later release is held to it, so a prompt or model change
that makes answers worse is caught.

### Versions

Pin the tested agent version in production (`"VersionPins"`), set `"KeepLatestVersions": 3`, and fix the model
version. See [Environments and versions](../src/GovUK.Dfe.AI.Agents/Readme.md#environments-and-versions).

## 5. Watch

The tests prove the agent at release; live monitoring shows when it drifts.

| Watch | How | Act when |
| --- | --- | --- |
| Answer quality | `AddQualityEvaluation()` with `"SampleRate": 0.05` scores a share of live answers | Groundedness or relevance falls below your release minimum |
| Blocks | `dfe.ai_agents.guardrail.blocks` | Blocks rise: an attack, or the guardrail blocking real users |
| Failures and latency | Run errors and durations | Errors or timeouts rise |
| Cost | Token and cost metrics per agent | Cost per run rises after a change |
| User feedback | Store it against each answer's `RunId` | Complaints about a kind of question: add a test case |

Ready-made queries for each: [Telemetry](Telemetry.md#queries). Set Application Insights alerts on the first three.

**When live quality drops:** find the low-scoring runs, add their kind of question as test cases, fix the agent, and
release through the tests again. The new cases keep it fixed.

## Production checklist

| Area | Must be true | Where |
| --- | --- | --- |
| Identity | Managed identity; only the roles each package needs | [Access](Access.md) |
| Protection | Guardrail on every deployment; `ScanEvidence` on; `ScanToolOutput` on if the agent has tools | [Step 2](#2-protect) |
| Personal data | Redactors and blocklists cover your data; names kept out of evidence | [Responsible AI](ResponsibleAI.md#personal-data-is-removed-before-the-model-sees-it) |
| Human control | Every tool that changes data needs approval | [Responsible AI](ResponsibleAI.md#a-person-approves-changes) |
| Evidence | Test cases for your main questions, each group, personal data and each attack, checked in a unit test | [Step 3](#3-prove) |
| Decision | The test run passes, and deployment depends on it | [Step 4](#pipeline) |
| Sign-offs | DPIA and security review recorded | [Sign-offs](#sign-offs) |
| Traceability | Reports kept for 400 days; versions pinned | [Step 4](#4-release) |
| Monitoring | Live scoring on; alerts on quality, blocks and errors | [Step 5](#5-watch) |
| Your page | Answers labelled as AI-generated; links show their domain; failed streamed answers removed | [Security review](SecurityReview.md#streamed-answers) |

## What stays with your team

The library makes these easier but can't do them for you:

- **Decide whether AI is the right tool,** and which decisions a person must review.
- **Tell users** what the tool is, what it can't do, and how to report a problem.
- **Complete the DPIA, equality impact assessment and ATRS record.**
- **Own the agent after launch:** model upgrades, prompt changes through the tests, and retirement.

See [Responsible AI](ResponsibleAI.md#how-the-playbooks-principles-are-met) for how each Playbook principle is shared
between the library and your service.
