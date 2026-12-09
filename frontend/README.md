# DevShield frontend

The frontend is a React 19, TypeScript and Vite application. It uses TanStack Query for server state, Zustand for workspace and display preferences, React Hook Form and Zod for intent validation, React Flow for impact graphs, Recharts for trend visualization, SignalR for live analysis updates and a small shadcn-style component layer built with Tailwind CSS utilities.

## Local development

From the repository root, start the backend using the setup steps in [backend foundation](../docs/backend-foundation.md). Then run:

```sh
npm --prefix frontend ci
npm --prefix frontend run dev
```

Vite proxies `/api`, `/health` and `/hubs` to `http://localhost:5071` by default. Override the development target with `DEV_API_PROXY_TARGET`, for example `DEV_API_PROXY_TARGET=http://localhost:5072`. Production requests use relative same-origin paths. The browser only receives the secure session cookie; GitHub OAuth tokens and App installation tokens stay server-side.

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
