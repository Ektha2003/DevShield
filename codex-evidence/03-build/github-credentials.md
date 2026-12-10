# GitHub credential integration build evidence — 10 December 2026

Prompt excerpt: fix the login 503, inspect actual configuration names, configure local credentials, run trusted HTTPS, integrate GitHub OAuth/App/webhooks and update the React experience. Secret values from the prompt are intentionally omitted.

## Changes

- `GitHubGateway.SignAppJwtAsync` now sets `iss` from numeric `GitHub:AppId`. The existing implementation incorrectly used the OAuth Client ID.
- Added a unit-level integration assertion for the App JWT issuer and explicit App ID configuration in mocked source tests.
- Added an explicit 503 guard test for missing HTTPS origin/session signing key. CSRF tests now allow only the configured HTTPS localhost origin, not HTTP.
- Enabled ASP.NET Core forwarded-for/proto handling before other middleware, restricted to loopback or explicitly configured `ForwardedHeaders:KnownProxies` addresses.
- Configured Vite to serve HTTPS on port 5173 using an exported Windows development certificate and proxy to `https://localhost:7235`. Added a PowerShell setup script that trusts/exports the certificate and restricts its directory ACL.
- Kept Playwright's isolated local test server HTTP-only using a test-only override so the browser suite does not rely on host certificate setup.
- Updated `.env.example`, frontend setup docs, GitHub App setup docs, integration verification, progress tracker and lifecycle evidence. No credentials or private-key contents were added to tracked files.

## Local-only settings

Configured the existing User Secrets store for the API project. It contains the GitHub origin, OAuth client keys, numeric App ID and slug, private-key path, webhook secret, Auth issuer/audience/signing key, database connection, Hangfire connection and startup migration setting. The existing `ConnectionStrings:DevShield` was preserved. User Secrets are development configuration outside Git; they are not an encrypted production vault.

## Changed files

- `backend/DevShield.API/ApiFoundation.cs`
- `backend/DevShield.API/Program.cs`
- `backend/DevShield.API/appsettings.Development.json`
- `backend/DevShield.Infrastructure/GitHub/GitHubGateway.cs`
- `tests/IntegrationTests/ApiFoundationTests.cs`
- `tests/IntegrationTests/GitHubGatewayTests.cs`
- `tests/IntegrationTests/GitHubIntentSourceTests.cs`
- `tests/IntegrationTests/GitHubScanSourceTests.cs`
- `.env.example`
- `frontend/vite.config.ts`
- `frontend/playwright.config.ts`
- `frontend/package.json`
- `frontend/.env.example`
- `frontend/README.md`
- `frontend/scripts/setup-local-https.ps1`
- `docs/github-app-setup.md`
- `docs/frontend-backend-integration-verification.md`
- `docs/progress.md`
- `codex-evidence/README.md` and lifecycle evidence files

Implementation commit `71fe446` contains these changes. The follow-up evidence commit will record test results and is pushed with it. Human review is pending. Model/reasoning details require manual confirmation.
