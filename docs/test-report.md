# Independent QA test report

**Reviewed:** 10 December 2026
**Scope:** Backend and frontend suites, controlled .NET/React samples, deterministic analysis fixtures, security-relevant integration tests.

## Summary

- Created a controlled .NET 10 API and React/TypeScript consumer under [`tests/Fixtures/ControlledApps`](../tests/Fixtures/ControlledApps/README.md). Both build/typecheck locally without credentials or a database.
- Created **31 reproducible before/head change scenarios** in [`scenarios.json`](../tests/Fixtures/PullRequestScenarios/scenarios.json). The scenario test invokes the actual IntentLock, OpenAPI compatibility, EF migration, and dependency traversal implementations.
- Measured 27 determinate outcomes: **TP 18, FP 0, TN 9, FN 0**. Four invalid/incomplete cases correctly remain unknown and are excluded from binary metrics. Fixture-only precision and recall are both **100%**. This hand-authored scenario corpus is a regression set, not a representative estimate of field accuracy.
- Backend: final build on patched .NET 10.0.16 passed; **62 tests passed, 11 skipped, 0 failed**. The 11 skipped scenarios require `DEVSHIELD_TEST_POSTGRES` for a disposable PostgreSQL database.
- Frontend: typecheck, lint, 11 Vitest tests, 3 Playwright tests, production build and npm audit passed.
- Package vulnerability audit found and fixed a high severity .NET advisory. NuGet and npm audits subsequently returned no vulnerable packages. Docker image build was not run because Docker is unavailable.

## Fixture coverage

| Analysis area | Cases | Coverage represented |
|---|---:|---|
| IntentLock | 14 | Allowed scope, scope escape, protected path edits/deletes, rename endpoints, recursive wildcard, wildcard near miss, invalid path, incomplete comparison, trusted regression pass/fail/missing, case sensitivity, multiple allow patterns |
| API contracts | 9 | Removed operation, HTTP method replacement, required parameter, removed response property, optional response property, new operation, response type change, invalid contract, metadata-only edit |
| EF migration | 4 | Drop column, Down-only operation, rename column, nullable to required |
| Dependency graph | 4 | Explicit cross-repository provider/consumer edge, direct and transitive impact, disconnected node, cycle termination |
| **Total** | **31** | **27 determinate**, 4 incomplete/unknown |

Tests outside the fixture matrix also cover Roslyn/TypeScript scanning patterns, cycle/depth bounds, regression artifact provenance and hostile ZIP entries, GitHub App JWT and token caching, GitHub rate-limit handling, OAuth state/refresh logic, webhook intake, concurrent pipeline runs, idempotency and workspace/repository authorization. The database-backed tests are present but skipped in this environment. Two non-database webhook signature/event parsing tests were added and passed.

## Requested coverage status

| Area | Status in this run |
|---|---|
| Intent scope and protected-file changes | Executed against 14 deterministic fixtures; supported rule evaluator tests also passed. |
| API contract compatibility | Executed against 9 before/head fixtures; existing comparer tests passed. |
| Dependency traversal and explicit cross-repository edge | Executed against direct, transitive, disconnected and cyclic graph fixtures. The real persisted mapping/authorization integration test was skipped. |
| Schema risk | Executed against 4 EF migration fixtures; existing migration tests passed. |
| Regression result processing | Artifact digest/provenance/archive validation tests passed; IntentLock pass/fail/missing result fixtures passed. |
| Webhook validation | HMAC raw-body and event parsing tests passed. |
| Webhook idempotency / revocation | PostgreSQL integration scenario skipped. |
| Authentication / refresh token persistence | OAuth state, expiration, rotation and reuse integration scenario skipped because PostgreSQL was unavailable. |
| Workspace isolation / repository authorization | Source reviewed; PostgreSQL authorization integration scenarios skipped. |
| Background failures / concurrent analysis | Pipeline failure, retry, cancellation and concurrent-run PostgreSQL scenarios skipped. |
| Frontend integration | API-client tests and landing/auth/accessibility Playwright flows passed. Empty-repository and failed/partial report screens have no dedicated component test. |

## Exact commands and observed results

| Command | Result |
|---|---|
| .NET 10.0.405 `build backend/DevShield.sln -m:1` | Passed on temporary .NET 10.0.16 runtime, 0 warnings, 0 errors. |
| .NET 10.0.405 `test backend/DevShield.sln -m:1 --logger "console;verbosity=quiet"` | Passed: integration 19 passed / 11 skipped; unit 43 passed; overall 62 passed, 11 skipped, 0 failed. Skip reason: no disposable PostgreSQL URL in `DEVSHIELD_TEST_POSTGRES`. |
| .NET 10.0.405 `test tests/UnitTests/DevShield.UnitTests.csproj -m:1 --filter FullyQualifiedName~ReviewScenarioFixtureTests --logger "console;verbosity=detailed"` | Passed: 31 scenario cases; TP=18, FP=0, TN=9, FN=0; 4 indeterminate; measured analysis execution **363.22 ms** on the final observed run. |
| .NET 10.0.405 `build tests/Fixtures/ControlledApps/Store.Api/Store.Api.csproj -m:1` | Passed, 0 warnings, 0 errors. |
| `npm --prefix tests/Fixtures/ControlledApps/Store.Web ci --ignore-scripts` | Passed; 8 packages audited, 0 vulnerabilities after upgrading Vite to 7.3.8. |
| `npm --prefix tests/Fixtures/ControlledApps/Store.Web run typecheck` | Passed. |
| `npm --prefix tests/Fixtures/ControlledApps/Store.Web run build` | Passed. |
| `npm --prefix frontend run typecheck` | Passed. |
| `npm --prefix frontend run lint` | Passed. |
| `npm --prefix frontend test` | Passed: 4 files, 11 tests. |
| `npm --prefix frontend run test:e2e` | Passed: 3 tests (landing, axe accessibility, expired-session redirect). |
| `npm --prefix frontend run build` | Passed. Rolldown emitted a non-failing dependency directive warning. |
| `npm audit --audit-level=low` (frontend) | Passed, 0 vulnerabilities. |
| `npm audit --audit-level=low` (TypeScript analyzer) | Passed, 0 vulnerabilities. |
| `npm audit --audit-level=low` (controlled React app) | Passed, 0 vulnerabilities after Vite update. |
| `dotnet list backend/DevShield.sln package --vulnerable --include-transitive` | Passed, no vulnerable packages after .NET dependency update. |

The machine's global installation initially had SDK 10.0.302/runtime 10.0.10. A temporary .NET 10.0.405 SDK/runtime 10.0.16 was installed successfully, and the final build and test suite above used that patched runtime. Docker remains unavailable, so building the pinned container image and deployment remain unverified.

## Cases not verified end-to-end

PostgreSQL-dependent OAuth rotation, workspace isolation, repository authorization, webhook deduplication/revocation, cross-repository mapping persistence, and pipeline concurrency/recovery tests were skipped. No GitHub App credentials or controlled remote installation were available. Docker was unavailable. The frontend tests do not yet include dedicated empty-repository or failed/partial report component cases. See [known limitations](known-limitations.md).
