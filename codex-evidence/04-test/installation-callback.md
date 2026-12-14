# Existing installation callback · 14 December 2026

The user reported “when i click on the link an existing installation then it goes to the after authorization it shows this page please let me help and test this.” The screenshot showed the generic DevShield authorization error after GitHub returned.

## Investigation and changes

Codex traced the callback and checked five recent claim attempts with a read-only local PostgreSQL query. Each challenge was consumed with an active session and workspace owner membership. The App client ID matched the browser request. A separate diagnostic POST to GitHub's OAuth token endpoint with the local App client pair and a deliberately invalid test code returned HTTP 200 and `incorrect_client_credentials`. No user code was replayed. GitHub documents [client credential errors](https://docs.github.com/en/apps/oauth-apps/maintaining-oauth-apps/troubleshooting-oauth-app-access-token-request-errors). This independently confirms a configuration blocker. The original live response was discarded by the old gateway.

The gateway and application contracts now classify known OAuth failures. The auth and claim routes send only fixed reason strings to the React error page. A rejected App credential pair has different recovery steps from an expired request or mismatched account. The PowerShell helper updates one development setting through standard input. No schema, callback origin, tunnel or authorization policy changed.

Codex used repository inspection, shell diagnostics, official GitHub documentation, patch editing and automated tests. Exact model variant and reasoning selection require manual confirmation. The code change and the evidence are in the same Git commit. Human acceptance and live linking with a replacement secret are pending.

## Verification

| Command or check | Observed result |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release` | Zero warnings and errors |
| `dotnet test backend/DevShield.sln -c Release --no-build` | 48 unit and 41 integration tests passed, zero skipped. A separate local PostgreSQL 18 instance on loopback port 55470 was stopped after the run. GitHub was simulated. |
| `npm --prefix frontend test` | Initially 24 passed and one failed due to two mounted React roots. Added test cleanup, then 25 passed. |
| `npm --prefix frontend run typecheck` and `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend run build` | Passed with the React compiler runtime directive warning |
| `npm --prefix frontend run test:e2e` | 15 passed. Preselected repository navigation timed out at 30 seconds. The existing simulated link and connect flow passed. |
| `npm --prefix frontend run test:e2e -- --timeout=60000` | All 17 passed, including the added App rejection recovery case and the link, connect and PR review scenario. Browser fixtures intercept GitHub/API requests and abort SignalR negotiation, which produces console warnings. |
| `.\tools\set-github-app-secret.ps1` in a temporary project with a unique UserSecretsId and simulated hidden input | Rejected a masked value, saved the generated fixture value and preserved the sign-in setting without printing the input |
| HTTPS GET through the running Vite server | Health returned 200, anonymous session lookup returned 401, the error route returned 200 |

The change covers GitHubAuthRoutes, GitHubClaimRoutes, GitHubContracts, GitHubGateway, the React App and its tests, workflows.spec.ts, GitHubFlowTests, GitHubGatewayTests, the PowerShell helper, setup guide, tracker and evidence. No deployment occurred.
