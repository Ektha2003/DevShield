# Checkout PR verification

14 December 2026. Starting DevShield revision `3828c77`. The maintainer requested “please test the remaining flow from linking a PR and activating the intent to IntentLock and CodeRipple analysis and GitHub check publishing using a demo repository. Do not modify SmartStock.”

## Live GitHub setup

Codex used PowerShell, Git, GitHub CLI, read-only installation metadata and the GitHub settings UI. The demo uses a new private repository populated from the tracked checkout fixture in `demo-projects/checkout`. Only the API, tests, web client and Git control files went into its baseline. No workflow was added or run.

The same-repository PR was opened ready for review because DevShield excludes draft PRs. `gh pr view 1 --json state,baseRefOid,headRefOid,isDraft,files` in the demo confirmed an open PR from `f9f0bf839dfaa3569044f3fb07e2ed15c6c8fc82` against `ab4a9eb20e3b58d9290889f2e890afa6e181840c`. Only `web/Checkout.js` changed. The PR remains unmerged. No SmartStock changes were made.

The App installation uses selected repositories with Checks write access. GitHub CLI received HTTP 403 when adding the new demo. GitHub settings required email verification. The initial installation inventory did not include the demo and the GitHub Check Runs API returned zero checks on its head.

## Local integration test

Added `LinkingAndApprovingDraftAutomaticallyPublishesCombinedEvidenceForReviewedHead` to `tests/IntegrationTests/UnifiedPipelineTests.cs`. The test uses an isolated PostgreSQL instance, real policy and pipeline services, and a simulated GitHub provider. The provider models removal of an OpenAPI endpoint outside the approved web scope, independently of the live PR.

```powershell
dotnet test backend/DevShield.sln -c Release --no-restore --filter "FullyQualifiedName~IntentLockIntegrationTests|FullyQualifiedName~UnifiedPipelineTests|FullyQualifiedName~GitHubCheckGatewayTests|FullyQualifiedName~CodeRipple|FullyQualifiedName~IntentLockTests|FullyQualifiedName~PipelineRiskTests"
```

Initial PostgreSQL setup rejected `--pwfile=-`. Retried with a temporary password file removed immediately after initialization. Set `DEVSHIELD_TEST_POSTGRES` only for the disposable test instance. Baseline passed 36 unit and 8 integration tests. After adding the test, 36 unit and 9 integration tests passed with zero failures or skips. Both instances stopped normally.

The test linked revision 1 to a PR as revision 2, rejected activation against a stale head, then approved the matching revision. A fresh worker scope picked up the queued run without a manual analysis request. It recorded a confirmed IntentLock scope violation and a CodeRipple endpoint removal. The test gateway received in-progress and completed check messages with a failure conclusion for the reviewed head. These messages were local assertions only.

Changed files include the integration test, this record and `docs/progress.md`. Model selection, reasoning effort and independent human review require manual confirmation.

## Live demo results

On 14 December 2026, after the maintainer replied “done”, Codex resumed from DevShield commit `7038907`. GitHub still showed only the two previous repositories. Codex added only the private demo to the existing selection. The post-update redirect displayed an authorization error, but the signed-in workspace listed and connected the demo. The repository backfill imported PR 1. The baseline scan indexed 10 files with 28 nodes and 34 edges.

Using the DevShield UI, Codex saved an unlinked draft allowing `web/Checkout.js`, protecting `api/CheckoutController.cs` and the `POST /api/orders/checkout` operation in `api/openapi.json`. Linking the PR created revision 2 and superseded revision 1. Owner activation queued analysis. A read-only PostgreSQL check confirmed two version entries, one supersession and one activation. All three analyzed heads used approved revision 2 against the same base.

| Head | Change | IntentLock | Combined findings (confirmed / potential / incomplete) | Risk | GitHub Check Run |
| --- | --- | --- | --- | --- | --- |
| `f9f0bf839d` | Client message only | Passed | 0 / 2 / 4 | Medium | `151756678776` neutral |
| `736e82f2da` | Moved the protected route in the controller and OpenAPI | Four violations | 5 / 3 / 4 | Critical | `151759050065` failure |
| `4bd30ff9ac` | Reverted the route change | Passed | 0 / 2 / 4 | Medium | `151760612509` neutral |

The failure combined two out-of-scope changes, a protected file edit, a protected operation removal and CodeRipple's breaking endpoint removal. GitHub returned three annotations on the controller at line 9 and OpenAPI at line 5. CodeRipple also reported the new operation as informational. Partial base and head graphs, an ambiguous local API target and unresolved C# invocations limited all three reports. Trusted regression jobs remained unconfigured. No branch protection or merge enforcement was tested.

Both GitHub PR synchronization deliveries returned HTTP 401 without a signature header. The test used **Pull requests → Sync from GitHub** for each update. No signature validation was bypassed. Repeating sync on the restored head retained a single current report. The PR remains open with only the web message changed. The restored tree matched the first PR tree. No SmartStock files, PRs or intent versions were changed.

Verification used `gh pr view 1 --json headRefOid,files,state,isDraft` and the following commands in the demo checkout, with the head and check ID from each row. The App slug, commit, report path and workspace query matched the corresponding DevShield records. Only the restored head remained current in PostgreSQL.

```powershell
gh api "repos/$repo/commits/$sha/check-runs"
gh api "repos/$repo/check-runs/$checkId"
gh api "repos/$repo/check-runs/$checkId/annotations"
git rev-parse 'HEAD^{tree}'
git rev-parse 'f9f0bf8^{tree}'
git diff --name-only main HEAD
```

## Report link regression

With Details expanded, the row showed the restored head after sync while **Latest report** still pointed at the failed head. Reopening Details refreshed it. The new Playwright test in `frontend/e2e/landing.spec.ts` reproduced that stale link before the fix. In `frontend/src/App.tsx`, sync now refreshes both list and detail queries. A changed head selects a new cache entry. Pending, failed, closed or mismatched details cannot present an old report as current. The test covers head changes and a base-only update. The live same-head sync after the fix also opened the correct report.

| Command | Observed result |
| --- | --- |
| `npm --prefix frontend run test:e2e -- --timeout=60000 -g "sync refreshes"` | Failed before the fix with the old report URL |
| `npm --prefix frontend run typecheck` and `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend test` | 43 passed in 8 files |
| `npm --prefix frontend run test:e2e -- --timeout=60000 -g "sync refreshes\|owner can import"` | Both passed after the fix. These tests intercept the API and abort SignalR. |
| `npm --prefix frontend run build` | Passed with the React compiler directive warning |
| `npm --prefix frontend run test:e2e -- --timeout=60000` | 19 passed in 31.2 seconds |
