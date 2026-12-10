# Controlled Store fixtures

`Store.Api` is a minimal .NET 10 API and `Store.Web` is a React/TypeScript consumer. They are source-only controlled samples: no production credentials, no database, and no startup scripts are included. Build the API with `dotnet build tests/Fixtures/ControlledApps/Store.Api/Store.Api.csproj`. Install the web fixture dependencies with `npm --prefix tests/Fixtures/ControlledApps/Store.Web ci --ignore-scripts`, then run its `typecheck` script.

The deterministic 31-case analysis fixture manifest is in [`PullRequestScenarios/scenarios.json`](../PullRequestScenarios/scenarios.json). `ReviewScenarioFixtureTests` executes each determinate case through the real analysis engine and computes the confusion counts from observed outputs. It excludes unknown/incomplete results from binary precision and recall.
