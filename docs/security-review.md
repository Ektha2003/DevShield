# Independent security review

**Review date:** 10 December 2026. **Approach:** Source review of authentication, tenant entry points, GitHub integration, parser boundary, artifact validation, database queries, logging, UI rendering and container configuration; dependency audits; tests where runnable. This is not a penetration test or production certification.

## Prioritized findings

| ID | Severity / status | Affected location | Evidence | Recommended action |
|---|---|---|---|---|
| SEC-01 | **High — Fixed** | `backend/DevShield.API/DevShield.API.csproj`; `backend/DevShield.Infrastructure/DevShield.Infrastructure.csproj`; `tests/IntegrationTests/DevShield.IntegrationTests.csproj`; `backend/Dockerfile` | NuGet audit identified `Microsoft.Bcl.Cryptography 10.0.2` under GHSA-jhxf-6qff-p2jg / CVE-2026-128145. The advisory describes unauthenticated CPU denial of service from crafted JSON/CBOR validation and patches at 10.0.16. Updated the transitive package to 10.0.16, Microsoft framework packages to 10.0.16, and build/runtime images to SDK 10.0.405 / ASP.NET runtime 10.0.16. A repeat NuGet audit found no vulnerable packages. | Keep image and package versions current; rebuild and deploy the fixed image. The deployment itself was not available to verify. [GitHub advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg), [.NET 10.0.16 release](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md). |
| SEC-02 | **Medium — Open readiness gap** | `deployment/`, root Compose/workflow configuration, `frontend/nginx.conf` | No production Compose file, checked-in production Nginx site or `.github/workflows` directory exists. The frontend Nginx config serves static files without edge CSP/HSTS/security-header directives. The architecture document describes intended controls but is not executable configuration. | Before public deployment, add and inspect production Compose and edge Nginx configuration; bind upstreams to loopback/private networks, configure forwarded-header trust, TLS, HSTS, CSP, frame/content/referrer headers, and test rendered config. |
| SEC-03 | **Medium — Open hardening gap** | `backend/DevShield.Analysis/Scanning/TypeScriptIndexer.cs`; `backend/DevShield.Analysis/Scanning/CSharpIndexer.cs` | Node is invoked as a child with a cleared environment, Node `--permission`, read access limited to the trusted analyzer folder, 256 MiB V8 heap, bounded output and cancellation/kill. C# parsing is resource-bounded by scanner limits and cancellation. Neither parser has an independently enforced OS container/seccomp/AppArmor boundary or separate process CPU/memory/network quota verified here. | Run parsing in an unprivileged isolated worker/container with OS-enforced CPU, memory, filesystem and network limits before broad multi-tenant hosting. Keep Node/parser dependencies patched. |
| SEC-04 | **Medium — Verification blocker** | PostgreSQL-backed integration suite and live deployment | 11 integration tests were skipped because `DEVSHIELD_TEST_POSTGRES` was not configured. Live GitHub App secrets were not configured. Docker was unavailable. Therefore authorization, OAuth persistence/reuse, webhook DB idempotency and revocation, cross-repository mapping persistence, pipeline concurrency and partial failure are source-reviewed but not revalidated in an active database/provider environment. | Run the skipped suite against a disposable PostgreSQL instance and perform the documented real GitHub App procedure using a controlled repository before release. |
| SEC-05 | **Medium — Open supply-chain reproducibility gap** | `backend/Dockerfile`, `frontend/Dockerfile`, `docker-compose.yml` | .NET versions are patch-pinned after SEC-01, but container bases still use mutable tags such as `node:26-bookworm-slim`, `node:24-alpine`, `nginxinc/nginx-unprivileged:stable-alpine`, and `postgres:17`. There is no production Compose file to lock deployment images by digest. | Pin reviewed base-image digests in CI/deployment, automate scheduled update PRs, and record deployed image digests. Keep the .NET security patch update path active. |

No other critical or high source-level issue was confirmed during this pass. Open medium findings are deployment/isolation/test readiness issues; they do not assert an observed tenant escape or parser exploit.

## Control review

| Area | Review evidence and result |
|---|---|
| OAuth state / PKCE | One-use state challenge is stored and consumed in `GitHubAuthRoutes`; callback requires challenge cookie and validates purpose. OAuth replay and refresh reuse tests exist but require PostgreSQL and were skipped. |
| JWT | HS256 is explicitly allowed, signing key minimum length is enforced, issuer/audience and signature validation are configured, and token validation checks active session ID. Access and refresh cookies are Secure and HttpOnly with `__Host-` names. |
| Refresh rotation / logout | Refresh tokens are rotated/revoked server-side and reuse revokes the session. Database-backed tests cover these paths but were skipped. |
| CSRF / CORS | Mutations require `X-DevShield-CSRF` and the configured exact HTTPS origin; CORS is not opened. SignalR rejects unexpected Origin and requires authorization. |
| Private keys and secrets | App private key is read from secure configuration or a configured path; `.env` files are ignored and example values are blank. No secret values were included in review artifacts or logs. Production secret mounting is not yet verified. |
| Webhook authentication | HMAC SHA-256 is over raw bytes, checked with constant-time comparison; body is capped at 1 MiB; delivery IDs are deduplicated in persistence. New unit tests for exact body, wrong body/secret, malformed signature and supported events passed. Persistence/idempotency/revocation tests remain DB-blocked. |
| Workspace isolation / IDOR | API groups require authentication; route services receive actor, workspace and resource IDs and use repository catalog/membership/grant lookups. Cross-workspace calls are tested in PostgreSQL integration tests, which were skipped; live runtime confirmation is outstanding. |
| SQL injection | Data access is EF parameterized LINQ. The inspected raw session update uses `ExecuteSqlInterpolatedAsync`, not concatenated SQL. No `FromSqlRaw`/`ExecuteSqlRaw` or hand-built query was found in reviewed code. |
| XSS | React output is rendered through escaped JSX. No `dangerouslySetInnerHTML`, direct `innerHTML`, `eval` or `new Function` use was found in frontend source. CSP still needs edge configuration. |
| Rate limiting | Auth, GitHub management and webhook groups have fixed-window rate limits; endpoint groups apply auth/rate policies. No load test was run. |
| Secret leakage / logs | Exception handlers log trace ID, exception type and status, not exception message or credentials. Worker logs use internal IDs and error types; no token/private-key log statement was found. |
| Untrusted repository code | Scan code fetches source for parsing and does not call package install/build/test scripts. TypeScript uses a trusted analyzer with Node permission mode and a scrubbed environment. Untrusted workflow tests execute on GitHub-hosted runner per documentation; no repository code is run on the VPS by this repo's scan path. |
| Workflow artifacts | Archive size, entry count/path/type, decompressed size/ratio, digest, schema and run/job/head provenance are checked. Redirect hosts are allowlisted. Regression artifact tests pass. |
| Dependency vulnerabilities | Final audits: NuGet 0 vulnerable packages; frontend npm 0; TypeScript analyzer npm 0; controlled React fixture npm 0. |
| Docker | API image runs as `$APP_UID`; Postgres is on the internal Compose network and only the frontend binds loopback in local Compose. API/runtime packages are patch-pinned. Production Compose/edge config and Docker image build were unavailable, as noted above. |

## Fixes and validation

- Updated .NET package references to 10.0.16, including direct `Microsoft.Bcl.Cryptography` override.
- Pinned backend Docker build image to `mcr.microsoft.com/dotnet/sdk:10.0.405` and runtime image to `mcr.microsoft.com/dotnet/aspnet:10.0.16`.
- Upgraded the controlled React fixture's Vite to 7.3.8 after `npm audit` found vulnerable Vite 7.1.12; repeat audit returned zero vulnerabilities.
- Added webhook signature and event-shape tests.
- See [test report](test-report.md), [benchmark results](benchmark-results.md) and [known limitations](known-limitations.md).
