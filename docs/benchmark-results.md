# Benchmark and scenario metrics

**Date:** 10 December 2026. **Host:** Windows workstation, .NET 10 target, Node/npm local environment. No database, external GitHub calls, Docker, or repository test execution is included in these numbers.

## Reproducible analysis fixture run

Command:

```powershell
$DEVSHIELD_DOTNET_EXE = Join-Path $env:TEMP 'devshield-dotnet-sdk-10.0.405-clean/dotnet.exe'
& $DEVSHIELD_DOTNET_EXE test tests/UnitTests/DevShield.UnitTests.csproj -m:1 --filter FullyQualifiedName~ReviewScenarioFixtureTests --logger "console;verbosity=detailed"
```

Observed from one test run:

| Measure | Result |
|---|---:|
| Scenarios loaded | 31 |
| Determinate scenarios | 27 |
| Incomplete/unknown scenarios | 4 |
| True positives | 18 |
| False positives | 0 |
| True negatives | 9 |
| False negatives | 0 |
| Fixture precision | 100% (18 / 18) |
| Fixture recall | 100% (18 / 18) |
| Analysis execution time | 363.22 ms |

The timing covers loading the JSON fixtures and running the pure in-process analysis calls in the test method on the .NET 10.0.16 runtime. It is a single observation without warm-up/repetition or percentile statistics. It is not a service latency or throughput benchmark.

Scenario-area counts among determinate cases: graph 4, IntentLock 11, EF migration 4, OpenAPI 8. The four indeterminate cases are traversal/invalid path, incomplete comparison, absent trusted test evidence, and invalid contract. The true/false labels are explicit fixture expectations designed around the supported patterns. Precision/recall here must not be generalized to customer repositories, live GitHub data, unsupported syntax or production failure probabilities.

## Product coverage boundary

No production-scale corpus, load test, authenticated multi-tenant database run, live GitHub API measurement, latency percentile, throughput, memory peak, or service availability measurement was collected. These metrics remain **not measured**. The fixture corpus is reproducible at [`tests/Fixtures/PullRequestScenarios/scenarios.json`](../tests/Fixtures/PullRequestScenarios/scenarios.json) and runs through `ReviewScenarioFixtureTests`.
