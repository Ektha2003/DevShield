# DevShield frontend

The frontend is a React 19, TypeScript and Vite application. It uses TanStack Query for server state, Zustand for workspace and display preferences, React Hook Form and Zod for intent validation, React Flow for impact graphs, Recharts for trend visualization, SignalR for live analysis updates and a small shadcn-style component layer built with Tailwind CSS utilities.

## Local development

From the repository root, start the backend using the setup steps in [backend foundation](../docs/backend-foundation.md). Then run:

```sh
npm --prefix frontend ci
npm --prefix frontend run dev
```

Vite proxies `/api`, `/health` and WebSocket-capable `/hubs` requests to `https://localhost:7235` by default. On Windows, run `powershell -ExecutionPolicy Bypass -File frontend/scripts/setup-local-https.ps1` once to trust and export the ASP.NET Core localhost certificate for Vite. Then run `npm --prefix frontend run dev`; the UI is at `https://localhost:5173`. Vite reads the certificate from `%LOCALAPPDATA%\DevShield\https` and starts with Node's system certificate authorities enabled. Override the API and certificate paths with `DEV_API_PROXY_TARGET`, `DEV_HTTPS_CERT_PATH` and `DEV_HTTPS_KEY_PATH` in `frontend/.env.local` if needed. Configure the backend `GitHub:PublicOrigin` as `https://localhost:5173` so GitHub redirects return through Vite and host-only Secure cookies stay on the browser origin. Production requests use relative same-origin paths, and `nginx.conf` proxies `/api`, `/hubs`, `/health` and `/openapi` to the internal `api:8080` service. The browser only receives Secure, HttpOnly session cookies; GitHub OAuth tokens and App installation tokens stay server-side.

## Quality commands

```sh
npm --prefix frontend run typecheck
npm --prefix frontend run lint
npm --prefix frontend test
npm --prefix frontend run test:e2e
npm --prefix frontend run build
```

Playwright requires its Chromium browser. Install it once with `npx --prefix frontend playwright install chromium`.

The unit tests cover API credential and refresh behavior, ProblemDetails handling, landing content and intent form validation. Browser tests cover the public sign-in entry and axe WCAG A/AA checks on the landing page. See [frontend implementation notes](../docs/frontend-implementation.md) for implemented views, API coverage and known gaps.
