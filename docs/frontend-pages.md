# Frontend page inventory

| Page | Primary actions and data |
| --- | --- |
| / | Sign in with GitHub or continue to tenant dashboard. |
| /app | Select tenant, view registered repositories, open recent checks. |
| /app/:tenantId/repositories | List repositories and connect GitHub installation as owner. |
| /app/:tenantId/repositories/:repoId | Inspect PRs, latest runs and repository access status. |
| /app/:tenantId/repositories/:repoId/pulls/:number | Register intent, review revisions, approve scope, request analysis and enter a run. |
| /app/:tenantId/repositories/:repoId/runs/:runId | Inspect engine statuses, risk reasons, evidence and verification gaps. |
| /app/:tenantId/repositories/:repoId/runs/:runId/impact | Explore dependency paths in React Flow with an accessible table fallback. |
| /app/:tenantId/repositories/:repoId/settings | Configure protected paths, contract invariants, workflows and consumer mappings. |

Use React, TypeScript and Vite with Tailwind and shadcn/ui. TanStack Query owns server state. Zustand holds ephemeral UI preferences. React Hook Form and Zod support forms. Use Recharts for risk history once multiple runs exist. Design keyboard access and loading, empty, forbidden, disconnected and incomplete states. Use relative API and hub URLs in production. Cover forms and evidence rendering with Vitest and the core journey with Playwright.
