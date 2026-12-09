# Frontend page inventory

The current routes are grounded in the backend OpenAPI document served at `/openapi/v1.json` during implementation. All production API calls are same-origin and use the existing `/api/v1` contract.

| Route | Implemented view | Data and actions |
| --- | --- | --- |
| `/` | Public landing page | GitHub OAuth entry, product engines, workflow, privacy notes, clearly labelled illustrative demo and documentation link. |
| `/docs` | Product and security summary | Supported workflow and analysis boundaries. |
| `/app` | Workspace dashboard | Repository cards, analysis totals/risk distribution, 30-day trend and recent analyses. |
| `/app/onboarding` | First repository setup | GitHub App installation entry and repository connection path. |
| `/app/repositories` | Repository management | Authorized installation and repository selection, connect, status, scan and repository details. |
| `/app/repositories/:id` | Repository detail | Branch/status, scan history, source metadata (not source contents), endpoints and initial/rescan action. |
| `/app/pull-requests` | Pull request inventory | Connected repository filter and pull request analysis trigger. |
| `/app/analyses` | Analysis history | Actual paginated analysis runs from the API. |
| `/app/analyses/:id` | Analysis report | Commit SHAs, risk, verification state, IntentLock/CodeRipple findings, regression results, API/schema changes, retry/cancel and check state. |
| `/app/graph/:id` | Dependency impact graph | Bounded React Flow graph, search, type filter, affected-only filter, minimap, pan/zoom and node details. |
| `/app/intents` | Intent list | Repository filter and versioned intent status/history. |
| `/app/intents/new` | Intent registration | Zod-validated draft with allow/protected paths, protected OpenAPI operations and trusted workflow test selectors. |
| `/app/rules` | Protection rules | Per-repository create/edit/delete for supported path, method-signature, API contract and configuration rules. |

The shell provides workspace selection, collapsible/mobile navigation, breadcrumbs, theme preference and logout. SignalR progress events invalidate analysis and scan queries. Refresh tokens remain HttpOnly cookies; mutation requests carry the same-origin CSRF marker expected by the API.

## Current contract gaps

The dashboard API provides run totals and risk-level counts, but not finding-category totals, separate passed/failed GitHub check totals or a repository activity feed. The interface identifies those fields as unavailable instead of deriving them. The API has no notification feed or protection-rule enabled flag; notification UI is disabled and rule enable/disable is not presented as supported. Per pull request override history and exception creation are available in the backend but are not yet exposed as a frontend workflow. Repository-level intent creation, version editing, activation, completion and pull request linking are implemented. Live GitHub OAuth, App installation and repository connection require configured GitHub credentials and an authorized account, and were not represented as successful in local UI tests.
