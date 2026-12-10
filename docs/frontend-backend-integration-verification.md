# Frontend to backend integration verification

**Date:** 10 December 2026  
**Scope:** Frontend API client, current backend OpenAPI contract, relevant UI states, backend and frontend automated suites.

## Result

The route and DTO review found and fixed one user-visible response-shape mismatch: repository file and endpoint inventory responses are nested as `{ scanId, page: { items, nextCursor } }`, while the frontend had read them as direct pages. The client and repository detail page now read the nested page; a client test covers the wrapper. Backend route metadata now publishes concrete response schemas for the APIs used by the client, and the connect request casing matches `ConnectRepositoryRequest.gitHubRepositoryId`.

No live authenticated GitHub-to-database journey could be verified in this environment. The API OpenAPI document is available, but health reports database unavailable, no GitHub App credentials are configured, and Docker is unavailable. The automated code suites pass; PostgreSQL and configured GitHub integration cases remain skipped.

## Contract inspection

- Fetched `http://127.0.0.1:5071/openapi/v1.json` from the locally running API. It returned OpenAPI **3.1.1** and **52 paths**.
- Confirmed the client route strings against the route groups in `GitHubAuthRoutes`, `GitHubIntegrationRoutes`, `RepositoryScanRoutes`, `IntentLockRoutes`, `PipelineRoutes` and `CodeRippleRoutes`.
- Added typed OpenAPI response metadata for auth, GitHub integration, scan inventory, IntentLock, CodeRipple and pipeline routes. The resulting document includes schemas for `SignedInUser`, `ConnectRepositoryRequest`, `ScanInventoryPageOfScanFileSummary`, `PipelineReport`, `RippleGraphView`, `IntentView`, `RuleView`, dashboard DTOs, and related response types.
- Verified the scan inventory payload shape and updated client/page usage. `ConnectRepositoryRequest` uses JSON property `gitHubRepositoryId` (System.Text.Json web camel casing), now matched by the API client.
- Enum values use string serialization and frontend rule values match the backend `ProtectionRuleType` enum.
- Pagination shape is `Page<T> { items, nextCursor }`, with optional `cursor` and `pageSize` query values. The client handles the returned first page but the UI does not yet provide next-page navigation.
- Attempted `npm install --no-save openapi-typescript`. npm rejected `openapi-typescript@7.13.0` because its TypeScript peer range is 5.x and this workspace has TypeScript 7.0.2. No dependency changes were retained. OpenAPI DTOs are published and the handwritten API models were reconciled instead.

## Observed local endpoint behavior

- `GET /api/v1/auth/me` without a session returned **401**.
- `GET /api/v1/repositories?workspaceId=...` without a session returned **401**.
- `GET /api/v1/dashboard/summary?workspaceId=...` without a session returned **401**.
- `GET /health` returned **503** because PostgreSQL is not configured/available to the app.
- User Secrets reported no configured secrets. Docker was not installed in the environment.
- OAuth and App setup endpoints were not used to create real GitHub credentials or installations.

## Automated checks

| Command | Observed result |
|---|---|
| `dotnet build backend/DevShield.sln -m:1` | Passed, 0 warnings and 0 errors after stopping the local API process that initially held the Windows apphost executable open. |
| `dotnet test backend/DevShield.sln -m:1` | Passed: 59 tests passed, 11 skipped, 0 failed (17 integration + 42 unit passed). Eleven tests requiring PostgreSQL/GitHub configuration were skipped. |
| `npm run typecheck` | Passed after fixing optional rule severity handling and GitHub repository ID casing. |
| `npm run lint` | Passed. |
| `npm test` | Passed: 4 test files, 11 tests. Includes API cookie/CSRF behavior, refresh retry, ProblemDetails, network failure, inventory wrapper, and intent validation. |
| `npm run test:e2e` | Passed: 3 tests for landing/sign-in link, accessibility scan, and expired-session redirect. These run against the test harness, not an authenticated backend. |
| `npm run build` | Passed. Bundler emitted a non-failing warning that a dependency’s `use no memo` module directive may not be preserved. |

The first typecheck during this pass found two issues, both corrected before the passing rerun. A parallel build also initially hit MSBuild child worker failures; the serial build above succeeded.

## Requested scenario coverage

| Scenario | Status |
|---|---|
| Expired authentication | Automated API refresh retry unit test and Playwright protected-route redirect pass. Live refresh cookie rotation against PostgreSQL was not run. |
| Network failure | API client unit test confirms transport errors become a stable `ApiError`; pass. |
| Invalid input | Intent form schema tests pass; backend validation is present, but live request validation against a configured DB was not run. |
| Empty repository | Empty/loading states are present in repository and pull-request pages. No dedicated automated empty-repository page test was found in this verification pass. |
| Unauthorized access | Local unauthenticated API probes returned 401; API authorization unit tests and E2E expired-session route pass. Cross-workspace repository authorization requires the skipped PostgreSQL integration fixture. |
| Partial analysis | Backend has a dedicated test (`PartialResultsSurviveGitHubFailureAndCheckPublicationRetries`) but it was skipped because integration configuration is unavailable. Not verified in this run. |
| Failed analysis | Error state code and backend failure paths exist, but no configured live run or dedicated frontend failed-report test was run. Not verified end-to-end. |

## Remaining integration gaps and blockers

1. Configure PostgreSQL and GitHub OAuth/App secrets, then run the skipped integration tests and authenticated browser journey against controlled repositories.
2. Provide a fixture repository with a supported GitHub workflow and commit-bound regression artifacts to verify check publishing, failed/partial analysis and SignalR progress.
3. Add UI pagination using `nextCursor` for repository, scan, analysis and findings pages.
4. Add explicit per-section error states in the analysis report for findings, regression results, API changes and schema changes. Some current child-query failures can look like empty data.
5. Add a dedicated empty repository and failed/partial report UI test.
6. Generate checked-in TypeScript API declarations once the workspace uses a TypeScript 5-compatible generation toolchain, or adopt another generator compatible with its TypeScript version.
7. The frontend currently has no connected UI for notification feed, rule enable/disable, override history, consumer mappings, scan symbols/dependency inventory, or separate GitHub Check details. These surfaces are labeled unavailable or absent and should not be treated as completed integration.

See the [API integration matrix](frontend-backend-integration-matrix.md) for page/action-level DTO and authorization details.

