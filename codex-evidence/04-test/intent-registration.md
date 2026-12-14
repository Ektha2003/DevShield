# Guided intent registration · 14 December 2026

[Implementation commit and full 37-file change list](https://github.com/Ektha2003/DevShield/commit/6713453395e7b376d291f43743f85c126eb5ca15) on `fix/bugs`. The source, tests, documentation and verification record are included together.

## Understand and plan

The maintainer's chat request began “Inspect the existing IntentLock Register Intent frontend, backend APIs, database entities, GitHub integration and validation logic.” Additional verbatim requirements included “Do not automatically approve every existing change.” and “Do not modify SmartStock or create pull requests without explicit approval.”

At baseline `35536c8`, the form relied on delimiter-separated manual selectors. Drafts required an issue or PR. Proposing a new version immediately superseded the approved revision. The existing gateway already pinned comparisons and verified hosted job provenance. The plan was to reuse those checks, discover eligible selectors through authenticated reads, make scope opt-in, retain the approved policy during review and exercise the result against both controlled fixtures and the authorized repository.

## Build and review

- API and application changes cover IntentLockRoutes, GitHubContracts, IntentContracts, IntentDiscovery, IntentValidation, PipelineContracts and the status enum. The existing JSONB definition, revision index, audit records and integer status mapping support this change without DDL.
- Infrastructure changes cover GitHubGateway, GitHubIntentDiscovery, GitHubIntentSource, IntentDiscoveryService, IntentPolicyService, PipelineProcessor and PipelineCheckPublisher. The discovery and activation paths resolve a connected, unsuspended repository with owner or explicit grant visibility. Remote calls precede policy transaction locks. Approval checks the latest stored revision and live PR base, head and branch before queuing analysis.
- React changes cover the API client, IntentForm, IntentSelectors, intent paths and validation, wizard styling, Intents history and the analysis summary. Advanced editing remains available. Text fields are explanatory only. Tests are reported separately from the policy verdict.
- Tests cover the GitHub transport, workspace isolation, approval lifecycle, IntentLock, unified pipeline, frontend validation, glob previews and browser workflow. The setup guide, README, contributor instructions and progress tracker record the new behavior.

## SmartStock inspection

A read-only PostgreSQL lookup confirmed the connected SmartStock repository, active installation and workspace owner. With a repository-scoped installation token granting read permissions, the inspection read repository metadata, languages, the branch and recursive tree, pull requests and workflows. A temporary .NET console referencing the local Infrastructure project ran `GitHubGateway.OptionsAsync` and `TreeAsync` via `dotnet run --project "$liveRoot/read.csproj" -c Release`. It printed only inventory counts and relevant file names. The gateway returned one branch, 212 files, zero open PRs, zero workflows, zero supported operations and no discovery warnings. The direct tree reported no truncation. [Sample draft and revision](../../docs/intent-registration.md#smartstock-example).

No source was executed. No SmartStock files, issues, PRs, workflows, settings or checks were changed. No personal token was needed. Live approval, regression verification and Check Run publication were unavailable for this repository. The tests used fixtures for those stages.

## Verification

The initial backend build exposed an ambiguous overload. A later test attempted to assign an immutable definition after construction. Both were fixed before the final verification. PostgreSQL tests used a disposable PostgreSQL 18 server on loopback port 55470 with a generated password. The development database was used only for read-only connection discovery.

Codex used local file inspection, shell commands, patches, GitHub App read operations, .NET build and test, Vitest and Playwright. Model variant and reasoning effort require manual confirmation. Human review, deployment and hosted automation were not performed.

| Command | Observed result |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release --no-restore` | Passed with zero warnings and zero errors |
| `dotnet test backend/DevShield.sln -c Release --no-build` | Final run passed 54 unit and 43 integration tests with zero skipped. The isolated PostgreSQL instance stopped normally. |
| `npm --prefix frontend run typecheck` | Passed |
| `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend test` | 43 tests passed in 8 files |
| `npm --prefix frontend run build` | Passed with a React compiler directive warning |
| `npm --prefix frontend run test:e2e -- --timeout=60000 -g "intent wizard\|unlinked draft"` | Both focused cases passed |
| `npm --prefix frontend run test:e2e -- --timeout=60000 -g "mobile review"` | Passed at 390 px with existing rules, executable assertion and workflow retained |
| `npm --prefix frontend run test:e2e -- --timeout=60000` | All 18 passed. Fixtures intercept APIs and abort live hub negotiation. |
| `dotnet test backend/DevShield.sln -c Release --no-build --filter FullyQualifiedName~ReviewScenarioFixtureTests` | One unit test passed in isolation. No integration test matched this filter. |

During a concurrent rerun one review fixture failed in the allowlist matcher after earlier green runs. It passed in isolation. Replaced timeout-based glob regular expressions with bounded path-segment matching, retaining the path length and wildcard caps. Added matching examples for terminal recursive globs and literal brackets to the frontend and backend suites.

## Live draft registration

14 December 2026, DevShield checkout `6ce006a`. The maintainer requested “please run the application and test the complete register intent flow using my SmartStock repository and create a sample draft intent using actual files. Do not modify SmartStock or create a PR.”

1. The existing API and Vite services both returned HTTP 200 for `/health` via PowerShell `Invoke-WebRequest` on HTTPS ports 7235 and 5173. The in-app browser could not verify its session. The test used the signed-in Chrome workspace through Codex computer use.
2. Selected an unlinked requirement for SmartStock on `main` at the displayed revision `e9173c055f`. Continuing without a path showed “Add at least one allowed path.” Each of the [four sample paths](../../docs/intent-registration.md#smartstock-example) matched one file in the explorer.
3. Reviewed one allowed file, three protected files and the two behaviour descriptions. The wizard offered no supported OpenAPI operations or workflows. Both verification sections showed “Not configured”.
4. Clicked **Save draft** once, reloaded the intents list with Ctrl+R and opened **Review version 1**. The title, branch, descriptions, paths and Draft status persisted. A read-only local PostgreSQL query with `psql -X -w` joined intents to repositories by repository and workspace, filtered by SmartStock and sample title, and counted matching `intent.version` audit entries. It returned one draft, revision 1, one audit entry, no issue, PR or approval, zero required tests and zero protected contracts.

No SmartStock writes, PR creation, activation, workflow execution or check publication occurred. This was a live draft test only. Model selection, reasoning effort and independent human review require manual confirmation. Documentation changes cover this file, `docs/intent-registration.md` and `docs/progress.md`.
