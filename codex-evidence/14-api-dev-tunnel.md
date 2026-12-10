# API Dev Tunnel configuration — 10 December 2026

Prompt excerpt: “this is my api endpoint instead of localhost in frontend use this”.

- Set `frontend/vite.config.ts` fallback and `frontend/.env.example` to `https://0jc0rq3g-7235.inc1.devtunnels.ms`.
- Updated the frontend setup guide to explain the proxy target, HTTPS origin and OAuth same-host cookie requirement.
- Tunnel checks: `/health` returned 200 `Healthy`; `/openapi/v1.json` returned OpenAPI 3.1.1 with 52 paths; `/api/v1/auth/me` returned 401 without a session.
- A separate Vite instance with `DEV_API_PROXY_TARGET` resolved to the provided tunnel returned 401 from `/api/v1/auth/me`. This is the expected anonymous response and confirms the `/api` proxy target.
- Direct `POST /hubs/analysis/negotiate` through the tunnel returned 401, but Vite's equivalent returned 502. Vite reported a self-signed TLS certificate on the `/hubs` upstream; `NODE_OPTIONS=--use-system-ca` did not resolve it. TLS verification was not disabled. WebSocket proxying remains unverified/blocked.
- OAuth was not attempted. The API tunnel alone does not establish that host-only state cookies will return when the frontend browser origin is `localhost`.
- Frontend checks after the change: typecheck and lint passed; 11 unit tests and 4 Playwright tests passed; production build passed with the existing non-failing module-directive warning.
- The pre-existing user change in `backend/DevShield.API/Properties/launchSettings.json` was left untouched and excluded from this commit.

No credentials or session values were recorded. Model/reasoning settings require manual confirmation.
