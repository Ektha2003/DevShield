# Frontend to backend integration verification

**Date:** 10 December 2026  
**Scope:** Frontend API client, current backend OpenAPI contract, relevant UI states, backend and frontend automated suites.

## Latest verification run

The latest run was performed after adding production `/api` and `/hubs` routing to the frontend Nginx config and a Development-only loopback origin for Vite. The generated API document returned OpenAPI **3.1.1**, **52 paths** and **81 schemas**. Frontend calls use relative `/api/v1/...` URLs; the Vite proxy forwarded `/api` and `/hubs` requests to the API during local runtime probes.

| Check | Observed result |
|---|---|
| Direct `GET /api/v1/auth/me` without cookies | 401, expected anonymous response. |
| `GET /api/v1/auth/me` through Vite `/api` proxy | 401 from the backend, confirming proxy routing and same-origin URL use. |
| `POST /api/v1/auth/refresh` with Vite origin and CSRF marker but no refresh cookie | 401, expected because no session was provisioned. The integration test also verifies missing CSRF marker and foreign Origin return 403. |
| SignalR negotiate through Vite `/hubs` proxy | 401, confirming the request reached the authenticated hub route. No authenticated WebSocket session was available. |
| Direct `/docs` page request and refresh through Vite SPA fallback | HTTP 200 and SPA root present; Playwright refresh test passed. |
| `/health` | 503 because PostgreSQL was unreachable. |
| Secure cookies / OAuth / refresh rotation | Source-reviewed: `__Host-` cookies are Secure, HttpOnly and use SameSite settings. Live OAuth redirect, Set-Cookie, and refresh rotation were not exercised without GitHub and PostgreSQL. |
| Production Nginx `/api`, `/hubs`, health, OpenAPI and SPA routes | Configured in `frontend/nginx.conf` and reviewed. Runtime Nginx, WebSocket upgrade and full Compose tests were blocked because Docker and Nginx executables are unavailable. |
| Backend suite | Build passed with 0 warnings/errors; 20 integration tests and 43 unit tests passed; 11 PostgreSQL-dependent integration tests skipped. |
| Frontend suite | Typecheck, lint, 11 unit tests, 4 Playwright tests and production build passed. |

The frontend production shell no longer presents notifications as an inert button; the unavailable notification feed is shown as non-interactive unavailable status. The API client does not call unsupported routes. Remaining server endpoints without a frontend action (such as scan symbol/dependency inventory, intent overrides, consumer mappings and separate engine-only analysis) are documented as not integrated rather than represented as working UI controls.

## Dev Tunnel proxy follow-up

The Vite default and `frontend/.env.example` now target `https://0jc0rq3g-7235.inc1.devtunnels.ms`. Direct probes returned `/health` **200 Healthy**, OpenAPI **3.1.1 with 52 paths**, and unauthenticated `/api/v1/auth/me` **401**. A Vite instance launched with the resolved proxy target returned **401** for `/api/v1/auth/me`, as expected for an unauthenticated request.

SignalR through this tunnel is still blocked: direct tunnel `POST /hubs/analysis/negotiate` returned the expected authentication **401**, but the same path through Vite returned **502**. The Vite proxy log reports a self-signed certificate during its `/hubs` upstream TLS connection, including when Node was launched with `--use-system-ca`. TLS validation was not disabled. OAuth sign-in was not exercised; using a separate API tunnel while browsing on `localhost` may also prevent the host-only OAuth state cookie from returning to the callback. Use a common browser-facing HTTPS origin for the frontend and OAuth callback or configure an appropriate trusted tunnel certificate before treating those flows as verified.

## Native Windows OAuth and HTTPS verification

The 503 root cause was confirmed in `GitHubAuthRoutes.Start`: the guard requires `GitHub:PublicOrigin` to parse as an HTTPS origin and `Auth:SigningKey` to contain at least 32 bytes. The supplied `PUBLIC_BASE_URL` name is not read by the application, and `http://localhost:5173` fails the HTTPS check. `Auth:SigningKey` was already present locally; the origin was absent. Local User Secrets now use the actual application keys, and the secrets were not placed in the repository.

The local Vite server now listens at **`https://localhost:5173`**, with the default API target **`https://localhost:7235`**. The Windows ASP.NET Core localhost certificate was trusted and exported for Vite under the current user's local profile. Runtime probes returned SPA **200**, anonymous `/api/v1/auth/me` **401**, and `/api/v1/auth/github` **302** to `github.com`. The authorization URL contained callback `https://localhost:5173/api/v1/auth/github/callback` and PKCE S256. The state cookie was Secure, HttpOnly and SameSite=Lax. The GitHub authorization endpoint redirected to GitHub sign-in, indicating the authorize request reached GitHub; no OAuth callback or account consent was completed in this verification.

The modified Release API ran on a temporary port and returned health **200** and login **302** with the same callback. A separate Vite test instance returned **401** for `/api/v1/auth/me` and the SignalR negotiate endpoint, which confirms those requests reached the API and were rejected for the expected missing session. A real signed App JWT was accepted by GitHub `GET /app` and returned the configured App ID and slug. GitHub reported **zero installations**, so installation token issuance, repository listing, scanning, pull request retrieval and check publishing could not be verified live.

A read-only GitHub App inspection also found that no `setup_url` is configured. Set it to `https://localhost:5173/api/v1/github/setup` in the App settings before testing the installation flow.

The existing PostgreSQL database was reachable and already up to date; no migration was needed. With `DEVSHIELD_TEST_POSTGRES` set from local User Secrets (its value was not printed), the backend suite passed **43 unit + 32 integration tests**, including real isolated PostgreSQL OAuth/session/workspace flows against a mocked GitHub provider. Frontend lint, typecheck, **11 unit tests**, **4 Playwright tests** and production build passed. Exact commands and evidence are in [GitHub credential evidence](../codex-evidence/03-build/github-credentials.md).

GitHub must still complete the user-facing authorization and install flow. Configure the OAuth callback as `https://localhost:5173/api/v1/auth/github/callback` and the GitHub App setup URL as `https://localhost:5173/api/v1/github/setup`. The webhook route is `https://0jc0rq3g-7235.inc1.devtunnels.ms/api/webhooks/github`. Select a repository only after installing the App from DevShield. A manually installed App is required before installation access tokens and repository operations can be exercised.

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
- During this run, local User Secrets contained a database connection, but the configured PostgreSQL hostname was unreachable. Docker and Nginx executables were not installed in the environment.
- OAuth and App setup endpoints were not used to create real GitHub credentials or installations.

## Automated checks

| Command | Observed result |
|---|---|
| `dotnet build backend/DevShield.sln -m:1` | Passed, 0 warnings and 0 errors after stopping the local API process that initially held the Windows apphost executable open. |
| `.NET 10.0.405 dotnet build backend/DevShield.sln -m:1` | Passed, 0 warnings and 0 errors. |
| `.NET 10.0.405 dotnet test backend/DevShield.sln -m:1 --logger "console;verbosity=quiet"` | Passed: 20 integration + 43 unit passed; 11 PostgreSQL-dependent integration tests skipped; 0 failed. |
| `npm run typecheck` | Passed after fixing optional rule severity handling and GitHub repository ID casing. |
| `npm run lint` | Passed. |
| `npm test` | Passed: 4 test files, 11 tests. Includes API cookie/CSRF behavior, refresh retry, ProblemDetails, network failure, inventory wrapper, and intent validation. |
| `npm run test:e2e` | Passed: 4 tests for landing/sign-in link, accessibility scan, expired-session redirect, and direct SPA route refresh. These run against the Vite test server, not an authenticated backend. |
| `npm run build` | Passed. Bundler emitted a non-failing warning that a dependency’s `use no memo` module directive may not be preserved. |

The first typecheck during this pass found two issues, both corrected before the passing rerun. A parallel build also initially hit MSBuild child worker failures; the serial build above succeeded.

The API-to-Vite runtime probes used the API's local OpenAPI document and did not create a user or GitHub installation. `docker compose up --build` and `nginx -t` could not be run because Docker and Nginx are absent. Therefore production Nginx/WebSocket and Docker Compose behavior remain unverified at runtime and must be completed before VPS deployment.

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

