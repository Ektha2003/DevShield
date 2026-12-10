# DevShield frontend

The frontend is a React 19, TypeScript and Vite application. It uses TanStack Query for server state, Zustand for workspace and display preferences, React Hook Form and Zod for intent validation, React Flow for impact graphs, Recharts for trend visualization, SignalR for live analysis updates and a small shadcn-style component layer built with Tailwind CSS utilities.

## Local development

From the repository root, start the backend using the setup steps in [backend foundation](../docs/backend-foundation.md). Then run:

```sh
npm --prefix frontend ci
npm --prefix frontend run dev
```

Vite proxies `/api`, `/health` and WebSocket-capable `/hubs` requests to `https://0jc0rq3g-7235.inc1.devtunnels.ms` by default. Override the development target with `DEV_API_PROXY_TARGET` in `frontend/.env.local` when using another API host. The browser still makes same-origin requests to Vite; GitHub OAuth callback and cookie origins must be configured consistently with the browser origin. A separate API tunnel is not by itself proof that OAuth callback state cookies will round-trip. The Development backend permits only the explicitly configured loopback Vite origin (`http://localhost:5173`) for CSRF/origin checks; GitHub's public OAuth origin remains HTTPS-only. Production requests use relative same-origin paths, and `nginx.conf` proxies `/api`, `/hubs`, `/health` and `/openapi` to the internal `api:8080` service. The browser only receives Secure, HttpOnly session cookies; GitHub OAuth tokens and App installation tokens stay server-side.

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
