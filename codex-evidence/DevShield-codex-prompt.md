# DevShield: fix and improvement plan

## Source and ground rules

These findings come from an independent, read-only review of this repository done by me on 12 December 2026. Record that source and this prompt in `codex-evidence/` for each phase, as AGENTS.md requires for every prompt.

Rules:
1. Follow AGENTS.md. Keep the React + .NET 10 modular monolith + PostgreSQL architecture.
2. Treat every item below as a hypothesis. Confirm it in the code before you change anything. If an item is wrong or already fixed, say so in your report and skip it.
3. Work one phase at a time. At the end of each phase, run all checks, update `docs/progress.md` and the evidence, commit, and stop. Report what you changed and wait for "continue".
4. Checks to run after each phase:
   - `dotnet build backend/DevShield.sln`
   - `dotnet test backend/DevShield.sln`
   - `npm --prefix frontend run typecheck`
   - `npm --prefix frontend run lint`
   - `npm --prefix frontend test`
   - `npm --prefix frontend run build`
5. Add automated tests for every behaviour you fix. Add an EF Core migration for any schema change.
6. Do not weaken authorization, CSRF, webhook signature checks, or tenant scoping while fixing flows.

Current baseline (verified 12 Dec 2026): the backend builds with 0 warnings and 0 errors. Frontend typecheck and lint pass, and 12 of 12 unit tests pass.

---

## Phase 1: Demo blockers (broken flows and visible bugs)

Goal: a new user can sign in, connect a repository, see its open pull requests, analyse one and read a correct report, without being logged out or stuck on a spinner.

### 1.1 Users are logged out about every 5 minutes (refresh race)
- `frontend/src/api.ts:46-50`: every request that gets a 401 sends its own `POST /api/v1/auth/refresh`. Pages fire 4–6 queries at once, and React Query also refetches on window focus.
- `backend/DevShield.Infrastructure/GitHub/GitHubSessionStore.cs:60-63`: when a refresh token is reused, the whole session family is revoked. So the second parallel refresh logs the user out. The access token lives 5 minutes (`GitHubAuthRoutes.cs:15`).
- Fix: share one in-flight refresh promise in `api.ts`, so all 401s wait for the same refresh and then retry once. Optionally, add a short server-side grace window (for example 30 s) in which the just-rotated token returns the same replacement instead of revoking the family.
- Test: a frontend unit test where 5 parallel 401s cause exactly one refresh call and all 5 requests succeed.

### 1.2 Open pull requests are never imported
- A PR row is created only by a `pull_request` webhook for an already-connected repository (`GitHubWebhookProcessor.cs:76-110`).
- `InstallationService.ConnectAsync` (`:86-140`) does not backfill, and `GitHubGateway` has no list-pulls call. After connecting, the Pull requests page stays empty until someone pushes to each PR.
- Fix:
  - Add a gateway method that pages through `GET /repositories/{id}/pulls?state=open`.
  - Call it right after a successful connect (as a background job).
  - Add `POST /api/v1/repositories/{id}/pull-requests/sync` (Owner/Reviewer, CSRF-protected, rate-limited).
  - Add a "Sync pull requests" button on the Pull requests page.
  - Reuse the existing projection logic so that forks and drafts are treated as they are today.

### 1.3 An existing GitHub App installation cannot be linked to a workspace
- Binding only works through `install-url`, then the GitHub redirect to `/github/setup`, then the OAuth bind (`GitHubIntegrationRoutes.cs:92-116`, `GitHubAuthRoutes.cs:75-86`).
- It fails in three cases: the App was installed directly on github.com, the 25-minute challenge expired, or the App was already installed. The `installation.created` webhook for an unbound install is dropped (`GitHubWebhook.cs:135-152`), so the user cannot recover.
- Fix: add a "claim installation" flow. List the signed-in user's accessible installations (`GET /user/installations` with the user token). Bind a chosen one through the same admin checks as `BindInstallationAsync`. Add a "Link an existing installation" option on the Repositories page.

### 1.4 Reinstalling the App breaks reconnecting repositories
- `InstallationService.cs:117-122`: after an uninstall and reinstall (new installation id), `ConnectAsync` returns null because `existing.GitHubInstallationId` still points at the old installation. The unique index `(WorkspaceId, GitHubRepositoryId)` (`RepositoryConfiguration.cs:18`) blocks a new row. The user gets a permanent 404.
- `InstallationService.cs:66-69` sorts installations by `AccountLogin`, and the UI preselects `[0]`, which can be the old suspended installation.
- Fix: when the old installation is suspended or deleted, re-point the repository to the new installation. Sort active installations first, or hide suspended ones.
- `ConnectAsync` currently turns every failure into a 404 with no detail (`:89-122`). Return specific ProblemDetails instead:
  - 409 with a `detail`: repository bound to another installation, or installation suspended.
  - 400 with a `detail`: repository not in this installation.
  - 403 with a `detail`: not the workspace owner.
- Show that `detail` in the UI.

### 1.5 "Recent analysis" shows the oldest runs
- `backend/DevShield.Infrastructure/Pipeline/PipelineQueries.cs:47-53` orders by `Id` ascending, with a cursor on `Id`, and includes superseded runs. The Dashboard (`api.analyses(w, 8)`) and the Analysis history page show the first runs ever, so new runs never appear once there are more than 50.
- Fix:
  - Order newest first with a keyset cursor on `(CreatedAtUtc, Id)`.
  - Exclude superseded runs by default, with an `includeSuperseded=true` option.
  - Include `repositoryFullName`, `pullRequestNumber` and `pullRequestTitle` in each item so the UI can show them.

### 1.6 Pages stay on "Loading…" when no repository is connected
- With TanStack Query v5, a disabled query with no data stays `isPending` for ever:
  - `frontend/src/App.tsx:31` (Pulls: `enabled: !!selected`)
  - `frontend/src/Intents.tsx:16,25`
  - `frontend/src/Rules.tsx:17,53`
- Fix: when there is no repository, show an empty state: "Connect a repository first", with a button to the Repositories page. Do not show a spinner.
- The Rules page also shows the whole form with no repository and then a misleading validation error. Hide the form in that case.

### 1.7 The report page says "no findings" while data is loading or has failed
- `frontend/src/App.tsx:35` (Report): findings, regression tests, API changes, schema changes and impact all show their "none" message while loading and on error. For example, it shows "No findings returned" and "No contract changes" when the request actually failed. That is false reassurance, and it breaks the AGENTS.md rule to label incomplete verification separately.
- Fix: render three distinct states for each section: Loading, "Could not load (retry)" and a true empty result.

### 1.8 Risk and status badges lose their colour on the report
- `App.tsx:24` builds the CSS class from `String(children)`. `<Badge>{a.riskLevel||'Pending'} risk</Badge>` has array children, so the class becomes `high,-risk` and no colour is applied.
- Fix: give `Badge` an explicit `tone` (or `value`) prop and stop deriving classes from rendered children.

### 1.9 The analysis verdict hides confirmed violations
- `backend/DevShield.Infrastructure/Pipeline/PipelineProcessor.cs:241` checks `!RequiredVerificationComplete` before confirmed violations. A PR with a scope violation and a pending regression run is reported as "Incomplete", not "Blocked". This contradicts `IntentRunProcessor.cs:113-116` and `docs/intent-lock.md`. The check text has the same problem (`PipelineCheckPublisher.cs:105`).
- Fix: a confirmed violation means Blocked, whatever else is incomplete. Add unit tests for each verdict combination.

### 1.10 Login, bind and GitHub check links land on the wrong pages
- After login, the user lands on `/` (the marketing page). After bind, they land on `/?github=connected`, which the frontend ignores. Failures in `GitHubAuthRoutes.cs:57-86` and `GitHubIntegrationRoutes.cs:97-109` (for example `setup_action=request` with no `installation_id`) show raw ProblemDetails JSON in the browser.
- The GitHub Check "Details" link is `/api/v1/analyses/{id}?workspaceId=…` (`PipelineCheckPublisher.cs:98-99`). That is raw JSON, and it returns 401 once the access cookie expires.
- Fix:
  - Redirect a successful login to `/app`. Redirect a successful bind to `/app/repositories?github=connected`, and show a success toast there.
  - Send browser-facing callback errors to a frontend error page with a readable message.
  - Point `details_url` at `{PublicAppUrl}/app/analyses/{id}`. Add a `PublicAppUrl` option and validate it at startup.

### 1.11 Unknown `/app/...` routes render the Dashboard
- `App.tsx:37` has `path="*"` rendering `<Dashboard/>`. Replace it with a Not Found page that links back.

### 1.12 Pages use full page reloads instead of router navigation
- `location.assign` is used for in-app navigation: `App.tsx:30` (disconnect) and `App.tsx:32` (analyze). Use `useNavigate`.

### 1.13 Analyze errors are swallowed
- `PullRow` (`App.tsx:32`) never renders `m.isError`. Show the server message on that row.

Phase 1 acceptance criteria:
- With a mocked GitHub, these steps work end to end: sign in → link an existing installation → connect a repo → open PRs appear without a webhook → analyze → the report shows correct badges and loading, error and empty states.
- No page shows an endless spinner when the workspace has zero repositories.
- Tests cover the refresh single-flight, PR backfill, claim installation, reconnect after reinstall, newest-first analyses and the verdict ordering.

---

## Phase 2: Analysis correctness and pipeline robustness

### 2.1 Any edit to a protected API contract is a Critical violation
- `backend/DevShield.Analysis/IntentLock/ArtifactChecks.cs:49-55, 118-125` hashes the whole operation, including descriptions, summaries, examples and tags. A typo fix, or a new optional parameter, becomes a ConfirmedViolation and blocks the merge.
- Fix: run `OpenApiCompatibilityComparer` on the selected operation. Only `Breaking` results are ConfirmedViolation. Non-breaking changes are Informational. Show what changed in the evidence, not SHA digests.

### 2.2 Only OpenAPI 3.0 is supported
- `ArtifactChecks.cs:96` and `OpenApiCompatibilityComparer.cs:232` require `openapi` to start with `3.0.`. .NET 10 generates 3.1 documents, so those become Unknown, then IntentLock becomes Incomplete and the check fails.
- Fix: support 3.1, including `type` arrays in place of `nullable`. Add 3.1 fixtures.

### 2.3 Path-parameter renames are reported as removed endpoints
- `/orders/{id}` → `/orders/{orderId}` is treated as a breaking removal (`OpenApiCompatibilityComparer.cs:243`, `RippleProcessor.cs:167`, `ArtifactChecks.cs:102`).
- Fix: normalize template parameter names before matching.

### 2.4 A deleted or added contract file is reported as "Unknown"
- `OpenApiCompatibilityComparer.cs:15-17`. Deleting the whole spec must be reported as Breaking.

### 2.5 CodeRipple misses most C# dependents
- `backend/DevShield.Analysis/Scanning/CSharpIndexer.cs:20-26` compiles each project on its own with only CoreLib referenced, so calls across projects (and LINQ) are unresolved.
- Calls edges point at interface methods (`:89-90, 131-135`), while `RippleEngine.cs:165-166` roots the implementation, and nothing links the two. As a result, changing a DI service body reports no dependents.
- Fix: add project-to-project references from the `.csproj` graph, plus reference assemblies for common framework types. Add implementation→interface method edges. Add a fallback from a file to its declarations.
- Add a real multi-project fixture under `tests/Fixtures` with a traversal test (the current test at `CodeRippleTests.cs:154` uses hand-built nodes).

### 2.6 A folder path without `**` protects nothing
- `backend/DevShield.Application/IntentLock/IntentValidation.cs:156-192`: `src/Authorization` matches only that exact path. Braces `{a,b}` are treated as literal characters.
- Fix: treat a bare directory (or a trailing `/`) as `dir/**`, or reject it with a clear validation message. Support or reject braces explicitly. Warn when a pattern matches no file at the base revision.

### 2.7 Files with GitHub status `changed` or `copied` break the check
- `backend/DevShield.Infrastructure/GitHub/GitHubIntentSource.cs:42-45` drops these files (for example a chmod). The file count no longer matches, IntentLock becomes Incomplete and the check fails. Those files also skip the scope checks. Handle these statuses.

### 2.8 EF migration coverage is incomplete
- `backend/DevShield.Analysis/CodeRipple/EfMigrationComparer.cs:83` only knows DropTable, DropColumn, RenameColumn and AlterColumn. Add RenameTable, DropForeignKey, DropIndex, DropPrimaryKey, DropSchema and DropSequence, with tests.

### 2.9 Real repositories can almost never reach Low risk
- `RippleEngine.cs:124` always adds "MissingContract" when no `*openapi*` or `*swagger*` file exists, even when the repository has no HTTP API.
- Unresolved C# invocations always make a scan Partial (`RepositoryScanner.cs:255`, `RippleSnapshotReader.cs:50-54`).
- Each gap becomes an IncompleteVerification finding with a Medium floor (`RippleProcessor.cs:198-203`, `PipelineContracts.cs:81-85`).
- Fix:
  - Only report a missing contract when API endpoints were detected.
  - Do not count unresolved framework or external calls as incomplete coverage.
  - Let breadth (number of affected projects or consumers) raise the risk level.
- Document the risk rules in `docs/pull-request-pipeline.md`.

### 2.10 Pipeline job correctness
- **GitHub calls inside a DB transaction.** `PipelineCheckPublisher.cs:35-36, 59, 111` makes GitHub calls while holding a DB transaction and the repository advisory lock. Build the payload, commit, call GitHub, then record the result.
- **Hard-coded impact settings.** `PipelineQueue.cs:117-118` hard-codes `depth=3, contractPaths=[]`, so configured contract paths are ignored. Use the repository configuration.
- **Superseded runs.**
  - `IntentRunQueue.cs:95-98`: superseded IntentLock runs stay Queued or Running. Set them to Cancelled, the same way `PipelineQueue.Supersede` does.
  - Close or complete the old head's check run when its run is superseded.
  - `GitHubWebhookProcessor.cs:88-89`: closing a PR or pushing a new head never supersedes CodeRipple runs.
- **Revision mismatch.** A mismatch throws at `PipelineProcessor.cs:77-80` after `work` is assigned, and the run ends Partial with the wrong `MergeBaseSha` (`:188`). Requeue it, or cancel it cleanly.
- **Hangfire disabled.** With `Hangfire:Enabled=false`, webhooks return 202 but are never processed (`Program.cs:91-105`). Log a startup warning and report this in `/health`.
- **Tests.** Add tests for the processors and queues: supersede, cancel, retry, lease expiry and the check-conclusion mapping. None exist today.

### 2.11 Repository renames break PR updates
- `GitHubGateway.cs:133` uses `repos/{owner}/{name}/…`, and redirects are disabled (`GitHubIntegrationRoutes.cs:24`). After a rename or transfer, every call fails and the delivery is retried, then dropped. Use `repositories/{id}/…` paths, and handle the `repository` renamed and transferred webhooks.

### 2.12 Realtime updates stop after 5 minutes
- `ApiFoundation.cs:132` uses `CloseOnAuthenticationExpiration=true` with 5-minute tokens. On an idle page the hub reconnect gets 401 and gives up. In the frontend, refresh the session before reconnecting (use the single-flight refresh from 1.1) and restart the connection. Show a small "Live updates paused, reconnect" indicator.

### 2.13 Rate limits and request volume
- The `GitHubGateway` rate-limit backoff is a single field on a singleton (`:20, 214-218`). One installation's limit blocks every installation and OAuth sign-in. Track it per installation.
- The `github-management` limit is 60 requests per minute per user (`GitHubIntegrationRoutes.cs:38-40`). The Pulls page alone sends 2 + N `pullDetail` calls. Include `latestAnalysis {id, status, riskLevel, verdict}` in the PR list response and remove the per-row request.
- Configure `ForwardedHeaders` known proxies for the VPS, so users behind nginx don't share one rate-limit bucket.

### 2.14 Error responses are misleading
- DevShield's own permission denials throw `GitHubAuthorizationException` (`IntentPolicyService.cs:222, 441`) and show "GitHub operation was denied". Add a DevShield-specific forbidden exception with a correct title.
- A GitHub 401 caused by a bad App JWT or clock skew should be 503 with a log entry, not 403 (`GitHubGateway.cs:272-275`).
- `PipelineRoutes.cs:127-131` reuses `IntentValidationException` for paging and trend days, which gives the wrong error title.
- A race between two installations connecting the same repository causes a `DbUpdateException` 500. Map it to 409.

Phase 2 acceptance criteria:
- A typo fix in a protected operation's description is not a violation, and removing a required response field is.
- An OpenAPI 3.1 fixture is analysed.
- A multi-project C# fixture reports the dependents of a changed service implementation.
- A clean PR on a repository with no HTTP API can reach Low risk.
- Every new rule has tests.

---

## Phase 3: Clear findings and a friendlier UI

### 3.1 Backend output that users can understand
- **Downstream findings.** `RippleProcessor.cs:189-196` emits up to 500 identical "dependency:downstream" findings with `Path=null`. Name the affected symbol, file and project, and show the chain (A → B → C). Group them by affected project.
- **Check summary.** `PipelineCheckPublisher.cs:100-109, 132-143` lists counts only. List the top findings with rule title, path and reason, and link to the UI report. Add annotations for every finding that has a path and line, not just two message strings matched by exact text (`:159-160`).
- **IntentLock findings.**
  - Include the rule title and glob, instead of `rule:<guid>` (`IntentEvaluator.cs:71, 137`).
  - Show expected vs actual for assertions (`ArtifactChecks.cs:39`).
  - Show which contract elements changed, instead of digests (`:54`).
- **Coverage gaps.** Turn coverage codes (`Base:csharp-unresolved-invocations`, `RippleProcessor.cs:200`) into readable sentences, each with a "what to do" line.
- **Schema findings.** A confirmed destructive migration is stored as PotentialImpact with confidence "Confirmed" (`RippleProcessor.cs:179-181`). Make the two consistent.

### 3.2 Frontend structure (do this first, since it makes the rest easier)
- `App.tsx` crams many components into very long single lines, and `useWorkspace`, `Empty` and `Missing` are copied into 6 files.
  - Split it into `src/pages/*` and `src/components/*` (Heading, Badge, EmptyState, ErrorState, Loading, ConfirmDialog, Toast).
  - Create one `useWorkspace` hook.
  - Format with Prettier.
- `App.css` (20 KB) has theme overrides stacked three times (around rules 59, 163 and 255), plus two heading systems (`.heading` and `.page-heading`).
  - Rebuild it around CSS variables for light and dark themes.
  - Use one heading component.
  - Delete `src/components/ui.tsx` (dark-only slate colours), or re-theme it with the same tokens.

### 3.3 Readability and theme
- Most text is 9–11 px (list rows, badges, code, findings, form labels). Use a 14 px body and at least 12 px for secondary text.
- Meet WCAG AA contrast in both themes.
- Badges use hard-coded dark colours (`.badge` in `App.css`), so they show as dark chips on white panels in the default light theme. Theme them, and add tones for Failed, Cancelled, Draft, Superseded, Unknown and Info.
- The dependency graph hard-codes dark node colours (`DependencyGraph.tsx:29`). Use the theme tokens.

### 3.4 Remove internal developer notes from the UI
Remove these, or replace them with real features:
- The Dashboard text "Finding-category totals… not included in the current dashboard API contract" (`App.tsx:28`).
- The note at the bottom of the Rules page (`Rules.tsx:54`).
- The `Missing` default text "unavailable from the current backend API".
- The disabled notification bell (`App.tsx:26`).

### 3.5 Guided first run and navigation
- `/app/onboarding` exists but nothing links to it. When the workspace has no repositories, send the user there. Make it a stepper: 1 Install or link the GitHub App → 2 Connect a repository → 3 Run the first scan → 4 Create an intent → 5 Analyse a PR.
- Show a "Getting started" checklist on the Dashboard until all steps are done.
- Keep the selected repository in the URL (`?repo=`) and share it across Pull requests, Intents and Rules. Today each page falls back to the first repository, and after saving an intent the user may not see it (`IntentForm.tsx:46`, `Intents.tsx:15`).
- Add breadcrumbs, for example Repositories › org/repo › PR #12 › Analysis.
- Give Repository detail tabs: Overview · Pull requests · Intents · Rules · Scans.
- Make the collapse-sidebar button show its state (icon and aria-label).

### 3.6 Pull requests page
- Each row should show: PR number and title, author, updated time, latest analysis status, risk and verdict, a link to the GitHub PR, and an "Analyze" button with a per-row error.
- Add a "Sync pull requests" button (from 1.2).

### 3.7 Analysis history
- Columns: repository, PR number and title, status, risk, verdict and relative time.
- Add filters for repository, risk and status, and add pagination (use `nextCursor`).

### 3.8 Analysis report: the main screen for judges
- **Header:** repository, PR number and title, a GitHub link and base → head.
- **Verdict card:** Blocked / Review required / Passed / Incomplete. Show the reasons from `summary.risk.reasons`, which the API already returns but the UI never shows.
- **Findings:** group them as Confirmed violations / Potential impacts / Incomplete verification, as AGENTS.md requires. Sort by severity and add filters. Show `detectionStatus`, the rule title, the path and line, the evidence and the remediation.
- **Affected modules and consumers:** show `impact.affectedRepositories`, `affectedProjects` and the paths. The API returns these, but they are not rendered.
- **Other sections:** API changes, Schema changes, Regression tests (with run links) and Coverage gaps in plain language.
- **Retry and Cancel:** show Cancel only when the run is Queued or Running, and Retry only when it is Failed, Partial or Cancelled. Ask for confirmation and show errors.
- **Accept risk with justification:** add a flow for this on a finding, using the existing backend override API, which has no UI today.
- Show the intent version and policy version used, with a link.

### 3.9 Intent form and Intents page
- Replace the pipe-delimited textareas (`IntentForm.tsx:58-59`) with repeatable structured rows:
  - Protected contracts: an endpoint picker filled from the scanned endpoint inventory.
  - Required tests: a workflow picker. Explain the recipe SHA-256, or compute it on the backend.
- Show a live preview of "files matching these globs" from the scanned file list.
- Edit mode disables the repository `<select>` while it is still registered with react-hook-form. Check that `repositoryId` is still submitted; if it isn't, the zod validation blocks saving. Show it as read-only text instead.
- Show the server `detail` on errors. The form currently says "Review the server message" but never displays it (`IntentForm.tsx:61`).
- Intents page:
  - Add a detail view with version history.
  - Ask for confirmation on "Complete".
  - Show the linked PR and its latest analysis.

### 3.10 Rules page
- Use friendly rule type labels, with a one-line explanation and an example for each. The dropdown currently shows raw enum names such as `ProtectedMethodSignature`.
- Reset the whole form after save and on "Cancel edit". Today only some fields are cleared (`Rules.tsx:37-38, 51`).
- Show the server `detail` on errors.

### 3.11 Repository detail
- Scan button: disable it while pending. Show a live progress bar for running scans using the `RepositoryScanProgress` SignalR event and `Scan.progress`.
- Show real totals. "Files indexed" and "Endpoints" currently count only the first page (`App.tsx:30`).
- Add search and paging for files and endpoints.
- Show proper 404 and 403 states.

### 3.12 Dependency graph
- Replace the 4-column grid (`DependencyGraph.tsx:29`) with an automatic layered layout (dagre or elkjs) based on edges and distance.
- Add a legend, a back link to the report, and node details that list incoming and outgoing edges with their explanations.

### 3.13 Feedback, mobile and accessibility
- Show `ApiError.message` (the ProblemDetails `detail`) wherever an action fails. Add success toasts.
- Make tables scroll horizontally on mobile.
- Add Playwright and axe checks for Dashboard, Repositories, Pull requests, Report, Intents and Rules in both themes.

Phase 3 acceptance criteria:
- Someone new to the app can go from sign-in to reading an analysis report without help, following the onboarding steps.
- No text is below 12 px.
- Light and dark themes pass axe with no serious violations.
- The report shows the verdict reasons, grouped findings and affected modules.

---

## Phase 4: Gaps compared with the product pitch (propose a plan and get maintainer approval first)

The pitch promises things the code does not do yet. For each item, propose a design and the acceptance criteria, and implement only after approval.

1. **Intent vs actual diff.** Today only path globs are compared; the intent description is stored as `Rationale` (`IntentPolicyService.cs:472`) and never evaluated.
   - Proposal: an optional, per-repository opt-in check that uses an OpenAI model to compare the intent description with a bounded summary of the diff and flag unrelated changes.
   - Its results are only ever Potential impacts, never Confirmed.
   - Redact secrets, and treat source code as untrusted data that may contain prompt injection (AGENTS.md).
   - Use the same model to suggest allowed paths from the intent description plus the scanned file list.
2. **Protected method body.** `ProtectedMethodSignature` hashes only the signature (`ArtifactChecks.cs:154-158`), so a change to payment logic inside the method passes. Add a `ProtectedMethodBody` rule that hashes the normalized body.
3. **Removed-validation detection (Potential impact).**
   - C#: removed DataAnnotations attributes, removed FluentValidation rules, removed guard clauses or `ModelState` checks.
   - TypeScript: removed zod schema fields.
4. **Test-change correlation.** Flag a PR when changed production files have no related test changes.
5. **Merge blocking.**
   - A confirmed breaking API change from CodeRipple, and Critical risk, currently give `neutral`, which passes a required check (`PipelineCheckPublisher.cs:149-150`). Make this configurable, so they can return `failure`.
   - Document how to set up branch protection.
6. **Team workspaces.**
   - Today only a personal workspace is ever created (`GitHubSessionStore.cs:29-37`), with no endpoints to invite members, set roles or grant repositories.
   - An installation can belong to only one workspace (`InstallationService.cs:36-39`).
   - Decide whether this fits the delivery window.
7. **Faster checks.** Every stage waits for a once-a-minute Hangfire poll, so it takes up to about 3 minutes from push to check. Enqueue immediately on webhook receipt.
8. **Raw SQL migrations** (`.sql`, `Sql()` calls) for schema impact.
