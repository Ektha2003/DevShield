# Frontend/backend integration verification — 10 December 2026

Prompt excerpt: “Perform complete frontend-to-backend integration verification… Verify same-origin API communication, Vite proxy, production Nginx routing, secure authentication cookies, CSRF, session refresh, OAuth redirects, SignalR WebSocket connections, and SPA refresh. Test complete Docker Compose locally.”

## Changes

- Compared `frontend/src/api.ts` and the UI actions with the live backend OpenAPI document. The document reported OpenAPI 3.1.1, 52 paths and 81 schemas. The detailed endpoint/request/response/auth/loading/error mapping is in [`docs/frontend-backend-integration-matrix.md`](../docs/frontend-backend-integration-matrix.md).
- Added `/api/`, `/hubs/`, `/health` and `/openapi/` reverse proxy locations, WebSocket upgrade headers, buffering/timeouts and SPA fallback to `frontend/nginx.conf`; OAuth callback/setup access logs remain disabled.
- Added exact loopback Vite origin handling to the Development backend only. Production OAuth origin validation remains HTTPS-only. Added an integration test for allowed Development origin, missing CSRF marker and foreign origin.
- Removed the unavailable notification feed from button semantics; it is an explicitly unavailable, non-interactive status.
- Added Playwright coverage for direct SPA documentation route refresh and configured the test Vite instance to bypass a separately running development server's lock.

## Observed runtime checks

- Live API OpenAPI: 3.1.1, 52 paths, 81 schemas.
- Direct and Vite-proxied `GET /api/v1/auth/me`: HTTP 401 without cookies, as expected.
- Vite-proxied POST refresh with the Development origin and CSRF marker but no refresh cookie: HTTP 401. Backend test verifies foreign Origin and missing CSRF marker return HTTP 403.
- Vite `/hubs/analysis/negotiate`: HTTP 401, showing the request reached the authenticated backend hub route.
- Vite `/docs`: HTTP 200 with SPA root; Playwright direct route and reload passed.
- `/health`: HTTP 503 because PostgreSQL is unreachable.
- Cookie attributes were source-reviewed (`__Host-`, Secure, HttpOnly, SameSite); no real OAuth account, session cookie or refresh rotation was available to exercise.

## Commands and outcomes

- `.NET 10.0.405 dotnet build backend/DevShield.sln -m:1` — passed, 0 warnings/errors.
- `.NET 10.0.405 dotnet test backend/DevShield.sln -m:1 --logger "console;verbosity=quiet"` — 20 integration and 43 unit tests passed; 11 PostgreSQL integration tests skipped; 0 failures.
- `npm --prefix frontend run typecheck` — passed.
- `npm --prefix frontend run lint` — passed.
- `npm --prefix frontend test` — 4 files, 11 tests passed.
- `npm --prefix frontend run test:e2e` — 4 browser tests passed.
- `npm --prefix frontend run build` — passed; bundler emitted a non-failing dependency directive warning.
- `docker compose up --build` — could not start: `docker` command is not installed.
- `nginx -t -c frontend/nginx.conf` — could not run: `nginx` command is not installed.

The production Nginx route and WebSocket upgrade configuration was inspected but not executed. A real SignalR WebSocket connection through Nginx, TLS/secure cookie exchange, OAuth redirect, database-backed session rotation and complete Compose stack remain unresolved until Docker/Nginx, PostgreSQL and GitHub App configuration are available. No AWS, Vercel or production `localhost` endpoint references were found in frontend production source/configuration; localhost references are limited to development/test setup. The `.aws` string in backend file exclusion rules is a secret-directory exclusion, not an AWS deployment reference.

Model and reasoning settings require manual confirmation. No credentials or private source content were recorded.
