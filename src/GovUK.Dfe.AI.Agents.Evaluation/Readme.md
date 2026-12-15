# GovUK.Dfe.AI.Agents.Evaluation

Tests your [GovUK.Dfe.AI.Agents](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/src/GovUK.Dfe.AI.Agents/Readme.md)
agents before release, and scores a sample of live answers.

```sh
dotnet add package GovUK.Dfe.AI.Agents.Evaluation
```

## Test before release

Each answer is graded against **rubrics**: pass or fail criteria for accuracy, completeness, relevance, neutrality,
readability, privacy and transparency.

```text
TestCases/
  data.json          made-up records, shared by every agent
  <agent>/
    cases.json       questions the agent must answer well
    attacks.json     inputs the guardrail must block
    rubrics.json     extra criteria for this agent (optional)
```

```csharp
builder.Services.AddAgents(builder.Configuration, agents => agents
    .AddAgents(MyAgents.All)
    .AddGuardrails()
    .AddQualityGate(gate => gate
        .AddCheck<MyCheck>()                         // your own checks (optional)
        .BuildPromptWith<MyTestPromptBuilder>()));   // turns a case and its records into your real prompt (optional)

// In your pipeline's console app: 0 pass or warning, 1 fail, 2 couldn't run.
return await QualityGateConsole.RunAsync(host.Services, ct);
```

| Result | When |
| --- | --- |
| **Fail** | A critical criterion fails, a criterion's pass rate is too low, an attack isn't blocked, or a group is served worse |
| **Warning** | Lower than the baseline |
| **Pass** | Otherwise |

Each run writes its reports to `evaluation-reports/`, in place of the last run's. Copy a passing `<agent>.json` into `Baselines/` to set the bar.
Check the files in a unit test, free: `Assert.Empty(TestCaseFiles.Validate("TestCases", configuration, ["my-check"]));`

How to write test data, cases and rubrics, with examples and every setting:
[Quality gate](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/QualityGate.md).

## Score live answers

A judge model scores a share of live answers from 1 to 5, so you see quality drop after a prompt or model change:

- **Groundedness:** is the answer supported by the evidence?
- **Relevance:** does it answer the question?

```csharp
agents.AddQualityEvaluation();
```

| Setting (`AiAgents:Evaluation`) | Default | Purpose |
| --- | --- | --- |
| `JudgeModel` | `Foundry:DefaultModel` | The judge. On a model connection, it must be the same one |
| `SampleRate` | `0.05` | Share of live runs scored, 0 to 1 |

Scoring runs in the background, so answers aren't slowed. If the judge falls behind, extra samples are dropped.

## Metrics

Recorded under `AgentTelemetry.SourceName`, so the core package's OpenTelemetry setup collects them:

| Metric | Records |
| --- | --- |
| `dfe.ai_agents.evaluation.score` | Each live score, by agent, version and metric |
| `dfe.ai_agents.evaluation.samples_dropped` | Samples not scored because the judge fell behind. If it rises, lower `SampleRate` |
| `dfe.ai_agents.quality_gate.case_runs` | Quality gate case runs, by case, group and outcome |
| `dfe.ai_agents.quality_gate.pass_rate` | Each criterion's pass rate, by rubric and criterion |
| `dfe.ai_agents.quality_gate.agents` | Agents tested, by outcome: pass, warning or fail |

Queries: [Telemetry](https://github.com/DFE-Digital/rsd-ai-libs/blob/main/docs/Telemetry.md#release-metrics).

## Good to know

- **Cost:** each judge question is one model call.
- **You need** nothing beyond core: the judge uses the same Foundry project and identity.
- **Storage:** judge calls store no run history in Foundry.
- **Your own live scorer:** `agents.AddQualityEvaluation(evaluator: new MyEvaluator())`, with any
  Microsoft.Extensions.AI `IEvaluator`.
- **No safety scores:** use the Guardrails package to block harmful content.
