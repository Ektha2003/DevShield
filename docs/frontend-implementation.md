# Frontend implementation

## Runtime and design

The client is a same-origin React + TypeScript SPA built with Vite and Tailwind. It defaults to a light palette across the landing page and workspace; users can switch the workspace to dark mode, and the preference persists. It has keyboard-visible controls, compact repository metadata, a labeled illustrative landing-page preview and no fabricated live metrics. It uses TanStack Query, Zustand, React Hook Form, Zod, React Flow, Recharts, Lucide icons and reusable shadcn-style primitives.

### Repository details

Owners can use **Refresh connection** in the authorized repository picker. It repeats the idempotent connection request for that installation and repository, verifies GitHub access and updates the default branch without disconnecting. The scan action checks the live branch head. A completed or partial response means DevShield reused an existing snapshot for that revision and analyzer configuration.

Scan and the owner-only Disconnect control share an action group with an 8 px gap. Both controls pause while either request is pending. Each recent scan shows its commit, timestamp and a native progress bar. Hover for the exact percentage or use a screen reader for the value. The badge records the outcome separately. A partial scan may reach 100% with coverage gaps. Narrow panels stack progress and the timestamp beneath the status and commit.

## API integration

In browsers with Web Locks, tabs serialize refresh requests under the same origin. After acquiring the lock, each tab rechecks the session before rotating the HttpOnly cookie. This avoids replaying a token another tab just consumed. Other browsers retain per-tab deduplication. The server continues to revoke a session family on token reuse.

The integration was checked against a running local backend's `/openapi/v1.json` document (OpenAPI 3.1.1, 52 paths at the time of inspection) and backend DTO source where response details were needed. Calls remain relative (`/api/v1`, `/hubs/analysis`) for production reverse proxying. The client always includes same-origin cookies, retries one unauthorized request after refresh, attaches the CSRF marker to writes and reports ProblemDetails without surfacing raw response internals. GitHub access and installation tokens are never returned to the browser.

Implemented API-backed flows include current session, GitHub login/logout, installations and authorized repository selection, connect/disconnect, scan queue/history and metadata, PR list and analysis trigger, pipeline history and report, retry/cancel, regression results, IntentLock draft/version APIs, protection-rule CRUD, dashboard summary/trends, CodeRipple change/schema/graph data, and SignalR progress invalidation.

## Intent and policy forms

Intent forms validate repository, title, description, branch and allowed path patterns. They support protected paths, OpenAPI operation selectors and trusted workflow test selectors. A saved edit uses the backend's versioned update endpoint, leaving earlier versions available; draft activation, completion and pull request linking use the corresponding API actions. Regression selectors include workflow ID, workflow path, pinned recipe SHA-256 and job name; arbitrary test commands are not run in the browser or backend.

Protection rules support create, edit and delete for the rule types accepted by the backend. Business behavior rules are constrained to configured JSON scalar equality, an OpenAPI operation existence check or a trusted workflow test. Rule enabled/disabled state and the existing pull request override workflow are not presented because there is no matching frontend control yet.

## Analysis reporting and graph

The report displays pinned base/head revisions, combined explainable risk, verification state, intent status, GitHub check state, changed source symbols/files, findings and available API/schema/regression data. Confirmed, potential, informational and incomplete findings retain backend categories. Missing endpoint data appears as an explicit unavailable state. Graph search and node-type filters reduce the returned nodes and edges; affected paths are highlighted, and rendering is bounded by the graph size the backend returns.

## Known API gaps

The current dashboard contract omits finding-category aggregates, passed/failed check totals and a repository activity feed. The notification API is not present. The UI reports these limitations instead of calculating approximate counts. Override/exceptions history is not yet wired to the UI. Real GitHub OAuth and App setup need manually configured credentials and a GitHub account; this implementation did not validate live authorization.

## Public homepage

The root route renders `Landing.tsx` with `landing.css`. Its side margins scale between 16 and 44 pixels. Text columns stay readable while the page uses the available width. The illustrative report shows a protected file change, a potential impact and missing test evidence. It contains no workspace data.

The homepage checks the current session before offering the workspace links. Visitors can sign in with GitHub. The product links remain available on narrow screens, and **How it works** jumps to the workflow steps. See [homepage checks](../codex-evidence/04-test/homepage.md).

## Pull request review

The workspace uses the available width beside the sidebar. On the Pull requests page, select a repository in the header. **Sync from GitHub** refreshes the list, open details and webhook history for authorized users.

- **Details** opens a row with the target branch, base commit, head commit and analysis status. Press Escape to collapse it and return focus to the button. On narrow screens the fields and actions use two columns.
- **View on GitHub** opens the pull request in a separate tab.
- **Latest report** can be used with Details closed. DevShield fetches the current pull request on demand, checks its head revision and open state, then routes to the associated analysis. If there is no analysis, the panel explains why the link is unavailable.
- **Analyze** queues an analysis and opens its report.

The workflow can replace a report without changing the PR head. Expanded cards refresh their details on analysis start and finish, and poll every 15 seconds while visible as a fallback. A normal click on **Latest report** checks the active analysis again. A historical report retains its original evidence and links to the open PR's latest report when available.

Verified jobs link to the exact GitHub Actions run and attempt. The report excludes results whose commit differs from the report head and warns about the mismatch. The **Automatic sync** panel shows signed events accepted by DevShield. Delivery processing and analysis use separate background jobs, so a processed event can have a queued report.

See [responsive layout tests](../codex-evidence/04-test/pull-request-design.md).

## Verification

See [frontend evidence](../codex-evidence/09-frontend.md) for actual package installation, type-check, lint, unit, Playwright/axe and production build outcomes.
