# Workspace route fix — Build evidence

- Date: 2026-12-11 (Asia/Kolkata).
- User request: diagnose and fix the authenticated workspace page that did not open after GitHub login.
- Investigation: read `AGENTS.md`, inspected frontend route guard, Zustand store subscriptions, auth API client and backend cookie/session implementation.
- Confirmed cause: `Shell` selected Zustand fields with array-returning selectors. The resulting unstable external-store snapshots caused React's `getSnapshot should be cached` warning while mounting `/app`.
- Changes: use individual stable selectors; isolate the TanStack Query client per `App` mount; display an actionable session recovery screen instead of silently redirecting to `/` when `/auth/me` fails; add a regression test for clicking **Open workspace** and rendering the dashboard.
- Verification: `npm run test` — 12 tests passed; `npm run build` — TypeScript and Vite production build passed. See [workspace route report](../../docs/workspace-route-fix.md).
- Codex capability: repository inspection, source editing and command execution.
- Model and reasoning effort: requires manual confirmation; not available in this environment.
- Human review: pending.
