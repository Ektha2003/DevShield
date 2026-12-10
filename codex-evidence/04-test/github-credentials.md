# GitHub credential integration test evidence — 10 December 2026

## Commands and actual results

| Command/check | Result |
| --- | --- |
| `dotnet dev-certs https --check --trust` | Trusted ASP.NET Core localhost certificate found. |
| `powershell -ExecutionPolicy Bypass -File frontend/scripts/setup-local-https.ps1` | Passed; PEM and key exported under `%LOCALAPPDATA%\DevShield\https`, directory ACL restricted to the current Windows user. |
| RSA import of the configured GitHub App PEM | Passed; key parsed without emitting contents. |
| `dotnet run --project backend/DevShield.API -c Release --no-build -- migrate` | PostgreSQL reached; no migrations were pending. |
| `dotnet test backend/DevShield.sln -c Release` with `DEVSHIELD_TEST_POSTGRES` set from User Secrets | **43 unit + 32 integration tests passed; 0 failed, 0 skipped.** PostgreSQL-backed OAuth/session/workspace and GitHub installation/webhook tests use a mocked provider. |
| API health on the modified Release build | HTTPS health returned **200**. |
| API `GET /api/v1/auth/github` on the modified Release build | **302**, callback `https://localhost:5173/api/v1/auth/github/callback`, PKCE S256 and Secure state cookie. |
| Vite `https://localhost:5173/` | **200** SPA response. |
| Vite proxy `/api/v1/auth/me` without a session | **401**, expected. |
| Vite test proxy `/hubs/analysis/negotiate` without a session | **401**, expected; TLS proxy succeeded. |
| GitHub authorization endpoint using the generated OAuth URL | **302** to `github.com/login`; no callback or user consent was completed. |
| GitHub App JWT used with `GET https://api.github.com/app` | **200**, App ID and slug matched the configured App. JWT value was not printed. |
| GitHub App `GET /app` and `GET /app/installations` | App JWT was accepted; App ID/slug matched. GitHub reports no configured `setup_url` and **0 installations**. Installation token and repository operations therefore remain unverified live. |
| `npm --prefix frontend run lint` | Passed. |
| `npm --prefix frontend run typecheck` | Passed. |
| `npm --prefix frontend test` | **11 tests passed**. |
| `npm --prefix frontend run test:e2e` | **4 tests passed** after configuring the isolated Playwright server to use test-only HTTP. |
| `npm --prefix frontend run build` | Passed; existing non-failing module-level directive warning remains. |

The first frontend browser run after enabling HTTPS failed because Playwright was using an HTTP URL against the HTTPS dev server. The test server now explicitly disables HTTPS only for the isolated test process; rerun passed all four browser tests. An initial backend test run exposed fixture omissions for the newly correct App ID issuer and default JWT audience; fixtures were corrected, then the full PostgreSQL-backed run passed.

No secret values, OAuth codes, tokens, cookies or private-key contents were recorded. Live OAuth callback, GitHub consent, App installation, repository selection/scanning, PR retrieval and Check Run publishing still require an authorized GitHub user and an installation. Model/reasoning details require manual confirmation.

Implementation commit: `71fe446`. Evidence changes and the final remote push are recorded in the follow-up evidence commit.
